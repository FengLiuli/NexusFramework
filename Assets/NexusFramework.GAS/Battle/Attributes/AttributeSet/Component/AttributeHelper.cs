using Unity.Entities;
using Unity.Mathematics;

namespace NexusFramework.GAS.ECS
{
    public static class AttributeHelper
    {
        internal static bool TryRead(EntityManager manager, Entity asc, int set, int code, out CAttributeData data)
        {
            data = default;
            if (!manager.Exists(asc)) return false;
            if (BattleAttributes.UsesUnifiedSlots(manager, asc)) return BattleAttributes.TryRead(manager, asc, set, code, out data);
            if (!TryFindLegacy(manager, asc, set, code, out var sets, out var setIndex, out var index)) return false;
            data = sets[setIndex].Attributes[index];
            return true;
        }

        internal static bool MarkDirty(EntityManager manager, Entity asc, int set, int code)
        {
            if (!TryRead(manager, asc, set, code, out var data)) return false;
            if (data.Dirty) return true;
            data.Dirty = true;
            return TryWrite(manager, asc, set, data, writeCurrent: false);
        }

        internal static bool ApplyInstantModifier(EntityManager manager, Entity effect, Entity source, Entity target,
            EffectModifier modifier)
        {
            var set = modifier.AttrSetCode;
            if (!TryRead(manager, target, set, modifier.AttrCode, out var data)) return false;

            var oldValue = data.BaseValue;
            var newValue = Clamp(data, GasMmcHelper.Calculate(manager, effect, modifier, oldValue, source, target));
            if (newValue == oldValue || BattleAttributes.UsesUnifiedSlots(manager, target) && !BattleAttributes.IsFinite(newValue))
                return false;

            data.BaseValue = newValue;
            data.Dirty = true;
            if (!TryWrite(manager, target, set, data, writeCurrent: false)) return false;
            GASInternalBridge.GetFor(manager)?.Enqueue(new AttributeBaseChangedEvent
            {
                Target = target, AttrSetCode = set, AttrCode = modifier.AttrCode,
                OldValue = oldValue, NewValue = newValue
            });
            return true;
        }

        internal static void RecalculateDirty(EntityManager manager, Entity asc)
        {
            if (BattleAttributes.UsesUnifiedSlots(manager, asc))
            {
                BattleAttributes.RecalculateDirty(manager, asc);
                return;
            }
            if (!manager.HasBuffer<BEAttrSet>(asc)) return;
            foreach (var set in manager.GetBuffer<BEAttrSet>(asc, isReadOnly: true))
                foreach (var data in set.Attributes)
                    if (data.Dirty) RecalculateCurrentValue(manager, asc, set.Code, data.Code);
        }

        public static float RecalculateCurrentValue(EntityManager entityManager, Entity asc, int attrSetCode, int attrCode)
        {
            if (!TryRead(entityManager, asc, attrSetCode, attrCode, out var attr)) return 0;

            var oldValue = attr.CurrentValue;
            var current = CalculateCurrentValue(entityManager, asc, attrSetCode, attr);
            attr.CurrentValue = current;
            attr.Dirty = false;
            if (!TryWrite(entityManager, asc, attrSetCode, attr, writeCurrent: true)) return oldValue;

            if (math.abs(oldValue - current) > 0.0001f)
            {
                GASInternalBridge.GetFor(entityManager)?.Enqueue(new AttributeChangedEvent
                {
                    Target = asc, AttrSetCode = attrSetCode, AttrCode = attrCode,
                    OldValue = oldValue, NewValue = current
                });
            }

            return current;
        }

        internal static float CalculateCurrentValue(EntityManager entityManager, Entity asc, int attrSetCode, CAttributeData attr)
        {
            if (BattleAttributes.UsesUnifiedSlots(entityManager, asc))
                return BattleAttributes.Calculate(entityManager, asc, attrSetCode, attr);
            var current = attr.BaseValue;
            if (entityManager.HasBuffer<BGameplayEffect>(asc))
            {
                var gameplayEffects = entityManager.GetBuffer<BGameplayEffect>(asc);
                foreach (var buffer in gameplayEffects)
                {
                    var ge = buffer.GameplayEffect;
                    if (!entityManager.HasComponent<CDuration>(ge)) continue;
                    var cDuration = entityManager.GetComponentData<CDuration>(ge);
                    if (!cDuration.active) continue;

                    if (!entityManager.HasComponent<MCModifiers>(ge)) continue;
                    var inUsage = entityManager.GetComponentData<CEffectInUsage>(ge);
                    var mmcContext = new MmcContext
                    {
                        EntityManager = entityManager,
                        EffectEntity = ge,
                        Source = inUsage.Source,
                        Target = inUsage.Target
                    };
                    var mods = entityManager.GetComponentData<MCModifiers>(ge);
                    foreach (var mod in mods.Modifiers)
                    {
                        if (mod.AttrSetCode != attrSetCode || mod.AttrCode != attr.Code) continue;
                        current = Clamp(attr, mod.Apply(mmcContext, current));
                    }
                }
            }

            current = Clamp(attr, current);
            return current;
        }

        private static bool TryWrite(EntityManager manager, Entity asc, int set, CAttributeData data, bool writeCurrent)
        {
            if (!manager.Exists(asc)) return false;
            if (BattleAttributes.UsesUnifiedSlots(manager, asc)) return BattleAttributes.TryWrite(manager, asc, set, data, writeCurrent);
            if (!TryFindLegacy(manager, asc, set, data.Code, out var sets, out var setIndex, out var index)) return false;
            var entry = sets[setIndex];
            entry.Attributes[index] = data;
            sets[setIndex] = entry;
            return true;
        }

        private static bool TryFindLegacy(EntityManager manager, Entity asc, int set, int code,
            out DynamicBuffer<BEAttrSet> sets, out int setIndex, out int index)
        {
            sets = default;
            setIndex = index = -1;
            if (!manager.HasBuffer<BEAttrSet>(asc)) return false;
            sets = manager.GetBuffer<BEAttrSet>(asc);
            setIndex = sets.IndexOfAttrSetCode(set);
            if (setIndex < 0) return false;
            index = sets[setIndex].Attributes.IndexOfAttrCode(code);
            return index >= 0;
        }

        private static float Clamp(CAttributeData data, float value)
        {
            if (data.IsClampMin) value = math.max(value, data.MinValue);
            if (data.IsClampMax) value = math.min(value, data.MaxValue);
            return value;
        }
    }
}
