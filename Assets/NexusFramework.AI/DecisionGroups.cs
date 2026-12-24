using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusFramework.AI
{
    /// <summary>本批实际提议的裁决结果。未决策时为 None，Choice 仍保留上次比较的选择。</summary>
    public enum ProposalStatus { None, Keep, Accepted, Duplicate, Blocked }

    public class DecisionGroupSnapshot
    {
        internal DecisionGroupSnapshot(DecisionGroup decision)
        {
            var scope = decision.Scope;
            var history = decision.History;
            Group = scope.Group;
            Order = scope.Order;
            Attention = scope.Attention;
            Reliability = history.Progress.Reliability;
            Priority = history.Progress.Priority;
            Ready = history.Progress.Ready;
            Operations = Array.AsReadOnly(decision.Operations);
            Ref = decision.Item.Ref;
            Current = Array.AsReadOnly(decision.Current);
            Basis = Array.AsReadOnly(decision.Basis);
            SetRev = history.SetRev;
            BasisSetRev = history.BasisSetRev;
            Choice = history.Choice;
            ComputationRev = history.Progress.ComputationRev;
            ResultRev = history.Progress.ResultRev;
            Pending = decision.Item.Pending;
            Grant = history.Progress.Grant;
            Status = history.Progress.Status;
            StartOrder = history.Progress.StartOrder;
            LastSuccessBatch = history.Progress.LastSuccessBatch;
            LastProposal = scope.Proposal;
            LastIntentSequence = scope.LastIntentSequence;
            Supporting = scope.Support == IntentSupport.Active;
            LastRelatedGroup = scope.RelatedGroup;
            LastRelatedCandidate = scope.RelatedCandidate;
            Blocker = scope.Blocker;
            Proposal = Decided ? scope.Proposal : ProposalStatus.None;
            RelatedGroup = Decided ? scope.RelatedGroup : 0;
            RelatedCandidate = Decided ? scope.RelatedCandidate : default;
        }

        public int Group { get; }
        public int Order { get; }
        public double Attention { get; }
        public double Reliability { get; }
        public double Priority { get; }
        public bool Ready { get; }
        public IReadOnlyList<int> Operations { get; }
        public ThoughtRef Ref { get; }
        public IReadOnlyList<DecisionInput> Current { get; }
        public IReadOnlyList<DecisionInput> Basis { get; }
        public long SetRev { get; }
        public long BasisSetRev { get; }
        public long ComputationRev { get; }
        public long ResultRev { get; }
        public bool HasResult => ComputationRev != 0;
        public bool Keep => HasResult && Choice.Operation == 0;
        public CandidateRef Choice { get; }
        public bool Pending { get; }
        public ThoughtGrant Grant { get; }
        public ThoughtStatus Status { get; }
        public bool Decided => Status == ThoughtStatus.Succeeded;
        public int StartOrder { get; }
        public long LastSuccessBatch { get; }
        public ProposalStatus LastProposal { get; }
        public long LastIntentSequence { get; }
        public bool Supporting { get; }
        public int LastRelatedGroup { get; }
        public CandidateRef LastRelatedCandidate { get; }
        public CandidateRef Blocker { get; }
        public ProposalStatus Proposal { get; }
        public int RelatedGroup { get; }
        public CandidateRef RelatedCandidate { get; }
    }

    public sealed partial class AIService
    {
        /// <summary>显式组替代 Global。操作集合允许为空，按升序去重。order 越小越先裁决，默认取组键。</summary>
        public bool DeclareGroup(AgentRef agent, int group, int[] operations, double attention = 1, int? order = null)
        {
            if (group <= 0 || operations == null || !Finite(attention) || attention < 0) return false;
            var keys = operations.Distinct().OrderBy(key => key).ToArray();
            foreach (var key in keys)
                if (!CanReferenceOperation(agent, key)) return false;
            return Enqueue(agent, state => state.GroupEdits[group] = (keys, attention, order ?? group));
        }

        public bool WithdrawGroup(AgentRef agent, int group) =>
            group > 0 && Enqueue(agent, state => state.GroupEdits[group] = default);

        /// <summary>按操作键声明对称的两两冲突。传 false 恢复相容。</summary>
        public bool SetConflict(AgentRef agent, int first, int second, bool conflict = true) =>
            first != second && CanReferenceOperation(agent, first) && CanReferenceOperation(agent, second) &&
            Enqueue(agent, state => state.ConflictEdits[new OperationPair(first, second)] = conflict);
    }

    [Serializable]
    internal struct OperationPair : IComparable<OperationPair>
    {
        public int First, Second;

        internal OperationPair(int first, int second) =>
            (First, Second) = first < second ? (first, second) : (second, first);

        public int CompareTo(OperationPair other) =>
            First == other.First ? Second.CompareTo(other.Second) : First.CompareTo(other.First);
    }
}
