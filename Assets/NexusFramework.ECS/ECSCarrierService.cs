using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using Unity.Entities;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.ECS
{
    public sealed partial class ECSCarrierService : AbstractService, ICarrierService, IIdDomainConsumer, IComponentDependencies, ICarrierBatchCapabilities
    {
        private const string TypeDomain = "carrier.type";
        private const string RetiredInstanceDomain = "carrier.instance";
        private const string InstanceDomainPrefix = RetiredInstanceDomain + "/";
        private static readonly IReadOnlyList<IdDomainDeclaration> Domains = Array.AsReadOnly(new[]
        {
            new IdDomainDeclaration(TypeDomain, reuseReleasedIds: false),
            new IdDomainDeclaration(RetiredInstanceDomain),
            new IdDomainDeclaration(InstanceDomainPrefix, isPrefix: true, shareNewIds: true)
        });
        private static readonly IReadOnlyCollection<Type> Dependencies = Array.AsReadOnly(new[]
        {
            typeof(ECSRuntimeService), typeof(ITagService), typeof(IIDService), typeof(IMMCUtility)
        });

        private readonly Dictionary<int, string> mTypeDomains = new();
        private readonly Dictionary<int, Entity> mRoutes = new();
        private IIDService mIds;
        private IdDomainAccess mTypeAccess;
        private IdDomainAccess mInstanceAccess;
        private bool mPayloadRegistered;
        private readonly Dictionary<Type, AttributeSetDefinition> mTraitAttributeSets = new();
        private readonly Dictionary<string, AttributeSetDefinition> mKeyedAttributeSets = new(StringComparer.Ordinal);
        private readonly List<AttributeSetDefinition> mAttributeSets = new();
        private readonly Dictionary<string, AttributeRule> mAttributeRules = new(StringComparer.Ordinal);

        public ECSCarrierService(ECSRuntimeService runtime) => Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        internal ECSRuntimeService Runtime { get; }
        public IReadOnlyCollection<Type> RequiredContracts => Dependencies;
        public CarrierReadMode ReadMode => CarrierReadMode.Snapshot;

        #region 装配与类型目录

        IReadOnlyList<IdDomainDeclaration> IIdDomainConsumer.IdDomains => Domains;

        void IIdDomainConsumer.BindIdDomain(IIDService ids, IdDomainAccess access)
        {
            if (!ReferenceEquals(ids, Architecture.GetService<IIDService>()))
                throw new InvalidOperationException("Invalid ECS carrier ID service.");
            switch (access.Domain)
            {
                case TypeDomain when !access.IsPrefix && access.Allows(ids, TypeDomain):
                    mTypeAccess = access;
                    break;
                case InstanceDomainPrefix when access.IsPrefix && access.Allows(ids, InstanceDomainPrefix + "_"):
                    mInstanceAccess = access;
                    break;
                case RetiredInstanceDomain when !access.IsPrefix && access.Allows(ids, RetiredInstanceDomain):
                    return;
                default:
                    throw new InvalidOperationException("Invalid ECS carrier domain authorization.");
            }
            mIds = ids;
        }

        protected override void OnInit() => Runtime.ValidateComposition(Architecture);

        protected override void OnDeinit()
        {
            ECSRuntimeService.RequireDeinitializing(this);
            mRoutes.Clear();
            mTypeDomains.Clear();
            mPayloadRegistered = false;
            mTraitAttributeSets.Clear();
            mBufferTraits.Clear();
            mBufferElements.Clear();
            mKeyedAttributeSets.Clear();
            mAttributeSets.Clear();
            mAttributeRules.Clear();
            mContributions.Clear();
            mIds = null;
            mTypeAccess = null;
            mInstanceAccess = null;
        }

        public int RegisterType(string typeName)
        {
            if (!Runtime.CanMutate || !IdKey.TryParse(typeName, false, out var key)) return 0;
            if (mIds.TryGetId(TypeDomain, key.Value, out var existing) && mTypeDomains.ContainsKey(existing)) return existing;
            var domain = InstanceDomainPrefix + key.Value;
            if (!mIds.TryOpenDomain(domain, mInstanceAccess)) return 0;
            var typeId = mIds.Intern(TypeDomain, key.Value, mTypeAccess);
            if (typeId > 0) mTypeDomains.Add(typeId, domain);
            return typeId;
        }

        public bool IsTypeRegistered(string typeName) => GetTypeId(typeName) > 0;
        public int GetTypeId(string typeName) => Runtime.CanAccess && mIds.TryGetId(TypeDomain, typeName, out var id) &&
            mTypeDomains.ContainsKey(id) ? id : 0;
        public string GetTypeName(int typeId) => Runtime.CanAccess && mTypeDomains.ContainsKey(typeId) &&
            mIds.TryGetKey(TypeDomain, typeId, out var key) ? key : null;

        #endregion

        #region ECS 权威存储

        internal int CreateStoredCarrier(int typeId)
        {
            if (!Runtime.CanMutate || !mTypeDomains.TryGetValue(typeId, out var domain)) return 0;
            var id = mIds.Allocate(domain, access: mInstanceAccess);
            if (id == 0) return 0;
            var entities = Runtime.Entities;
            var entity = Entity.Null;
            try
            {
                entity = entities.CreateEntity(typeof(CarrierRoot));
                entities.SetComponentData(entity, new CarrierRoot { Id = id, TypeId = typeId });
                mRoutes.Add(id, entity);
                return id;
            }
            catch
            {
                if (entity != Entity.Null) entities.DestroyEntity(entity);
                mIds.Release(domain, id, mInstanceAccess);
                throw;
            }
        }

        internal bool TryGetStoredEntity(int carrierId, out Entity entity)
        {
            entity = Entity.Null;
            return Runtime.CanAccess && mRoutes.TryGetValue(carrierId, out entity);
        }

        internal int[] GetStoredCarrierIds()
        {
            if (!Runtime.CanAccess) return Array.Empty<int>();
            var ids = new int[mRoutes.Count];
            mRoutes.Keys.CopyTo(ids, 0);
            return ids;
        }

        internal bool DestroyStoredCarrier(int carrierId, HashSet<int> changed = null)
        {
            if (!Runtime.CanMutate || !TryGetStoredEntity(carrierId, out var entity)) return false;
            var entities = Runtime.Entities;
            var root = entities.GetComponentData<CarrierRoot>(entity);
            Runtime.ReclaimRoot(carrierId, entity, changed);
            if (Runtime.ClosingRequested) return false;
            if (mContributions.Count != 0 && entities.HasBuffer<AttributeSlot>(entity))
                foreach (var slot in entities.GetBuffer<AttributeSlot>(entity, isReadOnly: true))
                    mContributions.Remove((entity, slot.SetId, slot.SlotId));
            entities.DestroyEntity(entity);
            foreach (var definition in mBufferTraits.Values) definition.Mounts.Remove(entity);
            mRoutes.Remove(carrierId);
            Runtime.DeferRelease(mTypeDomains[root.TypeId], carrierId, mInstanceAccess);
            return true;
        }

        internal int[] FindStoredByType(int typeId)
        {
            var entities = Runtime.Entities;
            var result = new List<int>();
            foreach (var entity in mRoutes.Values)
            {
                var root = entities.GetComponentData<CarrierRoot>(entity);
                if (root.TypeId == typeId) result.Add(root.Id);
            }
            return result.ToArray();
        }

        internal bool RegisterStoredTrait(Type traitType)
        {
            if (!Runtime.CanMutate || traitType != typeof(CarrierPayload)) return false;
            mPayloadRegistered = true;
            return true;
        }

        internal bool AttachStoredPayload(int carrierId, CarrierPayload payload)
        {
            if (!Runtime.CanMutate || !mPayloadRegistered || !TryGetStoredEntity(carrierId, out var entity)) return false;
            var entities = Runtime.Entities;
            if (entities.HasComponent<CarrierPayload>(entity)) return false;
            entities.AddComponentData(entity, payload);
            return true;
        }

        internal bool TryGetStoredPayload(int carrierId, out CarrierPayload payload)
        {
            payload = default;
            if (!TryGetStoredEntity(carrierId, out var entity)) return false;
            var entities = Runtime.Entities;
            if (!entities.HasComponent<CarrierPayload>(entity)) return false;
            payload = entities.GetComponentData<CarrierPayload>(entity);
            return true;
        }

        internal bool RemoveStoredPayload(int carrierId)
        {
            if (!Runtime.CanMutate || !TryGetStoredEntity(carrierId, out var entity)) return false;
            var entities = Runtime.Entities;
            return entities.RemoveComponent<CarrierPayload>(entity);
        }

        internal int[] FindStoredWithPayload()
        {
            var entities = Runtime.Entities;
            var result = new List<int>();
            foreach (var entity in mRoutes.Values)
                if (entities.HasComponent<CarrierPayload>(entity)) result.Add(entities.GetComponentData<CarrierRoot>(entity).Id);
            return result.ToArray();
        }

        internal struct CarrierRoot : IComponentData
        {
            public int Id;
            public int TypeId;
        }

        internal struct CarrierPayload : IComponentData
        {
            public int Value;
        }

        #endregion

        #region 通用属性与规则

        public delegate bool AttributeRule(AttributeRuleContext context, double parameter, out IReadOnlyList<CarrierModifier> modifiers);

        public readonly struct AttributeRuleContext
        {
            private readonly double[] mValues;

            internal AttributeRuleContext(double[] values) => mValues = values;
            public int Count => mValues?.Length ?? 0;
            public bool TryRead(int index, out double value)
            {
                value = default;
                if ((uint)index >= (uint)Count) return false;
                value = mValues[index];
                return true;
            }
        }

        private static bool CanConstructProjection(Type type) => !type.IsAbstract && type.GetConstructor(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
            null, Type.EmptyTypes, null) != null;

        public bool RegisterAttributeSet<T>(IReadOnlyDictionary<string, double> initialValues,
            Func<IReadOnlyDictionary<string, double>, T> createDto = null) where T : class, IDataTrait
        {
            var type = typeof(T);
            if (!Runtime.CanMutate || mTraitAttributeSets.ContainsKey(type) || mBufferTraits.ContainsKey(type)) return false;
            if (createDto != null && !CanConstructProjection(type)) return false;
            // 枚举调用方提供的字段时可能发生重入，写入目录前再次检查。
            if (!TryBuildAttributeSet(initialValues, null, type, createDto, out var definition) ||
                mBufferTraits.ContainsKey(type) || !mTraitAttributeSets.TryAdd(type, definition)) return false;
            mAttributeSets.Add(definition);
            return true;
        }

        public bool RegisterAttributeSet(string setKey, IReadOnlyDictionary<string, double> initialValues)
        {
            if (!Runtime.CanMutate || !IdKey.TryParse(setKey, true, out var key) || mKeyedAttributeSets.ContainsKey(key.Value) ||
                !TryBuildAttributeSet(initialValues, key.Value, null, null, out var definition) ||
                !mKeyedAttributeSets.TryAdd(key.Value, definition)) return false;
            mAttributeSets.Add(definition);
            return true;
        }

        private bool TryBuildAttributeSet(IReadOnlyDictionary<string, double> initialValues, string setKey, Type traitType,
            Func<IReadOnlyDictionary<string, double>, IDataTrait> createDto, out AttributeSetDefinition definition)
        {
            definition = null;
            if (initialValues == null || initialValues.Count == 0) return false;
            var slots = new Dictionary<string, int>(StringComparer.Ordinal);
            var keys = new List<string>(initialValues.Count);
            var values = new List<double>(initialValues.Count);
            foreach (var field in initialValues)
            {
                if (string.IsNullOrWhiteSpace(field.Key) || !IsFinite(field.Value) || !slots.TryAdd(field.Key, values.Count))
                    return false;
                keys.Add(field.Key);
                values.Add(field.Value);
            }
            if (values.Count == 0 || !Runtime.CanMutate) return false;
            definition = new AttributeSetDefinition(mAttributeSets.Count + 1, setKey, slots, keys.ToArray(), values.ToArray(), traitType, createDto);
            return true;
        }

        internal bool TryGetAttributeSet(string setKey, out AttributeSetDefinition definition)
        {
            definition = null;
            return IdKey.TryParse(setKey, true, out var key) && mKeyedAttributeSets.TryGetValue(key.Value, out definition);
        }

        internal bool TryGetTraitFields(Type type, out AttributeSetDefinition definition) =>
            mTraitAttributeSets.TryGetValue(type, out definition);

        public bool RegisterAttributeRule(string key, AttributeRule rule) => Runtime.CanMutate && rule != null &&
            IdKey.TryParse(key, true, out var parsed) && mAttributeRules.TryAdd(parsed.Value, rule);

        internal bool AttachStoredAttributeSet(int carrierId, Type traitType) =>
            traitType != null && mTraitAttributeSets.TryGetValue(traitType, out var definition) &&
            AttachStoredAttributeSets(carrierId, new[] { (definition, (IReadOnlyDictionary<string, double>)null) });

        // 未提供字段映射时挂全套默认值；提供映射时只挂列出的字段。
        internal bool AttachStoredAttributeSets(int carrierId,
            IReadOnlyList<(AttributeSetDefinition Definition, IReadOnlyDictionary<string, double> InitialValues)> sets)
        {
            if (!Runtime.CanMutate || !TryGetStoredEntity(carrierId, out var entity)) return false;
            if (sets.Count == 0) return true;
            var entities = Runtime.Entities;
            var occupied = new HashSet<int>();
            var hasBuffer = entities.HasBuffer<AttributeSlot>(entity);
            if (hasBuffer)
                foreach (var slot in entities.GetBuffer<AttributeSlot>(entity, isReadOnly: true)) occupied.Add(slot.SetId);

            var pending = new List<AttributeSlot>();
            foreach (var (definition, values) in sets)
            {
                if (definition == null || (uint)(definition.Id - 1) >= (uint)mAttributeSets.Count ||
                    mAttributeSets[definition.Id - 1] != definition || !occupied.Add(definition.Id)) return false;
                if (values == null)
                {
                    for (var i = 0; i < definition.InitialValues.Count; i++)
                        pending.Add(new AttributeSlot(definition.Id, i, definition.InitialValues[i]));
                    continue;
                }
                if (values.Count == 0) return false;
                foreach (var field in values)
                {
                    if (!definition.TryGetSlot(field.Key, out var slot) || !IsFinite(field.Value)) return false;
                    pending.Add(new AttributeSlot(definition.Id, slot, field.Value));
                }
            }

            var buffer = hasBuffer ? entities.GetBuffer<AttributeSlot>(entity) : entities.AddBuffer<AttributeSlot>(entity);
            buffer.EnsureCapacity(buffer.Length + pending.Count);
            foreach (var slot in pending) buffer.Add(slot);
            return true;
        }

        internal bool RemoveStoredAttributeSet(int carrierId, Type traitType)
        {
            if (!Runtime.CanMutate || traitType == null || !mTraitAttributeSets.TryGetValue(traitType, out var definition) ||
                !TryGetStoredEntity(carrierId, out var entity) || !Runtime.Entities.HasBuffer<AttributeSlot>(entity)) return false;
            var buffer = Runtime.Entities.GetBuffer<AttributeSlot>(entity);
            var removed = false;
            for (var i = buffer.Length - 1; i >= 0; i--)
            {
                if (buffer[i].SetId != definition.Id) continue;
                mContributions.Remove((entity, definition.Id, buffer[i].SlotId));
                buffer.RemoveAtSwapBack(i);
                removed = true;
            }
            return removed;
        }

        internal IReadOnlyDictionary<string, double> CopyStoredAttributeSet(int carrierId, Type traitType)
        {
            if (traitType == null || !mTraitAttributeSets.TryGetValue(traitType, out var definition) ||
                !TryGetStoredEntity(carrierId, out var entity) || !Runtime.Entities.HasBuffer<AttributeSlot>(entity)) return null;
            Dictionary<string, double> values = null;
            foreach (var slot in Runtime.Entities.GetBuffer<AttributeSlot>(entity, isReadOnly: true))
                if (slot.SetId == definition.Id)
                    (values ??= new Dictionary<string, double>(StringComparer.Ordinal)).Add(definition.FieldKeys[slot.SlotId], slot.Value);
            return values == null ? null : new System.Collections.ObjectModel.ReadOnlyDictionary<string, double>(values);
        }

        internal bool TryBindStoredAttribute(int carrierId, Type traitType, string key, out BoundAttribute attribute)
        {
            attribute = default;
            if (traitType == null || !mTraitAttributeSets.TryGetValue(traitType, out var definition) ||
                !definition.TryGetSlot(key, out var slot) || !TryGetStoredEntity(carrierId, out var entity)) return false;
            attribute = new BoundAttribute(this, entity, definition.Id, slot);
            return true;
        }

        internal bool TryGetStoredValue(BoundAttribute attribute, out double value)
        {
            value = default;
            return attribute.Owner == this && Runtime.CanAccess &&
                TryReadAttributeSlot(Runtime.Entities, attribute.Entity, attribute.SetId, attribute.SlotId, out value, false);
        }

        internal bool TryGetStoredBasis(BoundAttribute attribute, out double basis)
        {
            basis = default;
            return attribute.Owner == this && Runtime.CanAccess &&
                TryReadAttributeSlot(Runtime.Entities, attribute.Entity, attribute.SetId, attribute.SlotId, out basis, true);
        }

        // 扩展分两阶段提交基础值与结算结果。保留另一半，不用临时投影覆盖永久数值。
        internal bool TryWriteStoredPart(BoundAttribute target, double value, bool writeCurrent, out bool changed)
        {
            changed = false;
            if (target.Owner != this || !Runtime.CanMutate || !IsFinite(value) ||
                !TryReadAttributeSlot(Runtime.Entities, target.Entity, target.SetId, target.SlotId, out var other, writeCurrent))
                return false;
            return TryWriteAttributeSlot(Runtime.Entities, target.Entity, target.SetId, target.SlotId,
                writeCurrent ? other : value, writeCurrent ? value : other, out changed);
        }

        internal bool TrySetStoredValue(BoundAttribute target, double value, out bool changed)
        {
            changed = false;
            if (target.Owner != this || !Runtime.CanMutate || !IsFinite(value)) return false;
            double current = value;
            if ((mContributions.Count != 0 || Runtime.ModifierSource != null) &&
                !Runtime.RunAttributePhase(() => EvaluateCurrent(target, value, out current))) return false;
            return Runtime.CanMutate && TryWriteAttributeSlot(Runtime.Entities, target.Entity, target.SetId,
                target.SlotId, value, current, out changed);
        }

        internal bool[] ApplyStoredNumericPhase(IReadOnlyList<NumericOperation> operations) =>
            Array.ConvertAll(ApplyNumericBatch(operations), status => status == Status.Succeeded);

        internal Status[] ApplyNumericBatch(IReadOnlyList<NumericOperation> operations) =>
            Runtime.RunAttributePhase(() => EvaluateThenApply(CopyList(operations) ?? throw new ArgumentNullException(nameof(operations))));

        private Status[] EvaluateThenApply(NumericOperation[] operations)
        {
            var mmc = Architecture.GetUtility<IMMCUtility>();
            var groups = new Dictionary<(Entity, int, int), AttributeWrite>();
            var results = new Status[operations.Length];
            for (var i = 0; i < operations.Length && !Runtime.ClosingRequested; i++)
            {
                var operation = operations[i];
                var target = operation.Target;
                if (target.Owner != this || !TryReadAttributeSlot(Runtime.Entities, target.Entity,
                        target.SetId, target.SlotId, out var basis, true)) continue;
                var key = (target.Entity, target.SetId, target.SlotId);
                if (!groups.TryGetValue(key, out var group))
                    groups.Add(key, group = new AttributeWrite(target, basis));
                group.Operations.Add(i);
                if (operation.Rejection == Status.Conflict) group.Status = Status.Conflict;
                if (group.Status != Status.Succeeded) continue;
                if (operation.Rejection.HasValue || !TryGetModifiers(operation, out var modifiers))
                {
                    group.Status = Status.ValidationFailed;
                    continue;
                }
                for (var j = 0; j < modifiers.Count; j++) group.Modifiers.Add(modifiers[j]);
            }

            // 计算完所有字段才写入，规则始终看到共同前态。
            foreach (var group in groups.Values)
            {
                if (Runtime.ClosingRequested) return results;
                if (group.Status == Status.Succeeded &&
                    (!mmc.TryEvaluate(group.Basis, group.Modifiers, out group.NewBasis) ||
                     !EvaluateCurrent(group.Target, group.NewBasis, out group.Result)))
                    group.Status = Status.ValidationFailed;
            }
            if (Runtime.ClosingRequested) return results;
            foreach (var group in groups.Values)
            {
                if (group.Status == Status.Succeeded)
                {
                    var target = group.Target;
                    var buffer = Runtime.Entities.GetBuffer<AttributeSlot>(target.Entity);
                    buffer[FindSlot(buffer, target.SetId, target.SlotId)] =
                        new AttributeSlot(target.SetId, target.SlotId, group.NewBasis) { Value = group.Result };
                }
                foreach (var index in group.Operations) results[index] = group.Status;
            }
            return results;
        }

        private bool TryGetModifiers(NumericOperation operation, out IReadOnlyList<CarrierModifier> modifiers)
        {
            modifiers = operation.Modifiers;
            if (!operation.IsRule) return modifiers != null;
            if (!IsFinite(operation.Parameter) || !IdKey.TryParse(operation.RuleKey, true, out var key) ||
                !mAttributeRules.TryGetValue(key.Value, out var rule)) return false;

            var values = new double[operation.Inputs.Count];
            for (var i = 0; i < values.Length; i++)
                if (!TryGetStoredValue(operation.Inputs[i], out values[i])) return false;
            try
            {
                if (!rule(new AttributeRuleContext(values), operation.Parameter, out var generated)) return false;
                modifiers = CopyList(generated);
                return modifiers != null;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                UnityEngine.Debug.LogWarning($"Attribute rule '{key.Value}' failed: {error.Message}");
                return false;
            }
        }

        private static bool TryReadAttributeSlot(EntityManager entities, Entity entity, int setId, int slotId, out double value, bool readBasis)
        {
            value = default;
            if (!entities.Exists(entity) || !entities.HasBuffer<AttributeSlot>(entity)) return false;
            var buffer = entities.GetBuffer<AttributeSlot>(entity, isReadOnly: true);
            var index = FindSlot(buffer, setId, slotId);
            if (index < 0) return false;
            value = readBasis ? buffer[index].Basis : buffer[index].Value;
            return true;
        }

        private static bool TryWriteAttributeSlot(EntityManager entities, Entity entity, int setId, int slotId,
            double basis, double value, out bool changed)
        {
            changed = false;
            if (!IsFinite(value) || !entities.Exists(entity) || !entities.HasBuffer<AttributeSlot>(entity)) return false;
            var buffer = entities.GetBuffer<AttributeSlot>(entity);
            var index = FindSlot(buffer, setId, slotId);
            if (index < 0) return false;
            var slot = buffer[index];
            changed = slot.Value != value || slot.Basis != basis;
            if (changed)
            {
                slot.Basis = basis;
                slot.Value = value;
                buffer[index] = slot;
            }
            return true;
        }

        private static int FindSlot(DynamicBuffer<AttributeSlot> buffer, int setId, int slotId)
        {
            for (var i = 0; i < buffer.Length; i++)
                if (buffer[i].SetId == setId && buffer[i].SlotId == slotId) return i;
            return -1;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static T[] CopyList<T>(IReadOnlyList<T> input)
        {
            if (input == null) return null;
            var copy = new T[input.Count];
            for (var i = 0; i < copy.Length; i++) copy[i] = input[i];
            return copy;
        }

        private struct AttributeSlot : IBufferElementData
        {
            public int SetId;
            public int SlotId;
            public double Basis;
            public double Value;

            public AttributeSlot(int setId, int slotId, double initial) =>
                (SetId, SlotId, Basis, Value) = (setId, slotId, initial, initial);
        }

        internal sealed class AttributeSetDefinition
        {
            private readonly Dictionary<string, int> mSlots;
            internal readonly int Id;
            internal readonly string Key;
            internal readonly Type TraitType;
            internal readonly IReadOnlyList<string> FieldKeys;
            internal readonly IReadOnlyList<double> InitialValues;
            internal readonly Func<IReadOnlyDictionary<string, double>, IDataTrait> CreateDto;

            internal AttributeSetDefinition(int id, string key, Dictionary<string, int> slots, string[] fieldKeys,
                double[] initialValues, Type traitType, Func<IReadOnlyDictionary<string, double>, IDataTrait> createDto)
            {
                (Id, Key, mSlots, TraitType, CreateDto) = (id, key, slots, traitType, createDto);
                FieldKeys = Array.AsReadOnly(fieldKeys);
                InitialValues = Array.AsReadOnly(initialValues);
            }

            internal bool TryGetSlot(string fieldKey, out int slot)
            {
                slot = default;
                return fieldKey != null && mSlots.TryGetValue(fieldKey, out slot);
            }
        }

        internal readonly struct BoundAttribute
        {
            internal readonly ECSCarrierService Owner;
            internal readonly Entity Entity;
            internal readonly int SetId;
            internal readonly int SlotId;

            internal BoundAttribute(ECSCarrierService owner, Entity entity, int setId, int slotId) =>
                (Owner, Entity, SetId, SlotId) = (owner, entity, setId, slotId);
        }

        internal readonly struct NumericOperation
        {
            internal readonly BoundAttribute Target;
            internal readonly bool IsRule;
            internal readonly string RuleKey;
            internal readonly double Parameter;
            internal readonly IReadOnlyList<BoundAttribute> Inputs;
            internal readonly IReadOnlyList<CarrierModifier> Modifiers;
            internal readonly Status? Rejection;

            internal NumericOperation(BoundAttribute target, Status rejection)
            {
                this = default;
                Target = target;
                Rejection = rejection;
            }

            internal NumericOperation(BoundAttribute target, IReadOnlyList<CarrierModifier> modifiers)
            {
                this = default;
                Target = target;
                var frozen = CopyList(modifiers);
                Modifiers = frozen == null ? null : Array.AsReadOnly(frozen);
            }

            internal NumericOperation(BoundAttribute target, string ruleKey, double parameter, IReadOnlyList<BoundAttribute> inputs)
            {
                this = default;
                Target = target;
                IsRule = true;
                RuleKey = ruleKey;
                Parameter = parameter;
                Inputs = Array.AsReadOnly(CopyList(inputs) ?? Array.Empty<BoundAttribute>());
            }
        }

        private sealed class AttributeWrite
        {
            internal readonly BoundAttribute Target;
            internal readonly double Basis;
            internal readonly List<int> Operations = new();
            internal readonly List<CarrierModifier> Modifiers = new();
            internal Status Status = CarrierOperationStatus.Succeeded;
            internal double NewBasis, Result;

            internal AttributeWrite(BoundAttribute target, double basis) => (Target, Basis) = (target, basis);
        }

        #endregion

        #region 快照投影与公开实例入口

        internal bool AttachBatchTrait(int id, Type trait, string descriptor)
        {
            if (descriptor != null || trait == null) return false;
            if (mBufferTraits.TryGetValue(trait, out var buffer)) return AttachStoredBuffer(id, buffer);
            return mTraitAttributeSets.TryGetValue(trait, out var definition) &&
                definition.CreateDto != null && AttachStoredAttributeSet(id, trait);
        }

        internal bool RemoveBatchTrait(int id, Type trait) =>
            trait != null && mBufferTraits.TryGetValue(trait, out var buffer)
                ? RemoveStoredBuffer(id, buffer) : RemoveStoredAttributeSet(id, trait);

        internal SnapshotRow CaptureRow(int id, ECSTagService tags)
        {
            if (!TryGetStoredEntity(id, out var entity)) return null;
            var entities = Runtime.Entities;
            var root = entities.GetComponentData<CarrierRoot>(entity);
            var traits = new Dictionary<Type, SnapshotTrait>();
            Dictionary<int, Dictionary<string, double>> traitValues = null;
            Dictionary<int, Dictionary<string, double>> keyedAttributes = null;
            if (entities.HasBuffer<AttributeSlot>(entity))
            {
                foreach (var slot in entities.GetBuffer<AttributeSlot>(entity, isReadOnly: true))
                {
                    var definition = mAttributeSets[slot.SetId - 1];
                    if (definition.Key == null && definition.CreateDto == null) continue;
                    var sets = definition.Key != null
                        ? (keyedAttributes ??= new Dictionary<int, Dictionary<string, double>>())
                        : (traitValues ??= new Dictionary<int, Dictionary<string, double>>());
                    if (!sets.TryGetValue(slot.SetId, out var fields))
                        sets.Add(slot.SetId, fields = new Dictionary<string, double>(StringComparer.Ordinal));
                    fields.Add(definition.FieldKeys[slot.SlotId], slot.Value);
                }
            }

            if (traitValues != null)
                foreach (var entry in traitValues)
                {
                    var definition = mAttributeSets[entry.Key - 1];
                    var values = new System.Collections.ObjectModel.ReadOnlyDictionary<string, double>(entry.Value);
                    if (!AddProjection(definition.TraitType, values, definition.CreateDto(values))) return null;
                }
            foreach (var entry in mBufferTraits)
                if (entry.Value.IsMounted(entities, entity) &&
                    !AddProjection(entry.Key, null, entry.Value.Project(entities, entity))) return null;
            return new SnapshotRow(entity, root.TypeId, traits, tags.CopyStoredTags(id), Runtime.CaptureExtension(entity), keyedAttributes,
                CaptureReference(entity));

            bool AddProjection(Type type, IReadOnlyDictionary<string, double> values, IDataTrait dto)
            {
                if (Runtime.ClosingRequested) return false;
                if (dto == null || dto.GetType() != type)
                    throw new InvalidOperationException("The Trait projection must produce an instance of the registered type.");
                traits.Add(type, new SnapshotTrait(values, dto));
                return !Runtime.ClosingRequested;
            }
        }

        public int TotalCarrierCount => Runtime.Published.CarrierCount;
        public int TotalTraitCount => Runtime.Published.TraitCount;
        public int CreateCarrier(int typeId) => 0;
        public int CreateCarrier(string typeName) => 0;
        public bool DestroyCarrier(int carrierId) => false;
        public bool IsCarrierValid(int carrierId) => Runtime.Published.TryGet(carrierId, out _);
        public int GetCarrierTypeId(int carrierId) => Runtime.Published.TryGet(carrierId, out var row) ? row.TypeId : 0;
        public IEnumerable<int> GetCarriersByType(int typeId) => Runtime.Published.ByType(typeId);
        public int GetCarrierCount(int typeId) => Runtime.Published.CountByType(typeId);
        public IEnumerable<int> GetAllCarriers() => Runtime.Published.AllIds();
        public bool AddTrait(int carrierId, Type traitType, string serializedData = null) => false;
        public bool AddTrait<T>(int carrierId) where T : class, IDataTrait => false;
        public bool RemoveTrait<T>(int carrierId) where T : class, IDataTrait => false;
        public T GetTrait<T>(int carrierId) where T : class, IDataTrait =>
            Runtime.Published.TryGet(carrierId, out var row) && row.Traits.TryGetValue(typeof(T), out var trait) ? (T)trait.CreateDto() : null;
        public bool HasTrait<T>(int carrierId) where T : class, IDataTrait =>
            Runtime.Published.TryGet(carrierId, out var row) && row.Traits.ContainsKey(typeof(T));
        public IEnumerable<IDataTrait> GetAllTraits(int carrierId) => Runtime.Published.TryGet(carrierId, out var row)
            ? row.Traits.Values.Select(trait => trait.CreateDto()).ToArray() : Array.Empty<IDataTrait>();
        public IEnumerable<Type> GetTraitTypes(int carrierId) => Runtime.Published.TryGet(carrierId, out var row)
            ? row.Traits.Keys.ToArray() : Array.Empty<Type>();
        public IEnumerable<int> FindCarriersWithTrait<T>() where T : class, IDataTrait => Runtime.Published.ByTraits(new[] { typeof(T) });
        public IEnumerable<int> FindCarriersWithTraits(params Type[] traitTypes) => Runtime.Published.ByTraits(traitTypes);
        public void RegisterIndex(ICarrierIndex index) => throw new NotSupportedException("ECS does not support mutable carrier indexes.");
        public bool UnregisterIndex(string name) => false;
        public ICarrierIndex GetIndex(string name) => null;
        public bool TryGetIndex<TIndex>(string name, out TIndex index) where TIndex : class, ICarrierIndex
        {
            index = null;
            return false;
        }
        public IReadOnlyCollection<ICarrierIndex> GetAllIndexes() => Array.Empty<ICarrierIndex>();
        public bool TryGetValue(int carrierId, Type traitType, string valueKey, out double value)
        {
            value = default;
            return traitType != null && valueKey != null && Runtime.Published.TryGet(carrierId, out var row) &&
                row.Traits.TryGetValue(traitType, out var trait) && trait.Values.TryGetValue(valueKey, out value);
        }
        public bool TryGetAttributeValue(int carrierId, string setKey, string fieldKey, out double value)
        {
            value = default;
            return TryGetAttributeSet(setKey, out var definition) && TryGetAttributeValue(carrierId, definition, fieldKey, out value);
        }

        internal bool TryGetAttributeValue(int carrierId, AttributeSetDefinition definition, string fieldKey, out double value)
        {
            if (definition.TraitType != null)
                return TryGetValue(carrierId, definition.TraitType, fieldKey, out value);
            value = default;
            return fieldKey != null && Runtime.Published.TryGet(carrierId, out var row) &&
                row.TryGetAttributeValue(definition.Id, fieldKey, out value);
        }

        public bool ModifyValue(int carrierId, Type traitType, string valueKey, IReadOnlyList<CarrierModifier> modifiers) =>
            Submit(new[] { CarrierOperation.ModifyValue(carrierId, traitType, valueKey, modifiers) }).State == CarrierBatchState.Queued;
        public bool Supports(CarrierOperationKind kind) => kind >= CarrierOperationKind.CreateCarrier && kind <= CarrierOperationKind.ModifyValuesAtomically;
        public CarrierBatchResult Submit(IReadOnlyList<CarrierOperation> operations) => Runtime.Submit(operations);

        #endregion
    }
}
