using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusFramework.AI
{
    [Serializable]
    internal struct DecisionHistory
    {
        public Progress Progress;
        public long SetRev, BasisSetRev;
        public CandidateRef Choice;
    }

    internal enum IntentSupport { None, Active, Suspended }

    [Serializable]
    internal struct GroupScope
    {
        public int Group, Order;
        public double Attention;
        public IntentSupport Support;
        public ProposalStatus Proposal;
        public long LastIntentSequence;
        public int RelatedGroup;
        public CandidateRef RelatedCandidate;
        public CandidateRef Blocker;
    }

    internal sealed class DecisionGroup
    {
        internal GroupScope Scope;
        internal int[] Operations;
        internal Thought Item;
        internal bool OrderChanged;
        internal CandidateRef Choice => mChoice;
        internal bool Decided => Item.Progress.Status == ThoughtStatus.Succeeded;
        internal bool Includes(int operation) => Scope.Group == 0 || Array.BinarySearch(Operations, operation) >= 0;
        internal bool ChoiceEligible
        {
            get
            {
                foreach (var input in Current)
                    if (input.Candidate.SameAs(mChoice)) return true;
                return false;
            }
        }
        internal DecisionInput[] Current { get; private set; } = Array.Empty<DecisionInput>();
        internal DecisionInput[] Basis { get; private set; } = Array.Empty<DecisionInput>();
        private long mSetRev, mBasisSetRev;
        private CandidateRef mChoice;

        internal DecisionHistory History => new()
        {
            Progress = Item.Progress, SetRev = mSetRev, BasisSetRev = mBasisSetRev, Choice = mChoice
        };

        internal void Restore(DecisionHistory history, DecisionInput[] basis, IEnumerable<Thought> utilities)
        {
            Item.Progress = history.Progress;
            mSetRev = history.SetRev;
            mBasisSetRev = history.BasisSetRev;
            mChoice = history.Choice;
            Basis = basis;
            // 可比集合可从本批存下的效用完整恢复，读快照本身不产生新修订。
            Current = Comparable(utilities);
        }

        private DecisionInput[] Comparable(IEnumerable<Thought> utilities)
        {
            var values = new List<DecisionInput>();
            foreach (var utility in utilities)
                if (utility.Allowed && utility.HasResult && Includes(utility.Operation))
                    values.Add(new DecisionInput
                    {
                        Candidate = utility.Candidate, Utility = utility.Ref,
                        ResultRev = utility.Progress.ResultRev, Score = utility.Progress.Result
                    });
            return values.ToArray();
        }

        // 重新绑定或候选效用写回后刷新。集合从非空变为空再恢复时，旧依据也必须复核。
        internal void Refresh(IEnumerable<Thought> utilities)
        {
            var next = Comparable(utilities);
            bool changed = Current.Length != next.Length;
            for (int i = 0; !changed && i < next.Length; i++)
                changed = !Current[i].Candidate.SameAs(next[i].Candidate);
            if (changed) mSetRev = checked(mSetRev + 1);
            Current = next;
        }

        internal bool InputsChanged
        {
            get
            {
                if (mSetRev != mBasisSetRev) return true;
                for (int i = 0; i < Current.Length; i++)
                    if (Current[i].ResultRev != Basis[i].ResultRev) return true;
                return false;
            }
        }

        internal void Decide(AgentState owner)
        {
            if (Item.Progress.Grant == ThoughtGrant.None)
            {
                if (Item.Pending) Item.Progress.Status = ThoughtStatus.Waiting;
                return;
            }
            if (!Item.HasInputs || !Item.Pending)
            {
                Item.Progress.Status = ThoughtStatus.Skipped;
                return;
            }

            Item.Progress.StartOrder = owner.SpendPoint();
            var choice = default(CandidateRef);
            double best = 0;
            // 候选按操作键升序提供。仅严格更高的正分能替换当前选择，非正分均维持。
            foreach (var input in Current)
                if (input.Score > best)
                {
                    best = input.Score;
                    choice = input.Candidate;
                }

            if (!Item.HasResult || !choice.SameAs(mChoice))
                Item.Progress.ResultRev = checked(Item.Progress.ResultRev + 1);
            Item.Progress.ComputationRev = checked(Item.Progress.ComputationRev + 1);
            Item.Progress.LastSuccessBatch = owner.Batch;
            Item.Progress.Status = ThoughtStatus.Succeeded;
            Item.Progress.Review = false;
            mChoice = choice;
            mBasisSetRev = mSetRev;
            Basis = Current;
        }

        internal void Resolve(ProposalStatus status, DecisionGroup related = null)
        {
            Scope.Proposal = status;
            Scope.LastIntentSequence = status == ProposalStatus.Duplicate ? related.Scope.LastIntentSequence : 0;
            Scope.RelatedGroup = related?.Scope.Group ?? 0;
            Scope.RelatedCandidate = related?.Choice ?? default;
            Scope.Blocker = status == ProposalStatus.Blocked ? Scope.RelatedCandidate : default;
            Scope.Support = status is ProposalStatus.Accepted or ProposalStatus.Duplicate
                ? IntentSupport.Active : IntentSupport.None;
        }
    }

    internal sealed partial class AgentState
    {
        internal readonly SortedDictionary<int, Demand> CandidateDemands = new();
        internal readonly HashSet<int> CandidateReviews = new();
        private readonly SortedDictionary<int, Thought> mUtilities = new();
        private readonly SortedDictionary<int, DecisionGroup> mGroups = new();
        private readonly SortedSet<OperationPair> mConflicts = new();
        internal readonly Dictionary<int, (int[] Operations, double Attention, int Order)> GroupEdits = new();
        internal readonly Dictionary<OperationPair, bool> ConflictEdits = new();

        internal void DeclareCandidate(Demand demand)
        {
            mHeader.UsesCandidates = true;
            CandidateDemands[demand.Spec.Operation] = demand;
        }

        private void ApplyGroupEdits()
        {
            foreach (var edit in GroupEdits)
            {
                var value = edit.Value;
                if (value.Operations == null)
                {
                    mGroups.Remove(edit.Key);
                    continue;
                }
                if (!mGroups.TryGetValue(edit.Key, out var decision))
                {
                    decision = new DecisionGroup();
                    mGroups.Add(edit.Key, decision);
                }
                else decision.OrderChanged = decision.Scope.Order != value.Order;
                decision.Scope.Group = edit.Key;
                decision.Scope.Order = value.Order;
                decision.Scope.Attention = value.Attention;
                // 旧投影仍可见时排入的组编辑，不得复活已撤下的外部操作。
                decision.Operations = value.Operations.Length != 0 && value.Operations[0] < 0
                    ? Array.FindAll(value.Operations, HasOperationKey) : value.Operations;
            }
            if (mGroups.Count > 1) mGroups.Remove(0);
            if (mGroups.Count == 0 && mHeader.UsesCandidates)
                mGroups.Add(0, new DecisionGroup
                {
                    Scope = new GroupScope { Attention = 1 }, Operations = Array.Empty<int>()
                });
        }

        private void BindCandidates(Dictionary<int, Thought> bySource)
        {
            mUtilities.Clear();
            if (mGroups.Count == 0 && CandidateDemands.Count == 0) return;

            DecisionGroup single = null;
            foreach (var decision in mGroups.Values)
            {
                decision.Item = new Thought(this, decision);
                Thoughts.Add(decision.Item);
                if (mGroups.Count == 1) single = decision;
            }
            if (CandidateDemands.Count == 0) return;
            foreach (var demand in CandidateDemands.Values)
            {
                var spec = demand.Spec;
                long generation = 0;
                if (spec.Target != 0)
                {
                    if (!Memories.TryGetValue(spec.Target, out var target)) continue;
                    generation = target.Generation;
                }
                if (!TryBind(demand, bySource, out var bindings)) continue;
                var utility = new Thought(this, spec, bindings, generation, ResolveChange(spec)) { Attention = spec.Attention };
                mUtilities.Add(spec.Operation, utility);
                Thoughts.Add(utility);
                foreach (var binding in bindings) binding.Parent.Successors.Add(utility);
                if (!utility.Allowed) continue;
                if (single != null) Link(utility, single);
                else
                    foreach (var decision in mGroups.Values) Link(utility, decision);
            }

            // 唯一的组也可能是显式组，仍需按操作范围筛选。
            static void Link(Thought utility, DecisionGroup decision)
            {
                if (decision.Includes(utility.Operation)) utility.Successors.Add(decision.Item);
            }
        }

        private void PrepareDecisions()
        {
            foreach (var decision in mGroups.Values) decision.Refresh(mUtilities.Values);
            foreach (var edit in ConflictEdits)
            {
                var pair = edit.Key;
                if (!HasOperationKey(pair.First) || !HasOperationKey(pair.Second)) continue;
                bool changed = edit.Value ? mConflicts.Add(pair) : mConflicts.Remove(pair);
                if (!changed) continue;
                foreach (var decision in mGroups.Values)
                    if (decision.Scope.Group != 0 && (decision.Includes(pair.First) || decision.Includes(pair.Second)))
                        decision.Item.Progress.Review = true;
            }

            if (GroupEdits.Count == 0) return;
            foreach (var decision in mGroups.Values)
            {
                if (decision.OrderChanged)
                {
                    decision.Item.Progress.Review = true;
                    foreach (var peer in mGroups.Values)
                        if (decision.Operations.Any(a => peer.Operations.Any(b => a == b || Conflicts(a, b))))
                            peer.Item.Progress.Review = true;
                }
            }
        }

        private void ReviewBlockers()
        {
            foreach (var decision in mGroups.Values)
            {
                // 阻挡关系可以跨批存在。最后一个支持该候选的组失去资格后，受阻方才需重新竞争。
                var blocker = decision.Scope.Blocker;
                if (blocker.Operation != 0 && !mGroups.Values.Any(g => g.Scope.Support == IntentSupport.Active &&
                    g.Choice.SameAs(blocker) && g.ChoiceEligible))
                    decision.Item.Progress.Review = true;
            }
        }

        private bool Conflicts(int a, int b)
        {
            if (a == b) return false;
            if (mConflicts.Contains(new OperationPair(a, b))) return true;
            // 调整、中断或组合中的解除只能有一个改变占用该次执行实例。
            return mUtilities.TryGetValue(a, out var first) && mUtilities.TryGetValue(b, out var second) &&
                first.Change.Spec.Binding.Generation != 0 &&
                first.Change.Spec.Binding.SameAs(second.Change.Spec.Binding);
        }
    }
}
