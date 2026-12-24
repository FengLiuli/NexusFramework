using System;
using System.Collections.Generic;
using System.Threading;

namespace NexusFramework.AI
{
    /// <summary>一次阶段回调的有效工作。开始才扣点，回传必须在本次回调返回前完成。</summary>
    public sealed class ThoughtBatch
    {
        private sealed class ThoughtRefComparer : IEqualityComparer<ThoughtRef>
        {
            internal static readonly ThoughtRefComparer Instance = new();

            public bool Equals(ThoughtRef x, ThoughtRef y) => x.SameAs(y);

            public int GetHashCode(ThoughtRef key)
            {
                // 同一批既有同一挂载的连续槽位，也有多个挂载的同号槽。按字段依次混合，避免装箱。
                unchecked
                {
                    const uint prime = 16777619;
                    uint hash = (uint)key.Owner.World.GetHashCode();
                    hash = (hash ^ (uint)key.Owner.CarrierId) * prime;
                    hash = (hash ^ (uint)key.Owner.Lifetime.GetHashCode()) * prime;
                    hash = (hash ^ (uint)key.Slot) * prime;
                    hash = (hash ^ (uint)key.Generation.GetHashCode()) * prime;
                    return (int)(hash ^ (hash >> 16));
                }
            }
        }

        private readonly int mThread = Thread.CurrentThread.ManagedThreadId;
        private readonly object mOrigin = new();
        private readonly Dictionary<ThoughtRef, int> mIndices;
        private AIService mService;
        private List<Thought> mItems;
        public ThoughtStage Stage { get; }
        public long Batch { get; }
        public IReadOnlyList<ThoughtRef> Offers { get; }
        private bool Open => mThread == Thread.CurrentThread.ManagedThreadId && mService != null && mService.Active;

        internal ThoughtBatch(AIService service, ThoughtStage stage, long batch, List<Thought> items)
        {
            mService = service;
            Stage = stage;
            Batch = batch;
            mItems = items;
            if (items.Count > 1)
                mIndices = new Dictionary<ThoughtRef, int>(items.Count, ThoughtRefComparer.Instance);
            var offers = new ThoughtRef[items.Count];
            for (int i = 0; i < offers.Length; i++)
            {
                offers[i] = items[i].Ref;
                if (mIndices != null)
                    mIndices.Add(offers[i], i);
            }
            Offers = Array.AsReadOnly(offers);
        }

        private bool TryGetIndex(ThoughtRef thought, out int index)
        {
            if (mIndices != null) return mIndices.TryGetValue(thought, out index);
            // 单项直接核对内部工作项。Offers 只供外部读取，不能作为授权依据。
            index = 0;
            return mItems.Count == 1 && mItems[0].Ref.SameAs(thought);
        }

        public bool TryCancel(ThoughtRef thought)
        {
            if (!Open || !TryGetIndex(thought, out var index) || mItems[index].Started ||
                mItems[index].Finished) return false;
            mItems[index].Cancel();
            return true;
        }

        public bool TryStart(ThoughtRef thought, out ThoughtWork work)
        {
            work = null;
            if (!Open || !TryGetIndex(thought, out var index)) return false;
            var item = mItems[index];
            if (item.Started || item.Finished || !item.HasInputs || !item.Pending) return false;
            work = item.Start(Batch, index, mOrigin);
            return true;
        }

        public ThoughtReceipt Complete(ThoughtTicket ticket, double result) => Receive(ticket, result, null);

        public ThoughtReceipt Fail(ThoughtTicket ticket, int reason) => Receive(ticket, 0, reason);

        private ThoughtReceipt Receive(ThoughtTicket ticket, double result, int? failure)
        {
            if (!Open) return ThoughtReceipt.Closed;
            if (ticket.Batch != Batch) return ThoughtReceipt.WrongBatch;
            if ((uint)ticket.Index >= (uint)mItems.Count) return ThoughtReceipt.NotGranted;
            var item = mItems[ticket.Index];
            var current = item.Ref;
            if (!current.Owner.SameAs(ticket.Thought.Owner)) return ThoughtReceipt.WrongOwner;
            if (current.Slot != ticket.Thought.Slot) return ThoughtReceipt.WrongSlot;
            if (current.Generation != ticket.Thought.Generation) return ThoughtReceipt.WrongGeneration;
            if (item.Finished) return ThoughtReceipt.Finished;
            if (!item.Started) return ThoughtReceipt.NotStarted;
            if (!ReferenceEquals(ticket.Origin, mOrigin)) return ThoughtReceipt.NotGranted;
            if (!item.MatchesInputs(ticket.Basis)) return ThoughtReceipt.WrongBasis;
            if (!AIService.Finite(result)) return ThoughtReceipt.InvalidResult;
            if (failure.HasValue) item.Fail(failure.Value);
            else item.Complete(result);
            return ThoughtReceipt.Accepted;
        }

        internal void Close()
        {
            foreach (var item in mItems)
            {
                if (item.Finished) continue;
                if (item.Started) item.Fail(-1);
                else item.Cancel();
            }
            mService = null;
            mItems = null;
            mIndices?.Clear();
        }
    }
}
