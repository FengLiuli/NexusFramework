using System;
using System.Collections.Generic;
using System.Reflection;
using NexusFramework.Identity;
using UnityEngine;

namespace NexusFramework.DataCarrier
{
    public sealed partial class BaseCarrierService
    {
        #region 数值字段

        private sealed class NumericSlot
        {
            private readonly FieldInfo field;
            private readonly double min;
            private readonly double max;

            internal NumericSlot(FieldInfo field)
            {
                this.field = field;
                var range = field.GetCustomAttribute<NumericRangeAttribute>();
                min = range?.Minimum ?? double.MinValue;
                max = range?.Maximum ?? double.MaxValue;
            }

            internal NumericData Read(IDataTrait trait) => (NumericData)field.GetValue(trait);
            internal void Write(IDataTrait trait, NumericData value) => field.SetValue(trait, value);
            internal double Clamp(double value) => Math.Min(max, Math.Max(min, value));

            internal bool Initialize(IDataTrait trait)
            {
                var basis = Read(trait).BaseValue;
                if (!double.IsFinite(basis) || !double.IsFinite(min) || !double.IsFinite(max) || min > max) return false;
                Write(trait, new NumericData(Clamp(basis)));
                return true;
            }
        }

        private bool InitializeNumbers(IDataTrait trait)
        {
            // 读副本可携带当前值，但不能借挂载或恢复把它写回为权威值。
            foreach (var slot in Layout(trait.GetType()).Numbers.Values)
                if (!slot.Initialize(trait)) return false;
            return true;
        }

        private bool Resolve(CarrierField field, out IDataTrait trait, out NumericSlot slot)
        {
            trait = null;
            slot = null;
            return field.TraitType != null && !string.IsNullOrEmpty(field.Key) &&
                   TryGetCarrierTraitsUnsafe(field.Target.CarrierId, out var traits) &&
                   traits.TryGetValue(field.TraitType, out trait) && Layout(field.TraitType).Numbers.TryGetValue(field.Key, out slot);
        }

        public bool TryGetNumeric(CarrierField field, out NumericData value)
        {
            lock (lockObject)
            {
                value = default;
                if (!Resolve(field, out var trait, out var slot)) return false;
                value = slot.Read(trait);
                return true;
            }
        }

        #endregion

        #region 来源生命周期

        private struct Contribution
        {
            internal string Source;
            internal CarrierModifier Modifier;
            internal NumericInput? Input;
            internal double Captured;
            internal bool Active;
        }

        private Dictionary<CarrierField, List<Contribution>> contributions = new();
        private enum Change { Add, Enable, Disable, Remove, Refresh }

        public bool AddContribution(CarrierField field, string source, CarrierModifier modifier, NumericInput? input = null) =>
            ChangeContribution(field, source, Change.Add, modifier, input);

        public bool SetContributionActive(CarrierField field, string source, bool active) =>
            ChangeContribution(field, source, active ? Change.Enable : Change.Disable);

        public bool RemoveContribution(CarrierField field, string source) => ChangeContribution(field, source, Change.Remove);
        public bool Recalculate(CarrierField field) => ChangeContribution(field, null, Change.Refresh);

        private bool ChangeContribution(CarrierField field, string source, Change change,
            CarrierModifier modifier = default, NumericInput? input = null)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return false;
            using var execution = scope;
            lock (lockObject)
            {
                if (!Resolve(field, out _, out _)) return false;
                var dirty = new HashSet<CarrierField> { field };
                if (change == Change.Refresh) return Settle(contributions, dirty);
                if (!IdKey.TryParse(source, true, out var key) || key.Value != source) return false;
                contributions.TryGetValue(field, out var previous);
                int index = previous?.FindIndex(item => item.Source == source) ?? -1;
                List<Contribution> list;
                if (change == Change.Add)
                {
                    if (index >= 0) return false;
                    var item = new Contribution { Source = source, Modifier = modifier, Input = input, Active = true };
                    if (input is NumericInput read)
                    {
                        if ((uint)read.Refresh > (uint)NumericRefresh.Automatic || (uint)read.Kind > (uint)NumericValueKind.Current ||
                            !TryGetNumeric(read.Field, out var value)) return false;
                        item.Captured = read.Read(value);
                    }
                    list = previous == null ? new List<Contribution>() : new List<Contribution>(previous);
                    list.Add(item);
                }
                else
                {
                    if (index < 0) return false;
                    var item = previous[index];
                    if (change != Change.Remove && item.Active == (change == Change.Enable)) return true;
                    list = new List<Contribution>(previous);
                    if (change == Change.Remove) list.RemoveAt(index);
                    else
                    {
                        item.Active = change == Change.Enable;
                        list[index] = item;
                    }
                }
                var next = new Dictionary<CarrierField, List<Contribution>>(contributions);
                if (list.Count == 0) next.Remove(field);
                else next[field] = list;
                return Settle(next, dirty);
            }
        }

