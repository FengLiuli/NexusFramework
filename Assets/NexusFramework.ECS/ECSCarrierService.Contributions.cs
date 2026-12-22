using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using Unity.Entities;

namespace NexusFramework.ECS
{
    public sealed partial class ECSCarrierService
    {
        // 只有带来源的字段才持有托管列表。Entity 含版本，删除 Trait 与销毁实体时立即移除。
        private readonly Dictionary<(Entity, int, int), List<(string Source, CarrierModifier Modifier)>>
            mContributions = new();

        private bool EvaluateCurrent(BoundAttribute target, double basis, out double current)
        {
            mContributions.TryGetValue((target.Entity, target.SetId, target.SlotId), out var sources);
            return EvaluateSources(target, basis, sources, out current);
        }

        internal bool TryEvaluateStoredCurrent(BoundAttribute target, double basis, out double value)
        {
            value = default;
            if (target.Owner != this || !Runtime.CanMutate) return false;
            double result = default;
            if (!Runtime.RunAttributePhase(() => EvaluateCurrent(target, basis, out result))) return false;
            value = result;
            return true;
        }

        private bool EvaluateSources(BoundAttribute target, double basis, List<(string Source, CarrierModifier Modifier)> sources,
            out double current)
        {
            current = basis;
            if (!IsFinite(basis)) return false;
            var extension = Runtime.ModifierSource;
            if (extension == null && (sources == null || sources.Count == 0)) return true;
            var modifiers = new List<CarrierModifier>(sources?.Count ?? 0);
            if (sources != null)
                foreach (var item in sources) modifiers.Add(item.Modifier);
            double? min = null, max = null;
            extension?.Collect(target, modifiers, out min, out max);
            if (modifiers.Count != 0 && !Architecture.GetUtility<IMMCUtility>().TryEvaluate(basis, modifiers, out current))
                return false;
            if (!IsFinite(current)) return false;
            if (min.HasValue) current = Math.Max(min.Value, current);
            if (max.HasValue) current = Math.Min(max.Value, current);
            return IsFinite(current);
        }

        internal bool SetStoredContribution(BoundAttribute target, string source, CarrierModifier? modifier,
            out bool changed)
        {
            changed = false;
            if (target.Owner != this || !Runtime.CanMutate ||
                !TryReadAttributeSlot(Runtime.Entities, target.Entity, target.SetId, target.SlotId, out var basis, true))
                return false;
            var key = (target.Entity, target.SetId, target.SlotId);
            mContributions.TryGetValue(key, out var prior);
            var next = prior == null
                ? new List<(string Source, CarrierModifier Modifier)>()
                : new List<(string Source, CarrierModifier Modifier)>(prior);
            int index = next.FindIndex(x => string.Equals(x.Source, source, StringComparison.Ordinal));
            if (modifier.HasValue)
            {
                if (index < 0) next.Add((source, modifier.Value));
                else next[index] = (source, modifier.Value);
            }
            else
            {
                if (index < 0) return false;
                next.RemoveAt(index);
            }

            double current = default;
            if (!Runtime.RunAttributePhase(() => EvaluateSources(target, basis, next, out current)) ||
                !Runtime.CanMutate || !TryWriteAttributeSlot(Runtime.Entities, target.Entity, target.SetId,
                    target.SlotId, basis, current, out changed)) return false;
            if (next.Count == 0) mContributions.Remove(key);
            else mContributions[key] = next;
            return true;
        }
    }
}
