using System;
using System.Collections.Generic;

namespace NexusFramework.AI
{
    [Serializable]
    public struct CandidateRef
    {
        public AgentRef Owner;
        public int Operation;
        public int Target;
        public long TargetGeneration;
        public long Generation;

        internal readonly bool SameAs(in CandidateRef other) =>
            Operation == other.Operation && Target == other.Target && TargetGeneration == other.TargetGeneration &&
            Generation == other.Generation && Owner.SameAs(other.Owner);
    }

    public sealed class CandidateSnapshot
    {
        internal CandidateSnapshot() { }
        public CandidateRef Ref { get; internal set; }
        public bool Allowed { get; internal set; }
        public ActionChange Change { get; internal set; }
        public ChangeBlock Block { get; internal set; }
        public ActivityRef BlockingActivity { get; internal set; }
        public ThoughtSnapshot Utility { get; internal set; }
        public bool Comparable => Allowed && Utility.HasResult;
    }

    /// <summary>比较时实际使用的候选身份、效用引用、分数及结果修订。</summary>
    [Serializable]
    public struct DecisionInput
    {
        public CandidateRef Candidate;
        public ThoughtRef Utility;
        public long ResultRev;
        public double Score;
    }

    public sealed class GlobalDecisionSnapshot : DecisionGroupSnapshot
    {
        internal GlobalDecisionSnapshot(DecisionGroup decision) : base(decision) { }
    }

    public sealed partial class AIService
    {
        /// <summary>每个正整数操作键最多一条当前声明。target 为 0 表示无目标。效用只读取早期阶段的标量结果。</summary>
        public bool DeclareCandidate(AgentRef agent, int operation, int definition, ThoughtInput[] inputs,
            int target = 0, bool allowed = true, double attention = 1, int parameter = 0, int assumption = 0) =>
            DeclareChange(agent, operation, definition, inputs, ActionChange.Start(operation),
                target, allowed, attention, parameter, assumption);

        public bool DeclareChange(AgentRef agent, int operation, int definition, ThoughtInput[] inputs,
            ActionChange change, int target = 0, bool allowed = true, double attention = 1,
            int parameter = 0, int assumption = 0)
        {
            if (operation <= 0 || definition <= 0 || target < 0 || !Finite(attention) || attention < 0 ||
                inputs == null || change.Behavior <= 0 || change.IsCombined) return false;
            var copy = (ThoughtInput[])inputs.Clone();
            foreach (var input in copy)
                if (!input.ValidFor(ThoughtStage.Utility, 0)) return false;
            var spec = new SourceSpec
            {
                Operation = operation, Stage = ThoughtStage.Utility, Definition = definition, Target = target,
                Allowed = allowed, Attention = attention, Parameter = parameter, Assumption = assumption,
                Change = change.Spec
            };
            return Enqueue(agent, state =>
            {
                if (change.Kind == ChangeKind.Start || state.HasActivity(change.Activity))
                    state.DeclareCandidate(new Demand(spec, copy));
            }, (data, pending) => change.Kind == ChangeKind.Start || pending.IsCurrent(data, change.Activity));
        }

        public bool WithdrawCandidate(AgentRef agent, int operation) =>
            operation > 0 && Enqueue(agent, state => state.CandidateDemands.Remove(operation));

        public bool SetCandidateAllowed(AgentRef agent, int operation, bool allowed) =>
            SetCondition(agent, operation, allowed, null);

        /// <summary>条件排除时可保存项目原因码，包括 0。放行或不提供原因时清除旧码。</summary>
        public bool SetCandidateAllowed(AgentRef agent, int operation, bool allowed, int reason) =>
            SetCondition(agent, operation, allowed, reason);

        private bool SetCondition(AgentRef agent, int operation, bool allowed, int? reason) =>
            CanReferenceOperation(agent, operation) && Enqueue(agent, state =>
            {
                if (!state.CandidateDemands.TryGetValue(operation, out var demand)) return;
                demand.Spec.Allowed = allowed;
                demand.Spec.HasHostReason = !allowed && reason.HasValue;
                demand.Spec.HostReason = demand.Spec.HasHostReason ? reason.Value : 0;
            });

        public bool RequestCandidateReview(AgentRef agent, int operation) =>
            CanReferenceOperation(agent, operation) && Enqueue(agent, state => state.CandidateReviews.Add(operation));
    }
}
