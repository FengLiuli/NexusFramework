using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusFramework.AI
{
    public enum FeedbackStatus { Unknown, Succeeded, Failed }

    /// <summary>整项改变的外部报告。Batch 是接纳报告的计算批次，未知时为 0。</summary>
    public readonly struct IntentFeedback
    {
        public DecisionIntent Intent { get; }
        public FeedbackStatus Status { get; }
        public int Reason { get; }
        public long Batch { get; }
        public bool CanReport { get; }

        internal IntentFeedback(IntentState state)
        {
            Intent = new DecisionIntent(state);
            Status = state.Details.Status;
            Reason = state.Details.Reason;
            Batch = state.Details.FeedbackBatch;
            CanReport = state.CanReport;
        }
    }

    public sealed partial class AIService
    {
        // 在接纳与下次发布之间，回调看到的快照可能仍是 Unknown。
        private readonly HashSet<(AgentRef Agent, long Sequence)> mProcessingReports = new();

        /// <summary>每项只接纳一次结果。review 仅请求复核尚存的同代效用，不推断活动状态。</summary>
        public bool ReportFeedback(AgentRef agent, DecisionIntent intent, bool succeeded, int reason = 0, bool review = false)
        {
            if (intent.Sequence <= 0 || !intent.Agent.Equals(agent)) return false;
            return Enqueue(agent, state => state.Reports.Add((intent, succeeded, reason, review)),
                (data, pending) => !mProcessingReports.Contains((agent, intent.Sequence)) &&
                    Array.Exists(data.Intents, item => item.CanReport && new DecisionIntent(item).Equals(intent)) &&
                    pending.Reports.Add(intent.Sequence));
        }
    }

    internal sealed partial class AgentState
    {
        internal readonly List<(DecisionIntent Intent, bool Succeeded, int Reason, bool Review)> Reports = new();

        private void ApplyReports()
        {
            foreach (var report in Reports)
            {
                var intent = report.Intent;
                var item = mIntents.Find(entry => entry.Sequence == intent.Sequence);
                if (item == null || !item.CanReport || !new DecisionIntent(item).Equals(intent)) continue;
                if (!mGroups.Values.Any(g => g.Scope.Support != IntentSupport.None &&
                    g.Choice.Equals(item.Candidate) && g.Includes(item.Candidate.Operation))) continue;

                bool same = mUtilities.TryGetValue(item.Candidate.Operation, out var utility) &&
                    utility.Allowed && utility.Candidate.Equals(item.Candidate);
                if (!same && !(item.Details.EndReported && CanFinishReport(item))) continue;
                item.Details.Status = report.Succeeded ? FeedbackStatus.Succeeded : FeedbackStatus.Failed;
                item.Details.Reason = report.Reason;
                item.Details.FeedbackBatch = mHeader.Batch;
                if (same && report.Review) utility.Progress.Review = true;
            }
        }

        // 只收到解除部分的结束报告后，允许原整项的结果稍后抵达。换代或改变目标后关闭窗口。
        private bool CanFinishReport(IntentState item)
        {
            var prior = item.Details.Change;
            if (mActivities.ContainsKey(prior.Binding.Behavior) ||
                !mGroups.Values.Any(g => g.Scope.Support != IntentSupport.None &&
                    g.Choice.Equals(item.Candidate) && g.Includes(item.Candidate.Operation)) ||
                !CandidateDemands.TryGetValue(item.Candidate.Operation, out var demand) || !demand.Spec.Allowed ||
                !mUtilities.TryGetValue(item.Candidate.Operation, out var current) ||
                current.Candidate.Target != item.Candidate.Target ||
                current.Candidate.TargetGeneration != item.Candidate.TargetGeneration) return false;
            if (prior.Kind != ChangeKind.Start)
                return current.Change.Block == ChangeBlock.MissingActivity && prior.Equals(current.Change.Spec);
            prior.Binding = default;
            return current.Allowed && prior.Equals(current.Change.Spec);
        }
    }
}
