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
            var attachments = new (ECSCarrierService.AttributeSetDefinition, IReadOnlyDictionary<string, double>)[sets.Count];
            var inputs = new List<RuleInput>();
            for (var i = 0; i < sets.Count; i++)
            {
                var set = sets[i];
                if (!directory.TryGetValue(set.Set, out var definition)) return false;
                var values = new Dictionary<string, double>(set.Attributes.Count, System.StringComparer.Ordinal);
                foreach (var field in set.Attributes)
                {
                    var key = GetFieldKey(field.Code);
                    if (!definition.TryGetSlot(key, out var slot)) return false;
                    values.Add(key, field.Initial);
                    inputs.Add(new RuleInput
                    {
                        Set = set.Set,
                        Code = field.Code,
                        SetId = definition.Id,
                        SlotId = slot,
                        BaseValue = field.Initial,
                        HasMin = field.Min.HasValue,
                        HasMax = field.Max.HasValue,
                        Min = field.Min.GetValueOrDefault(),
                        Max = field.Max.GetValueOrDefault()
                    });
                }
                attachments[i] = (definition, values);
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

        internal static bool TryRead(EntityManager manager, Entity root, int set, int code, out CAttributeData data)
        {
            data = default;
            if (!manager.HasBuffer<RuleInput>(root)) return false;
            var inputs = manager.GetBuffer<RuleInput>(root, isReadOnly: true);
            var index = FindInput(inputs, set, code);
            if (index < 0) return false;
            var input = inputs[index];
            var carriers = GetCarriers(manager);
            if (carriers == null || !carriers.TryGetStoredValue(input.Bind(carriers, root), out var current)) return false;
            data = new CAttributeData
            {
                Code = input.Code,
                BaseValue = input.BaseValue,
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
            var changed = false;
            if (writeCurrent)
            {
                var carriers = GetCarriers(manager);
                if (carriers == null || !carriers.TrySetStoredValue(input.Bind(carriers, root), data.CurrentValue, out changed))
                    return false;
                input.Dirty = false;
            }
            else
            {
                input.BaseValue = data.BaseValue;
                input.Dirty = data.Dirty;
            }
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
            public float BaseValue;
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
