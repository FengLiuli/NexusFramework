using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusFramework.AI
{
    public sealed partial class AgentSnapshot
    {
        // 只保留此快照解包出的声明，不引用服务、输入队列或下一批工作区。
        private readonly IReadOnlyDictionary<int, Demand> mSources;
        private readonly IReadOnlyDictionary<int, Demand> mOperations;

        internal AgentSnapshot(IReadOnlyDictionary<int, Demand> sources, IReadOnlyDictionary<int, Demand> operations) =>
            (mSources, mOperations) = (sources, operations);

        /// <summary>按本快照的操作声明与组范围查询。组 0 指 Global。不会推进游标或重新计算。</summary>
        public OperationExplanation Explain(int operation, int group = 0)
        {
            mOperations.TryGetValue(operation, out var demand);
            return new OperationExplanation(this, operation, group, demand);
        }

        /// <summary>以完整引用追溯 Current 或 Basis 中的直接依赖，不能命中复用槽位的新代。</summary>
        public bool TryGetThought(ThoughtRef reference, out ThoughtSnapshot thought)
        {
            foreach (var item in Thoughts)
                if (item.Ref.Equals(reference)) { thought = item; return true; }
            thought = null;
            return false;
        }

        /// <summary>来源尚未绑定成思考项时，仍可沿其声明继续核查所需的记忆或更早的来源。</summary>
        public bool TryGetDeclaredInputs(int source, out IReadOnlyList<ThoughtInput> inputs)
        {
            if (mSources.TryGetValue(source, out var demand))
            {
                inputs = Array.AsReadOnly((ThoughtInput[])demand.Inputs.Clone());
                return true;
            }
            inputs = Array.Empty<ThoughtInput>();
            return false;
        }
    }

    /// <summary>操作在指定组的一次快照查询。声明、当前候选、本批比较与历史选择各自独立。</summary>
    public sealed class OperationExplanation
    {
        public AgentRef Agent { get; }
        public long Batch { get; }
        public int Operation { get; }
        public int Group { get; }
        public bool Declared { get; }
        public int Target { get; }
        public bool TargetMissing { get; }
        public int MissingSource { get; }
        public IReadOnlyList<ThoughtInput> Inputs { get; }
        public ActionChange RequestedChange { get; }
        public bool HostAllowed { get; }
        public int? HostReason { get; }
        public CandidateSnapshot Candidate { get; }
        public ThoughtSnapshot Utility => Candidate?.Utility;
        public DecisionGroupSnapshot Decision { get; }
        public bool InScope { get; }
        public bool Comparable => InScope && Candidate?.Comparable == true;
        public bool Compared { get; }
        public bool Selected { get; }
        public ProposalStatus Proposal { get; }
        public IntentFeedback? Feedback { get; }
        public IntentFeedback? ChoiceFeedback { get; }

        internal OperationExplanation(AgentSnapshot snapshot, int operation, int group, Demand demand)
        {
            Agent = snapshot.Agent;
            Batch = snapshot.Batch;
            Operation = operation;
            Group = group;
            if (group == 0) Decision = snapshot.Global;
            else if (snapshot.TryGetGroup(group, out var decision)) Decision = decision;
            InScope = (operation > 0 || demand != null) && Decision != null &&
                (group == 0 || Decision.Operations.Contains(operation));

            Declared = demand != null;
            Inputs = Declared ? Array.AsReadOnly((ThoughtInput[])demand.Inputs.Clone()) : Array.Empty<ThoughtInput>();
            if (Declared)
            {
                var spec = demand.Spec;
                Target = spec.Target;
                TargetMissing = Target != 0 && !snapshot.TryGetMemory(Target, out _);
                HostAllowed = spec.Allowed;
                if (spec.HasHostReason) HostReason = spec.HostReason;
                RequestedChange = new ActionChange(spec.Change);
                foreach (var input in Inputs)
                    if (!snapshot.TryGetThought(input.Key, out var parent) || parent.Stage >= ThoughtStage.Utility)
                    {
                        MissingSource = input.Key;
                        break;
                    }
            }

            snapshot.TryGetCandidate(operation, out var candidate);
            Candidate = candidate;
            Compared = candidate != null && Decision?.Decided == true &&
                Decision.Basis.Any(item => item.Candidate.Equals(candidate.Ref));
            Selected = Compared && Decision.Choice.Equals(candidate.Ref);
            if (Selected) Proposal = Decision.Proposal;
            else if (Compared && Decision.Keep) Proposal = ProposalStatus.Keep;

            // 历史所选身份可能已撤下或换代。同一业务键不能把它的报告归给当前候选。
            foreach (var report in snapshot.Feedback)
            {
                var issued = report.Intent.Candidate;
                if (issued.Operation != operation) continue;
                if (candidate != null && issued.Equals(candidate.Ref)) Feedback = report;
                if (Decision != null && Decision.LastIntentSequence == report.Intent.Sequence &&
                    issued.Equals(Decision.Choice)) ChoiceFeedback = report;
            }
        }
    }
}