        private bool DetachNumbers(int carrierId, Type type = null)
        {
            if (contributions.Count == 0) return true;
            bool Removed(CarrierField field) => field.Target.CarrierId == carrierId && (type == null || field.TraitType == type);
            var next = new Dictionary<CarrierField, List<Contribution>>(contributions);
            var dirty = new HashSet<CarrierField>();
            foreach (var pair in contributions)
            {
                if (Removed(pair.Key)) { next.Remove(pair.Key); continue; }
                var kept = pair.Value.FindAll(c => !(c.Input is NumericInput input && Removed(input.Field)));
                if (kept.Count == pair.Value.Count) continue;
                dirty.Add(pair.Key);
                if (kept.Count == 0) next.Remove(pair.Key);
                else next[pair.Key] = kept;
            }
            return Settle(next, dirty);
        }

        #endregion

        #region 串行结算

        private Dictionary<CarrierField, List<(CarrierField Target, NumericValueKind? Trigger)>> dependents = new();

        private static Dictionary<CarrierField, List<(CarrierField Target, NumericValueKind? Trigger)>> BuildDependents(
            Dictionary<CarrierField, List<Contribution>> next, Dictionary<CarrierField, int> degrees)
        {
            var edges = new Dictionary<CarrierField, List<(CarrierField Target, NumericValueKind? Trigger)>>();
            foreach (var pair in next)
            {
                degrees.TryAdd(pair.Key, 0);
                foreach (var item in pair.Value)
                {
                    if (!(item.Input is NumericInput input)) continue;
                    degrees.TryAdd(input.Field, 0);
                    degrees[pair.Key]++;
                    if (!edges.TryGetValue(input.Field, out var outgoing)) edges.Add(input.Field, outgoing = new());
                    // 非主动边仍参与查环和排序，动态读取可能与主动路径在同一目标汇合。
                    NumericValueKind? trigger = item.Active && input.Refresh == NumericRefresh.Automatic ? input.Kind : null;
                    outgoing.Add((pair.Key, trigger));
                }
            }
            return edges;
        }

        private void CountReachable(HashSet<CarrierField> roots, Dictionary<CarrierField, int> degrees)
        {
            // 只统计子图内部的入边；外部输入读已提交值，不等待其参与本轮结算。
            var queue = new Queue<CarrierField>(roots);
            while (queue.Count > 0)
            {
                if (!dependents.TryGetValue(queue.Dequeue(), out var outgoing)) continue;
                foreach (var edge in outgoing)
                {
                    if (degrees.TryAdd(edge.Target, 0)) queue.Enqueue(edge.Target);
                    degrees[edge.Target]++;
                }
            }
        }

        private bool Settle(Dictionary<CarrierField, List<Contribution>> next, HashSet<CarrierField> dirty,
            CarrierField modified = default, double? basis = null)
        {
            var degrees = new Dictionary<CarrierField, int>();
            foreach (var field in dirty) degrees[field] = 0;
            // 结构修改始终复制贡献表；候选索引和贡献表必须在结算成功后一起替换。
            var edges = dependents;
            if (ReferenceEquals(next, contributions)) CountReachable(dirty, degrees);
            else edges = BuildDependents(next, degrees);

            var ready = new Queue<CarrierField>();
            foreach (var pair in degrees) if (pair.Value == 0) ready.Enqueue(pair.Key);
            var pending = new Dictionary<CarrierField, NumericData>();
            var modifiers = new List<CarrierModifier>();
            int visited = 0;
            while (ready.Count > 0)
            {
                var field = ready.Dequeue();
                visited++;
                NumericData before = default, after = default;
                if (dirty.Contains(field))
                {
                    if (!Resolve(field, out var trait, out var slot)) return false;
                    before = slot.Read(trait);
                    var start = basis.HasValue && field.Equals(modified) ? basis.Value : before.BaseValue;
                    modifiers.Clear();
                    if (next.TryGetValue(field, out var items))
                    {
                        foreach (var item in items)
                        {
                            if (!item.Active) continue;
                            var amount = item.Modifier.Value;
                            if (item.Input is NumericInput input)
                            {
                                if (input.Refresh == NumericRefresh.Capture) amount *= item.Captured;
                                else
                                {
                                    if (!pending.TryGetValue(input.Field, out var value) && !TryGetNumeric(input.Field, out value)) return false;
                                    amount *= input.Read(value);
                                }
                            }
                            modifiers.Add(new CarrierModifier(item.Modifier.Operation, amount));
                        }
                    }
                    if (!mmc.TryEvaluate(start, modifiers, out var result)) return false;
                    after = new NumericData(start, slot.Clamp(result));
                    pending.Add(field, after);
                }
                if (!edges.TryGetValue(field, out var outgoing)) continue;
                foreach (var (target, trigger) in outgoing)
                {
                    if ((trigger == NumericValueKind.Base && before.BaseValue != after.BaseValue) ||
                        (trigger == NumericValueKind.Current && before.CurrentValue != after.CurrentValue))
                        dirty.Add(target);
                    if (--degrees[target] == 0) ready.Enqueue(target);
                }
            }
            if (visited != degrees.Count) return false;
            foreach (var pair in pending)
            {
                Resolve(pair.Key, out var trait, out var slot);
                slot.Write(trait, pair.Value);
            }
            dependents = edges;
            contributions = next;
            return true;
        }

        #endregion
    }
}
