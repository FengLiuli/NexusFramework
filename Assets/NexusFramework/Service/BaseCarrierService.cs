using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexusFramework.Identity;
using UnityEngine;

namespace NexusFramework.DataCarrier
{
    public sealed partial class BaseCarrierService : AbstractService, ICarrierService, IIdDomainConsumer, IComponentDependencies, ICarrierBatchCapabilities, ICarrierNumerics
    {
        #region 装配与生命周期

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
            typeof(IIDService), typeof(ITagService), typeof(ICarrierModel), typeof(IMMCUtility)
        });
        private BaseCarrierModel model;
        private IMMCUtility mmc;
        private Dictionary<int, BaseCarrierModel.TypePartition> partitions => model.Partitions;
        private Dictionary<int, BaseCarrierModel.TypePartition> routes => model.Routes;
        private Dictionary<string, ICarrierIndex> indexesByTable => model.IndexesByTable;
        // 注册表变更时丢弃缓存，不修改正在锁外派发的快照。
        private ICarrierIndex[] destroyIndexSnapshot;
        private readonly object lockObject = new();
        private IIDService ids;
        private IdDomainAccess typeAccess;
        private IdDomainAccess instanceAccess;
        private readonly Func<int, bool> canDestroy;
        private readonly List<(string Domain, int Id)> pendingReleases = new();
        private int releaseDeferralDepth;
        private bool disposed = true;

        public BaseCarrierService(Func<int, bool> canDestroy = null) => this.canDestroy = canDestroy;
        private ITagService TagService => Architecture?.GetService<ITagService>();

        public IReadOnlyCollection<Type> RequiredContracts => Dependencies;
        public CarrierReadMode ReadMode => CarrierReadMode.Realtime;

        IReadOnlyList<IdDomainDeclaration> IIdDomainConsumer.IdDomains => Domains;

        void IIdDomainConsumer.BindIdDomain(IIDService service, IdDomainAccess access)
        {
            if (!ReferenceEquals(Architecture?.GetService<IIDService>(), service) || service == null || access == null)
                throw new ArgumentException("Carrier domain access must belong to the selected ID service.", nameof(access));
            switch (access.Domain)
            {
                case TypeDomain when !access.IsPrefix && access.Allows(service, TypeDomain) &&
                                     typeAccess?.Allows(service, TypeDomain) != true:
                    typeAccess = access;
                    break;
                case InstanceDomainPrefix when access.IsPrefix && access.Allows(service, InstanceDomainPrefix + "_") &&
                                               instanceAccess?.Allows(service, InstanceDomainPrefix + "_") != true:
                    instanceAccess = access;
                    break;
                case RetiredInstanceDomain when !access.IsPrefix && access.Allows(service, RetiredInstanceDomain):
                    // 保留旧名称，但不持有写入凭证。
                    return;
                default:
                    throw new ArgumentException("Unexpected or already bound carrier domain.", nameof(access));
            }
            ids = service;
        }

        protected override void OnInit()
        {
            if (!ReferenceEquals(Architecture.GetService<ICarrierService>(), this))
                throw new InvalidOperationException("BaseCarrierService must be the registered ICarrierService to own ICarrierModel.");
            model = Architecture.GetModel<ICarrierModel>() as BaseCarrierModel
                ?? throw new InvalidOperationException("BaseCarrierService requires BaseCarrierModel registered as ICarrierModel.");
            mmc = Architecture.GetUtility<IMMCUtility>();
            disposed = false;
        }

        protected override void OnDeinit()
        {
            lock (lockObject)
            {
                disposed = true;
                contributions.Clear();
                dependents.Clear();
                traitLayouts.Clear();
                if (model == null) return;
                foreach (var partition in partitions.Values)
                    foreach (var traits in partition.TraitsByCarrier.Values)
                        foreach (var trait in traits.Values) DestroyTrait(trait);
                routes.Clear();
                partitions.Clear();
                pendingReleases.Clear();
                indexesByTable.Clear();
                destroyIndexSnapshot = null;
                model = null;
                mmc = null;
            }
        }

        #endregion

        #region 批次与延期回收

        public bool Supports(CarrierOperationKind kind) => kind is CarrierOperationKind.CreateCarrier or CarrierOperationKind.AddTrait or
            CarrierOperationKind.ModifyValue or CarrierOperationKind.AddTag or CarrierOperationKind.DestroyCarrier;

        public CarrierBatchResult Submit(IReadOnlyList<CarrierOperation> operations)
        {
            var owner = Architecture;
            if (!NexusFramework.Architecture.TryEnterCoreExecution(owner, out var scope)) return CarrierBatchResult.Rejected;
            using var execution = scope;
            var frozen = CarrierOperation.Freeze(operations);
            if (frozen == null || frozen.Any(operation => operation != null && !Supports(operation.Kind)) ||
                owner is Architecture { CanAcceptCoreWork: false } || !TryDeferReleases()) return CarrierBatchResult.Rejected;
            try
            {
                // 已受理的步骤不再走公开入口的受理检查。
                var tags = TagService;
                Func<int, string, bool> addTag = tags is BaseTagService baseTags ? baseTags.AddTagInExecution : tags.AddTag;
                return CarrierBatchExecutor.Execute(frozen, CreateCarrierInExecution, AddTraitInExecution,
                    ModifyValueInExecution, addTag, DestroyCarrierInExecution);
            }
            finally { ResumeReleases(); }
        }

        private bool TryDeferReleases()
        {
            lock (lockObject)
            {
                if (disposed) return false;
                releaseDeferralDepth++;
                return true;
            }
        }

        private void ResumeReleases()
        {
            lock (lockObject)
            {
                if (--releaseDeferralDepth != 0 || pendingReleases.Count == 0) return;
                if (disposed)
                {
                    pendingReleases.Clear();
                    return;
                }

                // 先摘除本轮记录，避免替代 ID 服务同步重入时重复回收。
                var releases = pendingReleases.ToArray();
                pendingReleases.Clear();
                List<Exception> failures = null;
                foreach (var (domain, id) in releases)
                {
                    if (disposed) break;
                    try { ids.Release(domain, id, instanceAccess); }
                    catch (Exception ex) { (failures ??= new List<Exception>()).Add(ex); }
                }
                if (failures != null) throw new AggregateException("Failed to release deferred carrier IDs.", failures);
            }
        }

        #endregion

        #region 类型注册

        public int RegisterType(string typeName)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return 0;
            using (scope) return RegisterTypeInExecution(typeName);
        }

        private int RegisterTypeInExecution(string typeName)
        {
            lock (lockObject)
            {
                if (disposed || !IdKey.TryParse(typeName, false, out var key)) return 0;
                if (ids.TryGetId(TypeDomain, key.Value, out var existing) && partitions.ContainsKey(existing))
                    return existing;

                var domain = InstanceDomainPrefix + key.Value;
                if (!ids.TryOpenDomain(domain, instanceAccess)) return 0;
                var id = ids.Intern(TypeDomain, key.Value, typeAccess);
                if (id <= 0 || disposed) return 0;
                if (partitions.TryGetValue(id, out var current))
                    return current.TypeKey == key.Value ? id : 0;

                partitions.Add(id, new BaseCarrierModel.TypePartition(id, key.Value, domain));
                return id;
            }
        }

        public bool IsTypeRegistered(string typeName)
        {
            return GetTypeId(typeName) > 0;
        }

        public int GetTypeId(string typeName)
        {
            lock (lockObject)
                return !disposed && ids.TryGetId(TypeDomain, typeName, out var id) && partitions.ContainsKey(id) ? id : 0;
        }

        public string GetTypeName(int typeId)
        {
            lock (lockObject)
                return !disposed && partitions.TryGetValue(typeId, out var partition) ? partition.TypeKey : null;
        }

        #endregion

        #region 载体管理

        public int CreateCarrier(int typeId)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return 0;
            using (scope) return CreateCarrierInExecution(typeId);
        }

        private int CreateCarrierInExecution(int typeId)
        {
            if (typeId == 0)
            {
                Debug.LogError("Cannot create carrier with Invalid type");
                return 0;
            }

            lock (lockObject)
            {
                if (disposed || !partitions.TryGetValue(typeId, out var partition))
                {
                    Debug.LogError($"Type ID {typeId} is not registered");
                    return 0;
                }

                var id = ids.Allocate(partition.Domain, access: instanceAccess);
                if (id <= 0)
                {
                    Debug.LogError("Carrier instance allocator exhausted");
                    return 0;
                }

                if (routes.ContainsKey(id))
                {
                    Debug.LogError($"Carrier allocator returned an occupied handle: {id}");
                    return 0;
                }

                partition.TraitsByCarrier.Add(id, new Dictionary<Type, IDataTrait>());
                routes.Add(id, partition);
                return id;
            }
        }

        public int CreateCarrier(string typeName)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return 0;
            using (scope) return CreateCarrierInExecution(typeName);
        }

        private int CreateCarrierInExecution(string typeName)
        {
            var typeId = RegisterTypeInExecution(typeName);
            return typeId == 0 ? 0 : CreateCarrierInExecution(typeId);
        }

        public bool DestroyCarrier(int carrierId)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return false;
            using (scope) return DestroyCarrierInExecution(carrierId);
        }

        private bool DestroyCarrierInExecution(int carrierId)
        {
            if (carrierId <= 0 || canDestroy?.Invoke(carrierId) == false)
                return false;

            ICarrierIndex[] indexSnapshot;
            string domain;
            lock (lockObject)
            {
                if (model == null || !routes.TryGetValue(carrierId, out var partition) || !DetachNumbers(carrierId)) return false;
                routes.Remove(carrierId);
                domain = partition.Domain;
                var traits = partition.TraitsByCarrier[carrierId];
                partition.TraitsByCarrier.Remove(carrierId);
                foreach (var pair in traits)
                {
                    partition.UnindexTrait(carrierId, pair.Key);
                    DestroyTrait(pair.Value);
                }

                indexSnapshot = destroyIndexSnapshot ??= indexesByTable.Count == 0
                    ? Array.Empty<ICarrierIndex>()
                    : indexesByTable.Values.ToArray();
            }

            // 锁外协调其他服务；通知完成前不允许复用旧句柄。
            var clean = true;
            foreach (var index in indexSnapshot)
            {
                try { index.OnCarrierRemoved(carrierId); }
                catch (Exception error)
                {
                    clean = false;
                    Debug.LogError($"Carrier index '{index.Name}' OnCarrierRemoved failed: {error.Message}");
                }
            }
            TagService.OnCarrierDestroyed(carrierId);
            var notification = new CarrierDestroyedEvent { Carrier = carrierId };
            NexusFramework.Architecture.SendAcceptedCoreNotification(Architecture, notification);
            lock (lockObject)
            {
                if (!clean || disposed) return true;
                if (releaseDeferralDepth != 0) pendingReleases.Add((domain, carrierId));
                else ids.Release(domain, carrierId, instanceAccess);
                return true;
            }
        }

        public bool IsCarrierValid(int carrierId)
        {
            lock (lockObject) return model != null && routes.ContainsKey(carrierId);
        }

        public int GetCarrierTypeId(int carrierId)
        {
            lock (lockObject) return model != null && routes.TryGetValue(carrierId, out var partition) ? partition.TypeId : 0;
        }

        public IEnumerable<int> GetCarriersByType(int typeId)
        {
            lock (lockObject)
            {
                return model != null && partitions.TryGetValue(typeId, out var partition)
                    ? partition.TraitsByCarrier.Keys.ToList()
                    : Enumerable.Empty<int>();
            }
        }

        public int GetCarrierCount(int typeId)
        {
            lock (lockObject)
            {
                return model != null && partitions.TryGetValue(typeId, out var partition) ? partition.TraitsByCarrier.Count : 0;
            }
        }

        public IEnumerable<int> GetAllCarriers()
        {
            lock (lockObject)
            {
                return model == null ? Enumerable.Empty<int>() : routes.Keys.ToList();
            }
        }

        #endregion

        #region 特征管理

        public bool AddTrait<T>(int carrierId) where T : class, IDataTrait => AddTrait(carrierId, typeof(T));

        public bool AddTrait(int carrierId, Type traitType, string serializedData = null)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return false;
            using (scope) return AddTraitInExecution(carrierId, traitType, serializedData);
        }

        private bool AddTraitInExecution(int carrierId, Type traitType, string serializedData)
        {
            if (traitType == null || traitType.IsAbstract || !typeof(IDataTrait).IsAssignableFrom(traitType)) return false;
            lock (lockObject)
            {
                if (!TryGetCarrierTraitsUnsafe(carrierId, out var traits) || traits.ContainsKey(traitType)) return false;
                var trait = CreateTraitInstance(traitType);
                if (trait == null) return false;
                try
                {
                    if (serializedData != null) trait.FromJson(serializedData);
                    if (TryGetCarrierTraitsUnsafe(carrierId, out var current, out var partition) &&
                        ReferenceEquals(current, traits) && AttachTrait(partition, carrierId, traits, traitType, trait)) return true;
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"Failed to initialize trait '{traitType.FullName}': {error.Message}");
                }
                DestroyTrait(trait);
                return false;
            }
        }

        private bool AttachTrait(BaseCarrierModel.TypePartition partition, int carrierId,
            Dictionary<Type, IDataTrait> traits, Type traitType, IDataTrait trait)
        {
            if (!InitializeNumbers(trait) || !traits.TryAdd(traitType, trait)) return false;
            partition.IndexTrait(carrierId, traitType);
            return true;
        }

        public bool TryGetValue(int carrierId, Type traitType, string valueKey, out double value)
        {
            lock (lockObject)
            {
                if (TryGetNumeric(new CarrierField(carrierId, traitType, valueKey), out var number))
                {
                    value = number.CurrentValue;
                    return true;
                }
                value = default;
                return GetNumericTrait(carrierId, traitType)?.TryGetValue(valueKey, out value) == true;
            }
        }

        public bool ModifyValue(int carrierId, Type traitType, string valueKey, IReadOnlyList<CarrierModifier> modifiers)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return false;
            using (scope) return ModifyValueInExecution(carrierId, traitType, valueKey, modifiers);
        }

        private bool ModifyValueInExecution(int carrierId, Type traitType, string valueKey, IReadOnlyList<CarrierModifier> modifiers)
        {
            lock (lockObject)
            {
                var field = new CarrierField(carrierId, traitType, valueKey);
                if (Resolve(field, out var owner, out var slot))
                {
                    // 读取外部列表可能重入摘挂；不能把旧请求交给复用同一地址的新 Trait。
                    var frozen = CarrierOperation.Freeze(modifiers);
                    if (!Resolve(field, out var currentOwner, out _) || !ReferenceEquals(owner, currentOwner)) return false;
                    var original = slot.Read(owner);
                    if (!mmc.TryEvaluate(original.BaseValue, frozen, out var updated) || !double.IsFinite(updated) ||
                        !Resolve(field, out currentOwner, out _) || !ReferenceEquals(owner, currentOwner) ||
                        slot.Read(owner).BaseValue != original.BaseValue) return false;
                    var basis = slot.Clamp(updated);
                    if (contributions.Count == 0)
                    {
                        slot.Write(owner, new NumericData(basis));
                        return true;
                    }
                    return Settle(contributions, new HashSet<CarrierField> { field }, field, basis);
                }
                var trait = GetNumericTrait(carrierId, traitType);
                return trait != null && trait.TryGetValue(valueKey, out var current)
                    && mmc.TryEvaluate(current, modifiers, out var result) && trait.TrySetValue(valueKey, result);
            }
        }

        private bool TryGetCarrierTraitsUnsafe(int carrierId, out Dictionary<Type, IDataTrait> traits) =>
            TryGetCarrierTraitsUnsafe(carrierId, out traits, out _);

        private bool TryGetCarrierTraitsUnsafe(int carrierId, out Dictionary<Type, IDataTrait> traits,
            out BaseCarrierModel.TypePartition partition)
        {
            traits = null;
            partition = null;
            return model != null && routes.TryGetValue(carrierId, out partition) &&
                   partition.TraitsByCarrier.TryGetValue(carrierId, out traits);
        }

        private ICarrierNumericTrait GetNumericTrait(int carrierId, Type traitType) =>
            traitType != null && TryGetCarrierTraitsUnsafe(carrierId, out var traits)
                && traits.TryGetValue(traitType, out var trait) ? trait as ICarrierNumericTrait : null;

        public bool RemoveTrait<T>(int carrierId) where T : class, IDataTrait
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return false;
            using var execution = scope;
            lock (lockObject)
            {
                var traitType = typeof(T);
                if (!TryGetCarrierTraitsUnsafe(carrierId, out var traits, out var partition) ||
                    !traits.ContainsKey(traitType) || !DetachNumbers(carrierId, traitType) ||
                    !traits.Remove(traitType, out var trait)) return false;

                partition.UnindexTrait(carrierId, traitType);
                DestroyTrait(trait);
                return true;
            }
        }

        public T GetTrait<T>(int carrierId) where T : class, IDataTrait
        {
            lock (lockObject)
            {
                if (!TryGetCarrierTraitsUnsafe(carrierId, out var traits))
                    return null;

                var traitType = typeof(T);

                return traits.TryGetValue(traitType, out var trait)
                    ? CopyTrait(trait) as T
                    : null;
            }
        }

        public bool HasTrait<T>(int carrierId) where T : class, IDataTrait
        {
            lock (lockObject)
            {
                if (!TryGetCarrierTraitsUnsafe(carrierId, out var traits))
                    return false;

                return traits.ContainsKey(typeof(T));
            }
        }

        public IEnumerable<IDataTrait> GetAllTraits(int carrierId)
        {
            lock (lockObject)
            {
                return TryGetCarrierTraitsUnsafe(carrierId, out var traits)
                    ? traits.Values.Select(CopyTrait).ToList()
                    : Enumerable.Empty<IDataTrait>();
            }
        }

        public IEnumerable<Type> GetTraitTypes(int carrierId)
        {
            lock (lockObject)
            {
                return TryGetCarrierTraitsUnsafe(carrierId, out var traits)
                    ? traits.Keys.ToList()
                    : Enumerable.Empty<Type>();
            }
        }

        #endregion

        #region 查询功能

        public IEnumerable<int> FindCarriersWithTrait<T>() where T : class, IDataTrait
        {
            return FindCarriersWithTraits(typeof(T));
        }

        public IEnumerable<int> FindCarriersWithTraits(params Type[] traitTypes)
        {
            if (traitTypes == null || traitTypes.Length == 0 || Array.IndexOf(traitTypes, null) >= 0)
                return Enumerable.Empty<int>();

            lock (lockObject)
            {
                if (model == null) return Enumerable.Empty<int>();
                var result = new List<int>();
                foreach (var partition in partitions.Values)
                {
                    IEnumerable<int> matches = null;
                    foreach (var traitType in traitTypes)
                    {
                        if (!partition.TraitIndex.TryGetValue(traitType, out var carriers))
                        {
                            matches = null;
                            break;
                        }
                        matches = matches == null ? carriers : matches.Intersect(carriers);
                    }
                    if (matches != null) result.AddRange(matches);
                }
                return result;
            }
        }

        #endregion

        #region 索引表管理

        public void RegisterIndex(ICarrierIndex index)
        {
            if (index == null || string.IsNullOrEmpty(index.Name))
            {
                Debug.LogWarning("[CarrierManager] RegisterIndex skipped: null index or empty name");
                return;
            }

            lock (lockObject)
            {
                if (disposed)
                {
                    Debug.LogWarning($"[CarrierManager] RegisterIndex skipped: manager disposed (table '{index.Name}')");
                    return;
                }

                if (indexesByTable.TryGetValue(index.Name, out var existing))
                {
                    if (ReferenceEquals(existing, index)) return;
                    Debug.LogWarning(
                        $"[CarrierManager] RegisterIndex skipped: table name '{index.Name}' already registered by {existing.GetType().Name}");
                    return;
                }

                indexesByTable[index.Name] = index;
                destroyIndexSnapshot = null;
            }

            if (index is ICarrierIndexOwner owned) owned.SetOwner(this);
        }

        public bool UnregisterIndex(string name)
        {
            lock (lockObject)
            {
                if (model == null || !indexesByTable.Remove(name)) return false;
                destroyIndexSnapshot = null;
                return true;
            }
        }

        public ICarrierIndex GetIndex(string name)
        {
            lock (lockObject)
            {
                return model == null ? null : indexesByTable.GetValueOrDefault(name);
            }
        }

        public bool TryGetIndex<TIndex>(string name, out TIndex index) where TIndex : class, ICarrierIndex
        {
            index = GetIndex(name) as TIndex;
            return index != null;
        }

        public IReadOnlyCollection<ICarrierIndex> GetAllIndexes()
        {
            lock (lockObject)
            {
                return model == null ? Array.Empty<ICarrierIndex>() : indexesByTable.Values.ToArray();
            }
        }

        #endregion

        #region 序列化

        public string SerializeCarrier(int carrierId)
        {
            if (carrierId <= 0)
                return null;

            // Tag 从 Tag 服务读取，且必须在进入本类锁之前取完。
            var tags = TagService?.GetTags(carrierId)
                           .OrderBy(key => key, StringComparer.Ordinal)
                           .ToArray()
                       ?? Array.Empty<string>();

            lock (lockObject)
            {
                // 存在性检查放进锁内：锁外判活后并发销毁会让下面的索引抛 KeyNotFound。
                if (!TryGetCarrierTraitsUnsafe(carrierId, out var traits, out var partition))
                    return null;

                var carrierData = new CarrierSerializationData
                {
                    typeKey = partition.TypeKey,
                    traits = traits.Values.Select(SerializeTrait).ToArray(),
                    tags = tags
                };

                return JsonUtility.ToJson(carrierData);
            }
        }

        public int DeserializeCarrier(string json)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return 0;
            using var execution = scope;
            try
            {
                // Trait 回调可能销毁正在恢复的实例，恢复结束前不能重新分配其句柄。
                if (!TryDeferReleases()) return 0;
                int carrierId;
                Dictionary<Type, IDataTrait> restoredTraits;
                try { carrierId = RestoreCarrier(json, out restoredTraits); }
                finally { ResumeReleases(); }

                // 可替换的 ID 服务在回收时也可能同步重入，需在回收完成后确认实例身份。
                lock (lockObject)
                    return carrierId > 0 && IsRestoreTarget(carrierId, restoredTraits) ? carrierId : 0;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to deserialize carrier: {ex.Message}");
                return 0;
            }
        }

        private int RestoreCarrier(string json, out Dictionary<Type, IDataTrait> restoredTraits)
        {
            restoredTraits = null;
            var carrierData = JsonUtility.FromJson<CarrierSerializationData>(json);
            if (carrierData == null || string.IsNullOrEmpty(carrierData.typeKey))
            {
                Debug.LogWarning("[Carrier] Deserialization rejected: missing typeKey.");
                return 0;
            }

            var typeId = RegisterTypeInExecution(carrierData.typeKey);
            if (typeId == 0)
            {
                Debug.LogWarning($"[Carrier] Unknown typeKey '{carrierData.typeKey}'.");
                return 0;
            }

            var carrierId = CreateCarrierInExecution(typeId);
            if (carrierId <= 0)
                return 0;

            lock (lockObject)
            {
                if (!TryGetCarrierTraitsUnsafe(carrierId, out restoredTraits, out var partition)) return 0;
                // 恢复特征数据。单个 Trait 失败不应拖垮整个载体。
                foreach (var traitData in carrierData.traits ?? Array.Empty<TraitSerializationData>())
                {
                    if (!IsRestoreTarget(carrierId, restoredTraits)) return 0;
                    var traitType = ResolveTraitType(traitData);
                    if (traitType == null || !typeof(IDataTrait).IsAssignableFrom(traitType))
                    {
                        Debug.LogWarning(
                            $"[Carrier] Unknown trait type '{traitData.typeName}' " +
                            $"when restoring {carrierId}, skipped");
                        continue;
                    }

                    var trait = CreateTraitInstance(traitType);
                    if (trait == null) continue;

                    var attached = false;
                    try
                    {
                        if (!IsRestoreTarget(carrierId, restoredTraits)) return 0;
                        try
                        {
                            trait.FromJson(traitData.data);
                        }
                        catch (Exception ex)
                        {
                            Debug.LogWarning(
                                $"[Carrier] Failed to restore trait '{traitType.Name}' " +
                                $"on {carrierId}: {ex.Message}");
                            continue;
                        }

                        if (!IsRestoreTarget(carrierId, restoredTraits)) return 0;
                        // 读档：按 key 重建运行时 id，写回 Trait 字段。
                        if (trait is not IIdRefTrait)
                        {
                            RestoreIdFields(trait, traitData.idRefs);
                        }
                        else if (trait is IIdRefTrait idRefTrait && traitData.idRefs is { Length: > 0 })
                        {
                            var refs = ResolveSerializedRefs(traitData.idRefs);
                            if (!IsRestoreTarget(carrierId, restoredTraits)) return 0;
                            try
                            {
                                idRefTrait.ApplyIdRefs(refs);
                            }
                            catch (Exception ex)
                            {
                                Debug.LogWarning(
                                    $"[Carrier] Failed to apply id refs to trait '{traitType.Name}' " +
                                    $"on {carrierId}: {ex.Message}");
                            }
                        }

                        if (!IsRestoreTarget(carrierId, restoredTraits)) return 0;
                        attached = AttachTrait(partition, carrierId, restoredTraits, traitType, trait);
                    }
                    finally
                    {
                        if (!attached) DestroyTrait(trait);
                    }
                }
                if (!IsRestoreTarget(carrierId, restoredTraits)) return 0;
            }

            // 锁外恢复 Tag。反序列化路径不广播 TagAdded。
            if (carrierData.tags is { Length: > 0 })
            {
                if (TagService is BaseTagService baseTags) baseTags.RestoreTagsInExecution(carrierId, carrierData.tags);
                else TagService?.RestoreTags(carrierId, carrierData.tags);
            }

            return carrierId;
        }

        private bool IsRestoreTarget(int carrierId, Dictionary<Type, IDataTrait> traits) =>
            TryGetCarrierTraitsUnsafe(carrierId, out var current) && ReferenceEquals(current, traits);

        private TraitSerializationData SerializeTrait(IDataTrait trait)
        {
            var data = new TraitSerializationData
            {
                typeName = trait.TraitTypeName,
                assemblyQualifiedName = trait.GetType().AssemblyQualifiedName
            };
            var fields = Layout(trait.GetType()).References;
            if (trait is not IIdRefTrait && fields.Length == 0)
            {
                data.data = trait.ToJson();
                return data;
            }

            var copy = CopyTrait(trait);
            try
            {
                if (copy is IIdRefTrait manual)
                {
                    var refs = new List<IdRef>();
                    manual.CaptureIdRefs(refs);
                    data.idRefs = BuildSerializedRefs(refs);
                }
                else
                {
                    data.idRefs = CaptureIdFields(copy, fields);
                }
                data.data = copy.ToJson();
                return data;
            }
            finally { DestroyTrait(copy); }
        }

        private IdRefSerializationData[] BuildSerializedRefs(List<IdRef> refs)
        {
            if (refs.Count == 0)
                return null;

            var result = new IdRefSerializationData[refs.Count];
            for (var i = 0; i < refs.Count; i++)
            {
                var reference = refs[i];
                ids.TryGetKey(reference.Domain, reference.Id, out var key);

                if (string.IsNullOrEmpty(key))
                {
                    Debug.LogWarning(
                        $"[Carrier] Cannot resolve id ref '{reference.Domain}' #{reference.Id}; " +
                        "it will not survive a save/load round trip.");
                }

                result[i] = new IdRefSerializationData { domain = reference.Domain, key = key };
            }

            return result;
        }

        private List<IdRef> ResolveSerializedRefs(IdRefSerializationData[] serialized)
        {
            var refs = new List<IdRef>(serialized.Length);
            foreach (var item in serialized)
            {
                var id = 0;
                var resolved = !string.IsNullOrEmpty(item.domain)
                               && !string.IsNullOrEmpty(item.key)
                               && ids.TryGetId(item.domain, item.key, out id);

                if (!resolved)
                {
                    Debug.LogWarning(
                        $"[Carrier] Cannot resolve id ref key '{item.domain}:{item.key}'; " +
                        "the reference will be restored as 0.");
                    id = 0;
                }

                refs.Add(new IdRef { Domain = item.domain, Id = id, Key = item.key });
            }

            return refs;
        }

        private static Type ResolveTraitType(TraitSerializationData traitData)
        {
            if (!string.IsNullOrEmpty(traitData.assemblyQualifiedName))
            {
                var qualified = Type.GetType(traitData.assemblyQualifiedName, false);
                if (qualified != null) return qualified;
            }

            return TraitTypeRegistry.Resolve(traitData.typeName);
        }

        private static IDataTrait CopyTrait(IDataTrait trait)
        {
            var copy = CreateTraitInstance(trait.GetType());
            if (copy == null) throw new InvalidOperationException("Cannot copy carrier trait.");
            try
            {
                copy.FromJson(trait.ToJson());
                return copy;
            }
            catch
            {
                DestroyTrait(copy);
                throw;
            }
        }

        private static void DestroyTrait(IDataTrait trait)
        {
            if (trait is not ScriptableObject asset) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
            else UnityEngine.Object.DestroyImmediate(asset);
        }

        private static IDataTrait CreateTraitInstance(Type traitType)
        {
            try
            {
                return typeof(ScriptableObject).IsAssignableFrom(traitType)
                    ? ScriptableObject.CreateInstance(traitType) as IDataTrait
                    : Activator.CreateInstance(traitType) as IDataTrait;
            }
            catch (MissingMethodException)
            {
#pragma warning disable 0618
                return System.Runtime.Serialization.FormatterServices.GetUninitializedObject(traitType) as IDataTrait;
#pragma warning restore 0618
            }
            catch (Exception ex)
            {
                Debug.LogWarning(
                    $"[Carrier] Failed to instantiate trait type '{traitType.FullName}': {ex.Message}");
                return null;
            }
        }

        public void SaveToFile(string filePath)
        {
            try
            {
                var allCarriers = GetAllCarriers().Select(SerializeCarrier).ToArray();
                var saveData = new CarrierManagerSaveData { carriers = allCarriers };
                var json = JsonUtility.ToJson(saveData, true);
                File.WriteAllText(filePath, json);
                Debug.Log($"Saved {allCarriers.Length} carriers to {filePath}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to save carriers to file: {ex.Message}");
            }
        }

        public void LoadFromFile(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    Debug.LogWarning($"Save file not found: {filePath}");
                    return;
                }

                var json = File.ReadAllText(filePath);
                var saveData = JsonUtility.FromJson<CarrierManagerSaveData>(json);

                foreach (var carrierJson in saveData.carriers) DeserializeCarrier(carrierJson);

                Debug.Log($"Loaded {saveData.carriers.Length} carriers from {filePath}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to load carriers from file: {ex.Message}");
            }
        }

        #endregion

        #region 统计信息

        public int TotalCarrierCount
        {
            get
            {
                lock (lockObject)
                {
                    return model == null ? 0 : routes.Count;
                }
            }
        }

        public int TotalTraitCount
        {
            get
            {
                lock (lockObject)
                {
                    return model == null ? 0 : partitions.Values.Sum(p => p.TraitsByCarrier.Values.Sum(traits => traits.Count));
                }
            }
        }

        #endregion
    }

    #region 共享批次执行

    /// <summary>只执行，不负责受理、快照发布或事件；后端负责自身的可见性和通知。</summary>
    public static class CarrierBatchExecutor
    {
        /// <summary>
        ///     依次执行创建、挂载 Trait、改值、加 Tag、销毁；同类型保持输入顺序。
        ///     快照调用方汇总同帧提交并启用合并，同一已解析数值目标只调用一次 MMC 写入。
        /// </summary>
        public static CarrierBatchResult Execute(IReadOnlyList<CarrierOperation> operations,
            Func<string, int> createCarrier, Func<int, Type, string, bool> addTrait,
            Func<int, Type, string, IReadOnlyList<CarrierModifier>, bool> modifyValue,
            Func<int, string, bool> addTag, Func<int, bool> destroyCarrier, bool combineValueWrites = false)
        {
            if (operations == null)
                return CarrierBatchResult.Rejected;

            var inputs = new CarrierOperation[operations.Count];
            var results = new CarrierOperationResult[inputs.Length];
            var references = new Dictionary<CarrierPendingReference, int>();
            var duplicateReferences = new HashSet<CarrierPendingReference>();
            for (var i = 0; i < inputs.Length; i++)
            {
                var operation = inputs[i] = operations[i];
                if (operation?.Kind == CarrierOperationKind.CreateCarrier &&
                    operation.Target.PendingReference is CarrierPendingReference reference)
                {
                    if (!references.TryAdd(reference, 0))
                        duplicateReferences.Add(reference);
                }
            }

            var writesByTarget = combineValueWrites
                ? new Dictionary<(int, Type, string), ValueWrite>()
                : null;
            var orderedWrites = combineValueWrites ? new List<ValueWrite>() : null;

            for (var phase = (int)CarrierOperationKind.CreateCarrier; phase <= (int)CarrierOperationKind.DestroyCarrier; phase++)
            {
                var kind = (CarrierOperationKind)phase;
                for (var i = 0; i < inputs.Length; i++)
                {
                    var operation = inputs[i];
                    if (operation == null || operation.Kind != kind)
                        continue;

                    var reference = operation.Target.PendingReference;
                    if (kind == CarrierOperationKind.CreateCarrier)
                    {
                        // 同一个引用多次创建存在歧义，不允许写入解析到其中任一实体。
                        if (string.IsNullOrWhiteSpace(operation.Key) ||
                            (reference != null && duplicateReferences.Contains(reference)))
                            continue;

                        var createdId = createCarrier?.Invoke(operation.Key) ?? 0;
                        if (createdId <= 0)
                            continue;

                        if (reference != null)
                            references[reference] = createdId;
                        results[i] = new CarrierOperationResult(createdId);
                        continue;
                    }

                    var carrierId = operation.Target.CarrierId;
                    if (reference != null)
                        references.TryGetValue(reference, out carrierId);
                    if (carrierId <= 0 ||
                        ((kind == CarrierOperationKind.AddTrait || kind == CarrierOperationKind.ModifyValue) && operation.TraitType == null) ||
                        ((kind == CarrierOperationKind.ModifyValue || kind == CarrierOperationKind.AddTag) && string.IsNullOrWhiteSpace(operation.Key)))
                        continue;

                    if (kind == CarrierOperationKind.ModifyValue && combineValueWrites)
                    {
                        var key = (carrierId, operation.TraitType, operation.Key);
                        if (!writesByTarget.TryGetValue(key, out var write))
                        {
                            write = new ValueWrite(carrierId, operation.TraitType, operation.Key);
                            writesByTarget.Add(key, write);
                            orderedWrites.Add(write);
                        }
                        write.Add(i, operation.Modifiers);
                        continue;
                    }

                    var success = kind switch
                    {
                        CarrierOperationKind.AddTrait => addTrait?.Invoke(carrierId, operation.TraitType, operation.Key),
                        CarrierOperationKind.ModifyValue => modifyValue?.Invoke(carrierId, operation.TraitType, operation.Key, operation.Modifiers),
                        CarrierOperationKind.AddTag => addTag?.Invoke(carrierId, operation.Key),
                        CarrierOperationKind.DestroyCarrier => destroyCarrier?.Invoke(carrierId),
                        _ => false
                    };
                    if (success == true)
                        results[i] = new CarrierOperationResult(carrierId);
                }

                if (kind == CarrierOperationKind.ModifyValue && combineValueWrites)
                    foreach (var write in orderedWrites)
                        write.Apply(modifyValue, results);
            }

            return CarrierBatchResult.Executed(results);
        }

        private sealed class ValueWrite
        {
            private readonly int mCarrierId;
            private readonly Type mTraitType;
            private readonly string mKey;
            private readonly List<int> mIndices = new();
            private readonly List<CarrierModifier> mModifiers = new();
            private bool mInvalid;

            public ValueWrite(int carrierId, Type traitType, string key)
            {
                mCarrierId = carrierId;
                mTraitType = traitType;
                mKey = key;
            }

            public void Add(int index, IReadOnlyList<CarrierModifier> modifiers)
            {
                mIndices.Add(index);
                if (modifiers == null)
                    mInvalid = true;
                else
                    mModifiers.AddRange(modifiers);
            }

            public void Apply(Func<int, Type, string, IReadOnlyList<CarrierModifier>, bool> modifyValue,
                CarrierOperationResult[] results)
            {
                if (mInvalid || modifyValue?.Invoke(mCarrierId, mTraitType, mKey, mModifiers.AsReadOnly()) != true)
                    return;

                foreach (var index in mIndices)
                    results[index] = new CarrierOperationResult(mCarrierId);
            }
        }
    }

    #endregion
}
