using System.Collections.Generic;
using System.Globalization;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    internal static class BattleAttributes
    {
        internal static string GetSetKey(int set) => "gas:attribute-set/" + set.ToString(CultureInfo.InvariantCulture);
        internal static string GetFieldKey(int code) => code.ToString(CultureInfo.InvariantCulture);

        internal static bool Validate(IReadOnlyList<BattleAttributeDefinition> definitions)
        {
            if (definitions == null || definitions.Count == 0) return false;
            var codes = new HashSet<int>();
            foreach (var definition in definitions)
            {
                var min = definition.Min;
                var max = definition.Max;
                if (!IsFinite(definition.Initial) || min.HasValue && !IsFinite(min.Value) ||
                    max.HasValue && !IsFinite(max.Value) || min > max || !codes.Add(definition.Code)) return false;
            }
            return true;
        }

        internal static bool Attach(EntityManager manager, Entity root, ECSCarrierService carriers,
            IReadOnlyDictionary<int, ECSCarrierService.AttributeSetDefinition> directory, IReadOnlyList<BattleAttributeSet> sets)
        {
            if (sets.Count == 0) return true;
            var attachments = new List<(ECSCarrierService.AttributeSetDefinition, IReadOnlyDictionary<string, double>)>(sets.Count);
            var inputs = new List<RuleInput>();
            for (var i = 0; i < sets.Count; i++)
            {
                var set = sets[i];
                if (!directory.TryGetValue(set.Set, out var definition)) return false;
                if (manager.HasBuffer<RuleInput>(root))
                    foreach (var registered in manager.GetBuffer<RuleInput>(root, isReadOnly: true))
                        if (registered.Set == set.Set) return false;
                int present = 0;
                var values = new Dictionary<string, double>(set.Attributes.Count, System.StringComparer.Ordinal);
                foreach (var field in set.Attributes)
                {
                    var key = field.Field;
                    if (!definition.TryGetSlot(key, out var slot)) return false;
                    if (definition.TraitType != null && carriers.TryGetStoredBasis(
                            new ECSCarrierService.BoundAttribute(carriers, root, definition.Id, slot), out _))
                        present++;
                    values.Add(key, field.Initial);
                    inputs.Add(new RuleInput
                    {
                        Set = set.Set,
                        Code = field.Code,
                        SetId = definition.Id,
                        SlotId = slot,
                        HasMin = field.Min.HasValue,
                        HasMax = field.Max.HasValue,
                        Min = field.Min.GetValueOrDefault(),
                        Max = field.Max.GetValueOrDefault()
                    });
                }
                // 已有同类型 Trait 时保留实例自身的基础值，部分挂载不允许静默覆盖。
                if (present == 0) attachments.Add((definition, values));
                else if (present != set.Attributes.Count) return false;
            }

            var carrierId = manager.GetComponentData<ECSCarrierService.CarrierRoot>(root).Id;
            if (!carriers.AttachStoredAttributeSets(carrierId, attachments)) return false;
            if (!manager.HasBuffer<RuleInput>(root))
            {
                manager.AddBuffer<RuleInput>(root);
                manager.AddComponent<SnapshotChanged>(root);
                manager.SetComponentEnabled<SnapshotChanged>(root, false);
            }
            var buffer = manager.GetBuffer<RuleInput>(root);
            buffer.EnsureCapacity(buffer.Length + inputs.Count);
            foreach (var input in inputs) buffer.Add(input);
            // 挂载前已生效的持续效果当时无法给缺失字段标脏。
            if (manager.HasBuffer<BGameplayEffect>(root) && manager.GetBuffer<BGameplayEffect>(root, isReadOnly: true).Length != 0)
                foreach (var input in inputs) AttributeHelper.RecalculateCurrentValue(manager, root, input.Set, input.Code);
            return true;
        }

        // 生产根即使未注册战斗属性，也不读取 legacy 数据。
        internal static bool UsesUnifiedSlots(EntityManager manager, Entity root) =>
            manager.HasComponent<ECSCarrierService.CarrierRoot>(root);

        internal static float Calculate(EntityManager manager, Entity root, int set, CAttributeData field)
        {
            if (!manager.HasBuffer<RuleInput>(root)) return field.CurrentValue;
            var inputs = manager.GetBuffer<RuleInput>(root, isReadOnly: true);
            int index = FindInput(inputs, set, field.Code);
            var carriers = GetCarriers(manager);
            if (index < 0 || carriers == null) return field.CurrentValue;
            var bound = inputs[index].Bind(carriers, root);
            return carriers.TryGetStoredBasis(bound, out var basis)
                && carriers.TryEvaluateStoredCurrent(bound, basis, out var value) && IsFinite((float)value)
                ? (float)value : field.CurrentValue;
        }

        internal static void CollectModifiers(EntityManager manager, ECSCarrierService.BoundAttribute field,
            List<CarrierModifier> result, out double? min, out double? max)
        {
            min = max = null;
            if (!manager.HasBuffer<RuleInput>(field.Entity)) return;
            foreach (var input in manager.GetBuffer<RuleInput>(field.Entity, isReadOnly: true))
            {
                if (input.SetId != field.SetId || input.SlotId != field.SlotId) continue;
                if (input.HasMin) min = input.Min;
                if (input.HasMax) max = input.Max;
                if (!manager.HasBuffer<BGameplayEffect>(field.Entity)) return;
                foreach (var link in manager.GetBuffer<BGameplayEffect>(field.Entity, isReadOnly: true))
                {
                    var effect = link.GameplayEffect;
                    if (!manager.HasComponent<CDuration>(effect) ||
                        !manager.GetComponentData<CDuration>(effect).active || !manager.HasComponent<MCModifiers>(effect))
                        continue;
                    var usage = manager.GetComponentData<CEffectInUsage>(effect);
                    var context = new MmcContext { EntityManager = manager, EffectEntity = effect,
                        Source = usage.Source, Target = usage.Target };
                    foreach (var modifier in manager.GetComponentData<MCModifiers>(effect).Modifiers)
                    {
                        if (modifier.AttrSetCode != input.Set || modifier.AttrCode != input.Code) continue;
                        var value = modifier.MMC == null ? modifier.Magnitude
                            : modifier.MMC.CalculateMagnitude(context, modifier.Magnitude);
                        var operation = modifier.Operation switch
                        {
                            GEOperation.Add => CarrierModifierOperation.BaseAdd,
                            GEOperation.Minus => CarrierModifierOperation.BaseSubtract,
                            GEOperation.Multiply => CarrierModifierOperation.Multiply,
                            GEOperation.Divide => CarrierModifierOperation.Divide,
                            GEOperation.Override => CarrierModifierOperation.FinalOverride,
                            _ => throw new System.InvalidOperationException("Unsupported sustained modifier.")
                        };
                        result.Add(new CarrierModifier(operation, value));
                    }
                }
                return;
            }
        }

        internal static bool TryRead(EntityManager manager, Entity root, int set, int code, out CAttributeData data)
        {
            data = default;
            if (!manager.HasBuffer<RuleInput>(root)) return false;
            var inputs = manager.GetBuffer<RuleInput>(root, isReadOnly: true);
            var index = FindInput(inputs, set, code);
            if (index < 0) return false;
            var input = inputs[index];
            var carriers = GetCarriers(manager);
            if (carriers == null) return false;
            var field = input.Bind(carriers, root);
            if (!carriers.TryGetStoredValue(field, out var current) || !carriers.TryGetStoredBasis(field, out var basis))
                return false;
            data = new CAttributeData
            {
                Code = input.Code,
                BaseValue = (float)basis,
                CurrentValue = (float)current,
                IsClampMin = input.HasMin,
                IsClampMax = input.HasMax,
                MinValue = input.Min,
                MaxValue = input.Max,
                Dirty = input.Dirty
            };
            return true;
        }

        internal static bool TryWrite(EntityManager manager, Entity root, int set, CAttributeData data, bool writeCurrent)
        {
            if (!manager.HasBuffer<RuleInput>(root)) return false;
            var inputs = manager.GetBuffer<RuleInput>(root);
            var index = FindInput(inputs, set, data.Code);
            if (index < 0) return false;
            var input = inputs[index];
            var carriers = GetCarriers(manager);
            if (carriers == null || !carriers.TryWriteStoredPart(input.Bind(carriers, root),
                    writeCurrent ? data.CurrentValue : data.BaseValue, writeCurrent, out var changed))
                return false;
            input.Dirty = !writeCurrent && data.Dirty;
            inputs[index] = input;
            if (changed) manager.SetComponentEnabled<SnapshotChanged>(root, true);
            return true;
        }

        internal static void RecalculateDirty(EntityManager manager, Entity root)
        {
            if (!manager.HasBuffer<RuleInput>(root)) return;
            var inputs = manager.GetBuffer<RuleInput>(root, isReadOnly: true);
            for (var i = 0; i < inputs.Length; i++)
            {
                var input = inputs[i];
                if (input.Dirty) AttributeHelper.RecalculateCurrentValue(manager, root, input.Set, input.Code);
            }
        }

        internal static void CollectChanged(EntityManager manager, HashSet<int> changed)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<ECSCarrierService.CarrierRoot>(),
                ComponentType.ReadOnly<SnapshotChanged>());
            using var roots = query.ToEntityArray(Allocator.Temp);
            foreach (var root in roots)
            {
                changed.Add(manager.GetComponentData<ECSCarrierService.CarrierRoot>(root).Id);
                manager.SetComponentEnabled<SnapshotChanged>(root, false);
            }
        }

        internal static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static int FindInput(DynamicBuffer<RuleInput> inputs, int set, int code)
        {
            for (var i = 0; i < inputs.Length; i++)
                if (inputs[i].Set == set && inputs[i].Code == code) return i;
            return -1;
        }

        private static ECSCarrierService GetCarriers(EntityManager manager) =>
            AbilityLogicFactory.GetWorldContext(manager)?.Architecture.GetService<ICarrierService>() as ECSCarrierService;

        private struct RuleInput : IBufferElementData
        {
            public int Set;
            public int Code;
            public int SetId;
            public int SlotId;
            public float Min;
            public float Max;
            public bool HasMin;
            public bool HasMax;
            public bool Dirty;

            internal ECSCarrierService.BoundAttribute Bind(ECSCarrierService carriers, Entity root) =>
                new(carriers, root, SetId, SlotId);
        }

        private struct SnapshotChanged : IComponentData, IEnableableComponent { }
    }
}
