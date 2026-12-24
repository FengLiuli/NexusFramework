using System;
using System.Collections.Generic;
using System.Threading;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;

namespace NexusFramework.AI
{
    /// <summary>每个已初始化的 ECS 宿主构造一次，在首次开帧前装配。</summary>
    public sealed partial class AIService
    {
        private readonly ECSCarrierService mStore;
        private readonly Action<ThoughtBatch> mCompute;
        private readonly double mCapacity, mRefill;
        private readonly int mThread = Thread.CurrentThread.ManagedThreadId;
        private readonly long mWorld = BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0);
        private long mBatch;
        private Dictionary<AgentRef, PendingInputs> mInbox = new();

        // 同一接纳批内也要拒绝重复结束和反馈。这里只保留待执行的命令及其身份。
        private sealed class PendingInputs
        {
            internal readonly List<Action<AgentState>> Commands = new();
            internal bool RequiresRebind;
            internal readonly Dictionary<int, (long Instance, bool Interruptible)> Starts = new();
            internal readonly HashSet<ActivityRef> Ends = new();
            internal readonly HashSet<long> Reports = new();

            internal bool IsCurrent(AgentTrait data, ActivityRef activity) =>
                !Ends.Contains(activity) && Array.Exists(data.Activities, item => item.Ref.Equals(activity));
        }

        public static Type SystemType => typeof(AIBatchSystem);
        public static CarrierOperation Attach(CarrierTarget target) => CarrierOperation.AddTrait(target, typeof(AgentTrait));
        public static CarrierOperation Detach(CarrierTarget target) => CarrierOperation.RemoveTrait(target, typeof(AgentTrait));

        public AIService(ECSCarrierService carriers, Action<ThoughtBatch> compute, double capacity = 100,
            double refillPerSecond = 0, params Type[] after)
        {
            mStore = carriers ?? throw new ArgumentNullException(nameof(carriers));
            mCompute = compute ?? throw new ArgumentNullException(nameof(compute));
            if (!Finite(capacity) || capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (!Finite(refillPerSecond) || refillPerSecond < 0) throw new ArgumentOutOfRangeException(nameof(refillPerSecond));
            if (after == null || Array.IndexOf(after, null) >= 0) throw new ArgumentException(nameof(after));
            mCapacity = capacity;
            mRefill = refillPerSecond;
            Install(after);
        }

        internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        public bool Remember(AgentRef agent, int subject) =>
            subject > 0 && Enqueue(agent, state => state.Remember(subject));

        public bool Report(AgentRef agent, int subject, double x, double y) =>
            subject > 0 && Finite(x) && Finite(y) && Enqueue(agent, state => state.Report(subject, x, y));

        public bool Forget(AgentRef agent, int subject) =>
            subject > 0 && Enqueue(agent, state => state.Forget(subject));

        public bool Grant(AgentRef agent, double points) =>
            Finite(points) && points > 0 &&
            Enqueue(agent, state => state.Balance = Math.Min(mCapacity, state.Balance + points), budgetOnly: true);

        /// <summary>一个来源只保留最后的声明。inputs 的角色顺序是问题语义的一部分。</summary>
        public bool Declare(AgentRef agent, int source, ThoughtStage stage, int definition, ThoughtInput[] inputs,
            double attention = 1, int parameter = 0, int assumption = 0)
        {
            if (source <= 0 || definition <= 0 || (uint)stage > (uint)ThoughtStage.Decision ||
                !Finite(attention) || attention < 0 || inputs == null) return false;
            var copy = (ThoughtInput[])inputs.Clone();
            foreach (var input in copy)
                if (!input.ValidFor(stage, source)) return false;
            var demand = new Demand(source, stage, definition, parameter, assumption, attention, copy);
            return Enqueue(agent, state => state.Demands[source] = demand);
        }

        public bool Withdraw(AgentRef agent, int source) =>
            source > 0 && Enqueue(agent, state => state.Demands.Remove(source));

        public bool RequestReview(AgentRef agent, int source) =>
            source > 0 && Enqueue(agent, state => state.Reviews.Add(source));

        public bool TryRead(int carrierId, out AgentSnapshot snapshot)
        {
            snapshot = null;
            return Thread.CurrentThread.ManagedThreadId == mThread &&
                ReadSnapshot(mStore.GetTrait<AgentTrait>(carrierId), out snapshot);
        }

        public bool TryRead(ECSSystemFrame frame, int carrierId, out AgentSnapshot snapshot)
        {
            snapshot = null;
            return frame != null && frame.TryReadBuffer<AgentRow>(carrierId, out var rows) &&
                rows.Length != 0 && ReadSnapshot(AgentTrait.Project(rows), out snapshot);
        }
    }
}
