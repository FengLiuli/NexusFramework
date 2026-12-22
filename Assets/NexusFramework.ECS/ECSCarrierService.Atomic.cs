using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using Unity.Entities;

namespace NexusFramework.ECS
{
    public sealed partial class ECSCarrierService
    {
        internal Action<int, bool> AtomicFaultProbe { get; set; }

        internal bool ApplyAtomicStoredValues(IReadOnlyList<NumericOperation> operations) =>
            Runtime.RunAttributePhase(() => PrepareAndApplyAtomicValues(operations));

        private bool PrepareAndApplyAtomicValues(IReadOnlyList<NumericOperation> operations)
        {
            if (operations == null || operations.Count == 0) return false;

            var entities = Runtime.Entities;
            var groups = new Dictionary<(Entity, int, int), AtomicSlot>();
            var writes = new List<AtomicSlot>();
            for (var i = 0; i < operations.Count; i++)
            {
                var operation = operations[i];
                var target = operation.Target;
                if (operation.IsRule || operation.Modifiers == null || target.Owner != this) return false;

                var key = (target.Entity, target.SetId, target.SlotId);
                if (!groups.TryGetValue(key, out var slot))
                {
                    if (!entities.Exists(target.Entity) || !entities.HasBuffer<AttributeSlot>(target.Entity)) return false;
                    var buffer = entities.GetBuffer<AttributeSlot>(target.Entity);
                    var index = FindSlot(buffer, target.SetId, target.SlotId);
                    if (index < 0) return false;
                    slot = new AtomicSlot(target, buffer, index);
                    groups.Add(key, slot);
                    writes.Add(slot);
                }

                for (var j = 0; j < operation.Modifiers.Count; j++) slot.Modifiers.Add(operation.Modifiers[j]);
            }

            var mmc = Architecture.GetUtility<IMMCUtility>();
            foreach (var slot in writes)
            {
                if (Runtime.ClosingRequested ||
                    !mmc.TryEvaluate(slot.OldValue.Basis, slot.Modifiers, out var basis) ||
                    !EvaluateCurrent(slot.Target, basis, out var value)) return false;
                slot.NewValue = slot.OldValue;
                slot.NewValue.Basis = basis;
                slot.NewValue.Value = value;
            }

            if (Runtime.ClosingRequested) return false;
            CommitAtomicValues(writes);
            return true;
        }

        private void CommitAtomicValues(List<AtomicSlot> writes)
        {
            var errors = new Exception[writes.Count + 1];
            var probe = AtomicFaultProbe;
            var attempted = 0;
            try
            {
                while (attempted < writes.Count)
                {
                    var index = attempted++;
                    var slot = writes[index];
                    slot.Write(slot.NewValue);
                    probe?.Invoke(index, false);
                }
            }
            catch (Exception error)
            {
                errors[0] = error;
                var errorCount = 1;
                for (var i = attempted - 1; i >= 0; i--)
                {
                    try
                    {
                        probe?.Invoke(i, true);
                        var slot = writes[i];
                        slot.Write(slot.OldValue);
                    }
                    catch (Exception restoreError) { errors[errorCount++] = restoreError; }
                }

                if (errorCount == 1) throw;
                throw new AggregateException("An atomic attribute write and its restoration failed.",
                    new ArraySegment<Exception>(errors, 0, errorCount));
            }
        }

        private sealed class AtomicSlot
        {
            private readonly DynamicBuffer<AttributeSlot> mBuffer;
            private readonly int mIndex;
            internal readonly BoundAttribute Target;
            internal readonly AttributeSlot OldValue;
            internal readonly List<CarrierModifier> Modifiers = new();
            internal AttributeSlot NewValue;

            internal AtomicSlot(BoundAttribute target, DynamicBuffer<AttributeSlot> buffer, int index)
            {
                Target = target;
                mBuffer = buffer;
                mIndex = index;
                OldValue = buffer[index];
            }

            internal void Write(AttributeSlot value)
            {
                var buffer = mBuffer;
                buffer[mIndex] = value;
            }
        }
    }
}
