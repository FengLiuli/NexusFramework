using System;
using System.Threading;

namespace NexusFramework.AI
{
    /// <summary>消费者自行保留。default 表示尚未成功读取，首次成功后绑定到该次挂载。</summary>
    public readonly struct IntentCursor
    {
        // 较新的一项已读时，较早的一项可能正暂停。只记这些尚未读到且可能恢复的序号。
        private readonly long[] mDeferred;
        public AgentRef Agent { get; }
        public long Sequence { get; }
        public bool IsBound => Sequence != 0;

        internal IntentCursor(AgentRef agent, long sequence, long[] deferred = null) =>
            (Agent, Sequence, mDeferred) = (agent, sequence, deferred);

        internal bool Unread(long sequence) =>
            sequence > Sequence || mDeferred != null && Array.BinarySearch(mDeferred, sequence) >= 0;
    }

    /// <summary>已发布的具体选择及其首次发出时的决策出处。业务操作键为 Candidate.Operation。</summary>
    public readonly struct DecisionIntent
    {
        public AgentRef Agent => Candidate.Owner;
        public long Sequence { get; }
        public int Group { get; }
        public CandidateRef Candidate { get; }
        public ActionChange Change { get; }
        public ThoughtRef Decision { get; }
        public long Batch { get; }
        public long ComputationRev { get; }
        public long ResultRev { get; }

        internal DecisionIntent(IntentState state)
        {
            var origin = state.Origin;
            Sequence = origin.Sequence;
            Group = origin.Group;
            Candidate = origin.Candidate;
            Change = new ActionChange(state.Details.Change);
            Decision = origin.Decision;
            Batch = origin.Batch;
            ComputationRev = origin.ComputationRev;
            ResultRev = origin.ResultRev;
        }
    }

    public sealed partial class AIService
    {
        /// <summary>仅拉取默认 Global 的已发布意图。显式组使用 TryPullIntents。</summary>
        public bool TryPullIntent(AgentRef agent, ref IntentCursor cursor, out DecisionIntent intent)
        {
            intent = default;
            var items = PublishedIntents(agent, cursor);
            foreach (var item in items)
            {
                if (item.Origin.Group != 0 || !item.Readable || !cursor.Unread(item.Sequence)) continue;
                intent = new DecisionIntent(item);
                cursor = new IntentCursor(agent, intent.Sequence);
                return true;
            }
            return false;
        }

        /// <summary>按发出序号拉取所有当前仍有效且本消费者未读的改变。两种决策模式都可用。</summary>
        public bool TryPullIntents(AgentRef agent, ref IntentCursor cursor, out DecisionIntent[] intents)
        {
            intents = Array.Empty<DecisionIntent>();
            var prior = cursor;
            var items = PublishedIntents(agent, prior);
            int readable = 0, suspended = 0;
            foreach (var item in items)
            {
                if (!Unread(item)) continue;
                if (item.Readable) readable++;
                else suspended++;
            }
            if (readable == 0) return false;

            // 只在实际交付时分配。按同一份发布记录的原序保留未读暂停项，旧游标的副本仍可独立使用。
            intents = new DecisionIntent[readable];
            var deferred = suspended == 0 ? null : new long[suspended];
            int next = 0, pending = 0;
            foreach (var item in items)
            {
                if (!Unread(item)) continue;
                if (item.Readable) intents[next++] = new DecisionIntent(item);
                else deferred[pending++] = item.Sequence;
            }
            long sequence = Math.Max(prior.Sequence, intents[intents.Length - 1].Sequence);
            cursor = new IntentCursor(agent, sequence, deferred);
            return true;

            bool Unread(IntentState item) =>
                item.Details.Status == FeedbackStatus.Unknown && prior.Unread(item.Sequence);
        }

        private IntentState[] PublishedIntents(AgentRef agent, IntentCursor cursor)
        {
            if (Thread.CurrentThread.ManagedThreadId != mThread || agent.World != mWorld ||
                agent.CarrierId <= 0 || agent.Lifetime <= 0 || cursor.IsBound && !cursor.Agent.SameAs(agent))
                return Array.Empty<IntentState>();

            var data = mStore.GetTrait<AgentTrait>(agent.CarrierId);
            return data != null && data.Header.Agent.SameAs(agent) ? data.Intents : Array.Empty<IntentState>();
        }
    }

    [Serializable]
    internal struct IntentOrigin
    {
        public int Group;
        public long Sequence;
        public CandidateRef Candidate;
        public ThoughtRef Decision;
        public long Batch, ComputationRev, ResultRev;
    }

    [Serializable]
    internal struct IntentDetails
    {
        public ChangeSpec Change;
        public bool Active, EndReported;
        public FeedbackStatus Status;
        public int Reason;
        public long FeedbackBatch;
    }

    // 出处与结果分占两行，避免扩大每个记忆、输入、效用所占的缓冲元素。
    [Serializable]
    internal sealed class IntentState
    {
        public IntentOrigin Origin;
        public IntentDetails Details;
        internal long Sequence => Origin.Sequence;
        internal CandidateRef Candidate => Origin.Candidate;
        internal bool Active => Details.Active;
        internal bool Readable => Active && Details.Status == FeedbackStatus.Unknown;
        internal bool CanReport => (Active || Details.EndReported) && Details.Status == FeedbackStatus.Unknown;
    }
}
