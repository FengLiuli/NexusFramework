using System;
using System.Collections.Generic;
using System.Threading;
using NexusFramework.ECS;
using Unity.Entities;

namespace NexusFramework.AI
{
    public sealed partial class AIService
    {
        private void Install(Type[] after)
        {
            var runtime = mStore.Architecture?.GetService<ECSRuntimeService>();
            if (runtime == null || !mStore.RegisterBufferTrait<AgentTrait, AgentRow>(AgentTrait.Project))
                throw new InvalidOperationException("Install AI once on an initialized ECS host before its first frame.");
            runtime.RegisterSystem<AIBatchSystem>(Prepare, (system, frame) => system.Collect(frame), after);
        }

        private bool ReadSnapshot(AgentTrait data, out AgentSnapshot snapshot)
        {
            snapshot = null;
            if (data == null || data.Header.Agent.World != mWorld) return false;
            snapshot = new AgentState(data).Snapshot();
            return true;
        }

        internal bool Active => mStore.Architecture?.State == ArchitectureState.Initialized &&
            !(mStore.Architecture is IArchitectureLifecycleCoordinator coordinator && coordinator.IsClosing);

        internal void DiscardPending()
        {
            mInbox.Clear();
            mProcessingReports.Clear();
            mTimingEnabled = false;
            mTimings = default;
        }

        // ECS 故障后旧快照仍可读取，但类型目录已停止对外服务。
        private AgentTrait PublishedAgent(AgentRef agent)
        {
            if (Thread.CurrentThread.ManagedThreadId != mThread || !Active || agent.World != mWorld ||
                agent.CarrierId <= 0 || agent.Lifetime <= 0 ||
                mStore.GetTypeName(mStore.GetCarrierTypeId(agent.CarrierId)) == null) return null;
            var published = mStore.GetTrait<AgentTrait>(agent.CarrierId);
            return published != null && published.Header.Agent.SameAs(agent) ? published : null;
        }

        private bool Enqueue(AgentRef agent, Action<AgentState> apply, Func<AgentTrait, PendingInputs, bool> accept = null,
            bool budgetOnly = false)
        {
            if (mScoring) return false;
            var published = PublishedAgent(agent);
            if (published == null) return false;
            if (!mInbox.TryGetValue(agent, out var inputs)) inputs = new PendingInputs();
            if (accept != null && !accept(published, inputs)) return false;
            inputs.Commands.Add(apply);
            inputs.RequiresRebind |= !budgetOnly;
            mInbox[agent] = inputs;
            return true;
        }

        private void Prepare(AIBatchSystem system, ECSSystemFrame frame)
        {
            var batch = checked(++mBatch);
            var timer = mTimingEnabled ? new BatchTimer(batch) : null;
            var incoming = mInbox;
            mInbox = new Dictionary<AgentRef, PendingInputs>();
            mProcessingReports.Clear();
            var agents = new List<AgentState>();
            var ids = frame.GetBufferCarrierIds<AgentRow>();
            Array.Sort(ids);
            foreach (var id in ids)
            {
                if (!frame.TryReadBuffer<AgentRow>(id, out var rows))
                    throw new InvalidOperationException("AI buffer was removed while collecting inputs.");
                var state = rows.Length == 0
                    ? new AgentState(new AgentRef { World = mWorld, CarrierId = id, Lifetime = batch })
                    : new AgentState(rows);
                state.Balance = Math.Min(mCapacity, state.Balance + frame.ElapsedSeconds * mRefill);
                // 以真实挂载再次核对。旧投影尚可见期间受理的命令不得命中重用编号的新个体。
                if (incoming.TryGetValue(state.Agent, out var inputs))
                {
                    foreach (var sequence in inputs.Reports) mProcessingReports.Add((state.Agent, sequence));
                    foreach (var command in inputs.Commands) command(state);
                }
                state.Begin(batch, this, timer, rebind: rows.Length == 0 || inputs?.RequiresRebind == true);
                agents.Add(state);
            }
            system.Prepare(this, batch, agents, mCompute, timer);
            timer?.EndPrepare();
        }
    }

    [DisableAutoCreation]
    internal partial class AIBatchSystem : SystemBase
    {
        private AIService mService;
        private long mBatch;
        private List<AgentState> mAgents;
        private Action<ThoughtBatch> mCompute;
        private BatchTimer mTimer;

        internal void Prepare(AIService service, long batch, List<AgentState> agents, Action<ThoughtBatch> compute,
            BatchTimer timer) => (mService, mBatch, mAgents, mCompute, mTimer) = (service, batch, agents, compute, timer);

        protected override void OnUpdate()
        {
            if (mAgents == null) return;
            try
            {
                for (var stage = ThoughtStage.Consideration; stage <= ThoughtStage.Decision && mService.Active; stage++)
                {
                    mTimer?.BeginSection();
                    var offers = new List<Thought>();
                    foreach (var agent in mAgents)
                    {
                        if (stage == ThoughtStage.Decision) agent.Decide();
                        foreach (var item in agent.Thoughts)
                        {
                            if (item.Stage != stage || item.IsGroupDecision || item.Progress.Grant == ThoughtGrant.None) continue;
                            if (item.HasInputs && item.Pending) offers.Add(item);
                            else item.Progress.Status = ThoughtStatus.Skipped;
                        }
                    }
                    if (offers.Count != 0)
                    {
                        var work = new ThoughtBatch(mService, stage, mBatch, offers);
                        try { mCompute(work); }
                        finally { work.Close(); }
                    }
                    mTimer?.EndStage(stage);
                }
            }
            catch
            {
                ClearWork();
                throw;
            }
        }

        internal void Collect(ECSSystemFrame frame)
        {
            try
            {
                mTimer?.BeginSection();
                foreach (var agent in mAgents)
                    if (!frame.TryWriteBuffer(agent.Agent.CarrierId, agent.Store()))
                        throw new InvalidOperationException("AI buffer was removed before collection.");
                if (mTimer != null) mService.RecordTimings(mTimer.EndCollection());
            }
            finally { ClearWork(); }
        }

        private void ClearWork()
        {
            mAgents = null;
            mCompute = null;
            mTimer = null;
        }

        protected override void OnDestroy()
        {
            ClearWork();
            mService?.DiscardPending();
            mService = null;
        }
    }
}
