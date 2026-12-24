using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NexusFramework.DataCarrier;
using Unity.Entities;

namespace NexusFramework.AI
{
    [Serializable]
    internal struct AgentHeader
    {
        public AgentRef Agent;
        public long Batch, Generation, LastIntentSequence;
        public double Balance, Budget;
        public int Spent;
        public bool UsesCandidates;
    }

    [Serializable]
    internal struct SourceSpec
    {
        public int Source, Definition, Parameter, Assumption;
        public int Operation, Target;
        public bool Allowed, HasHostReason;
        public int HostReason;
        public ThoughtStage Stage;
        public double Attention;
        public ChangeSpec Change;
    }

    [Serializable]
    internal sealed class Demand
    {
        public SourceSpec Spec;
        public ThoughtInput[] Inputs;

        internal Demand(SourceSpec spec, ThoughtInput[] inputs) => (Spec, Inputs) = (spec, inputs);

        internal Demand(int source, ThoughtStage stage, int definition, int parameter, int assumption,
            double attention, ThoughtInput[] inputs) : this(new SourceSpec
        {
            Source = source, Stage = stage, Definition = definition, Parameter = parameter,
            Assumption = assumption, Attention = attention
        }, inputs) { }
    }

    [Serializable]
    internal struct Progress
    {
        public int Slot, StartOrder;
        public long Generation, ComputationRev, ResultRev, LastSuccessBatch;
        public double Result, Reliability, Priority;
        public bool Review, Ready;
        public ThoughtGrant Grant;
        public ThoughtStatus Status;
        public int FailureCode;
    }

    [Serializable]
    internal sealed class SavedThought
    {
        public int Source, Operation;
        public Progress Progress;
        public ThoughtValue[] Basis;
    }

    [Serializable]
    internal sealed class SavedGroup
    {
        public GroupScope Scope;
        public int[] Operations;
        public DecisionHistory History;
        public DecisionInput[] Basis;
    }

    internal enum RowKind
    {
        Header, Memory, Fact, Preference, Activity, ActivityRule, Source, Input, Thought, Basis, Group, Member, Decision,
        Compared, Conflict, Intent, Details
    }

    // 一次 AddTrait 整体挂载，移除时一起回收。每行只使用与 Kind 对应的非托管字段。
    [InternalBufferCapacity(0)]
    [StructLayout(LayoutKind.Explicit)]
    internal struct AgentRow : IBufferElementData
    {
        [FieldOffset(0)] public RowKind Kind;
        [FieldOffset(4)] public int Count;
        [FieldOffset(8)] public int Source;
        [FieldOffset(12)] public int Operation;
        [FieldOffset(16)] public AgentHeader Header;
        [FieldOffset(16)] public MemoryState Memory;
        [FieldOffset(16)] public FactState Fact;
        [FieldOffset(16)] public PreferenceState Preference;
        [FieldOffset(16)] public ActivityState Activity;
        [FieldOffset(16)] public ActivityRule ActivityRule;
        [FieldOffset(16)] public SourceSpec Spec;
        [FieldOffset(16)] public ThoughtInput Input;
        [FieldOffset(16)] public Progress Progress;
        [FieldOffset(16)] public ThoughtValue Basis;
        [FieldOffset(16)] public GroupScope Scope;
        [FieldOffset(16)] public DecisionHistory History;
        [FieldOffset(16)] public DecisionInput Compared;
        [FieldOffset(16)] public OperationPair Conflict;
        [FieldOffset(16)] public IntentOrigin Intent;
        [FieldOffset(16)] public IntentDetails Details;
    }

    // ECS 的 SnapshotTrait 只序列化拆开的有效记录，不把联合布局交给 JSON。
    [Serializable]
    internal sealed class AgentTrait : DataTrait
    {
        public AgentHeader Header;
        public MemoryState[] Memories;
        public FactState[] Facts;
        public PreferenceState[] Preferences;
        public ActivityState[] Activities;
        public ActivityRule[] ActivityRules;
        public Demand[] Demands;
        public SavedThought[] Thoughts;
        public SavedGroup[] Groups;
        public OperationPair[] Conflicts;
        public IntentState[] Intents;

        internal static AgentTrait Project(IReadOnlyList<AgentRow> rows)
        {
            int length = rows.Count;
            var header = length == 0 ? default : rows[0];
            if (length == 0 || header.Kind != RowKind.Header)
                throw new InvalidOperationException("Missing AI carrier header.");

            // 只统计实际行类型，不按尚未校验的 Count 跳行。序列及错误仍按原顺序解析一次。
            Span<int> counts = stackalloc int[(int)RowKind.Details + 1];
            counts.Clear();
            var array = rows as AgentRow[];
            for (int p = 1; p < length; p++)
            {
                int kind = (int)(array != null ? array[p].Kind : rows[p].Kind);
                if ((uint)kind < (uint)counts.Length) counts[kind]++;
            }
            var data = new AgentTrait
            {
                Header = header.Header,
                Memories = Allocate<MemoryState>(counts[(int)RowKind.Memory]),
                Facts = Allocate<FactState>(counts[(int)RowKind.Fact]),
                Preferences = Allocate<PreferenceState>(counts[(int)RowKind.Preference]),
                Activities = Allocate<ActivityState>(counts[(int)RowKind.Activity]),
                ActivityRules = Allocate<ActivityRule>(counts[(int)RowKind.ActivityRule]),
                Demands = Allocate<Demand>(counts[(int)RowKind.Source]),
                Thoughts = Allocate<SavedThought>(counts[(int)RowKind.Thought]),
                Groups = Allocate<SavedGroup>(counts[(int)RowKind.Group]),
                Conflicts = Allocate<OperationPair>(counts[(int)RowKind.Conflict]),
                Intents = Allocate<IntentState>(counts[(int)RowKind.Intent])
            };

            var offsets = counts;
            offsets.Clear();
            int i = 1;
            while (i < length)
            {
                var row = rows[i++];
                int kind = (int)row.Kind;
                switch (row.Kind)
                {
                    case RowKind.Memory:
                        data.Memories[offsets[kind]++] = row.Memory;
                        break;
                    case RowKind.Fact:
                        data.Facts[offsets[kind]++] = row.Fact;
                        break;
                    case RowKind.Preference:
                        data.Preferences[offsets[kind]++] = row.Preference;
                        break;
                    case RowKind.Activity:
                        data.Activities[offsets[kind]++] = row.Activity;
                        break;
                    case RowKind.ActivityRule:
                        data.ActivityRules[offsets[kind]++] = row.ActivityRule;
                        break;
                    case RowKind.Source:
                        var inputs = Children<ThoughtInput>(row.Count);
                        for (int j = 0; j < inputs.Length; j++) inputs[j] = Next(RowKind.Input).Input;
                        data.Demands[offsets[kind]++] = new Demand(row.Spec, inputs);
                        break;
                    case RowKind.Thought:
                        var basis = Children<ThoughtValue>(row.Count);
                        for (int j = 0; j < basis.Length; j++) basis[j] = Next(RowKind.Basis).Basis;
                        data.Thoughts[offsets[kind]++] = new SavedThought
                        {
                            Source = row.Source, Operation = row.Operation, Progress = row.Progress, Basis = basis
                        };
                        break;
                    case RowKind.Group:
                        var operations = Children<int>(row.Count);
                        for (int j = 0; j < operations.Length; j++) operations[j] = Next(RowKind.Member).Operation;
                        var decision = Next(RowKind.Decision);
                        var compared = Children<DecisionInput>(decision.Count);
                        for (int j = 0; j < compared.Length; j++) compared[j] = Next(RowKind.Compared).Compared;
                        data.Groups[offsets[kind]++] = new SavedGroup
                        {
                            Scope = row.Scope, Operations = operations, History = decision.History, Basis = compared
                        };
                        break;
                    case RowKind.Conflict:
                        data.Conflicts[offsets[kind]++] = row.Conflict;
                        break;
                    case RowKind.Intent:
                        data.Intents[offsets[kind]++] = new IntentState
                        {
                            Origin = row.Intent, Details = Next(RowKind.Details).Details
                        };
                        break;
                    default:
                        throw new InvalidOperationException("Unexpected AI carrier row.");
                }
            }
            return data;

            static T[] Allocate<T>(int count) => count == 0 ? Array.Empty<T>() : new T[count];

            T[] Children<T>(int count)
            {
                // 负长度保留原数组分配的溢出错误，截断的子序列在分配前拒绝。
                if (count < 0) throw new OverflowException();
                if (count > length - i) throw BadSequence();
                return new T[count];
            }

            AgentRow Next(RowKind kind)
            {
                if (i >= length) throw BadSequence();
                var child = rows[i++];
                if (child.Kind != kind) throw BadSequence();
                return child;
            }

            static InvalidOperationException BadSequence() => new("Invalid AI input or basis sequence.");
        }
    }

    internal sealed partial class AgentState
    {
        private AgentHeader mHeader;
        private readonly int mReadRowCount;
        private readonly List<IntentState> mIntents = new();

        internal AgentState(AgentRef agent) => mHeader.Agent = agent;

        internal AgentState(AgentRow[] rows) : this(AgentTrait.Project(rows)) => mReadRowCount = rows.Length;

        internal AgentState(AgentTrait data)
        {
            mHeader = data.Header;
            mIntents.AddRange(data.Intents);
            mConflicts.UnionWith(data.Conflicts);
            foreach (var activity in data.Activities) mActivities.Add(activity.Ref.Behavior, activity);
            foreach (var rule in data.ActivityRules) SaveRule(rule);
            foreach (var memory in data.Memories) Memories.Add(memory.Subject, memory);
            foreach (var fact in data.Facts) mFacts.Add((fact.Subject, fact.Key), fact);
            foreach (var preference in data.Preferences) mPreferences.Add(preference.Key, preference);
            foreach (var demand in data.Demands)
                if (demand.Spec.Operation == 0) Demands.Add(demand.Spec.Source, demand);
                else CandidateDemands.Add(demand.Spec.Operation, demand);
            foreach (var saved in data.Groups)
                mGroups.Add(saved.Scope.Group, new DecisionGroup { Scope = saved.Scope, Operations = saved.Operations });
            var bySource = BindDemands();
            foreach (var saved in data.Thoughts)
            {
                var thought = saved.Operation == 0 ? bySource[saved.Source] : mUtilities[saved.Operation];
                thought.Progress = saved.Progress;
                thought.Basis = saved.Basis;
            }
            foreach (var saved in data.Groups)
                mGroups[saved.Scope.Group].Restore(saved.History, saved.Basis, mUtilities.Values);
        }

        internal AgentRow[] Store()
        {
            // 读入行数只作本批容量提示。行数不变时直接交付数组，增删时以实际写入长度为准。
            var rows = new AgentRow[Math.Max(1, mReadRowCount)];
            int used = 0;
            Append(new AgentRow { Kind = RowKind.Header, Header = mHeader });

            // 有序集合为空时也可能创建树遍历栈。
            if (Memories.Count != 0)
                foreach (var memory in Memories.Values) Append(new AgentRow { Kind = RowKind.Memory, Memory = memory });
            if (mFacts.Count != 0)
                foreach (var fact in mFacts.Values) Append(new AgentRow { Kind = RowKind.Fact, Fact = fact });
            if (mPreferences.Count != 0)
                foreach (var preference in mPreferences.Values)
                    Append(new AgentRow { Kind = RowKind.Preference, Preference = preference });
            if (mActivities.Count != 0)
                foreach (var activity in mActivities.Values) Append(new AgentRow { Kind = RowKind.Activity, Activity = activity });
            if (mActivityRules.Count != 0)
                foreach (var rule in mActivityRules.Values) Append(new AgentRow { Kind = RowKind.ActivityRule, ActivityRule = rule });
            if (Demands.Count != 0)
                foreach (var demand in Demands.Values) StoreDemand(demand);
            if (CandidateDemands.Count != 0)
                foreach (var demand in CandidateDemands.Values) StoreDemand(demand);
            if (Thoughts.Count != 0)
                foreach (var thought in Thoughts)
                {
                    if (thought.IsGroupDecision) continue;
                    // 普通项用本批任一来源恢复，专属效用按操作键恢复。跨批身份保存在槽内。
                    Append(new AgentRow
                    {
                        Kind = RowKind.Thought, Source = thought.Operation == 0 ? thought.Sources[0] : 0,
                        Operation = thought.Operation, Progress = thought.Progress, Count = thought.Basis.Length
                    });
                    foreach (var input in thought.Basis) Append(new AgentRow { Kind = RowKind.Basis, Basis = input });
                }
            if (mGroups.Count != 0)
                foreach (var group in mGroups.Values)
                {
                    Append(new AgentRow { Kind = RowKind.Group, Scope = group.Scope, Count = group.Operations.Length });
                    foreach (var key in group.Operations) Append(new AgentRow { Kind = RowKind.Member, Operation = key });
                    Append(new AgentRow { Kind = RowKind.Decision, History = group.History, Count = group.Basis.Length });
                    foreach (var input in group.Basis) Append(new AgentRow { Kind = RowKind.Compared, Compared = input });
                }
            if (mConflicts.Count != 0)
                foreach (var pair in mConflicts) Append(new AgentRow { Kind = RowKind.Conflict, Conflict = pair });
            foreach (var intent in mIntents)
            {
                Append(new AgentRow { Kind = RowKind.Intent, Intent = intent.Origin });
                Append(new AgentRow { Kind = RowKind.Details, Details = intent.Details });
            }
            if (used != rows.Length) Array.Resize(ref rows, used);
            return rows;

            void Append(in AgentRow row)
            {
                if (used == rows.Length) Array.Resize(ref rows, Math.Max(4, checked(used * 2)));
                rows[used++] = row;
            }

            void StoreDemand(Demand demand)
            {
                Append(new AgentRow { Kind = RowKind.Source, Spec = demand.Spec, Count = demand.Inputs.Length });
                foreach (var input in demand.Inputs) Append(new AgentRow { Kind = RowKind.Input, Input = input });
            }
        }

        internal AgentSnapshot Snapshot()
        {
            var thoughts = new List<ThoughtSnapshot>(Thoughts.Count);
            var candidates = new List<CandidateSnapshot>(mUtilities.Count);
            foreach (var item in Thoughts)
            {
                if (item.IsGroupDecision) continue;
                var snapshot = item.Snapshot();
                thoughts.Add(snapshot);
                if (item.Operation != 0)
                    candidates.Add(new CandidateSnapshot
                    {
                        Ref = item.Candidate, Allowed = item.Allowed, Utility = snapshot,
                        Change = new ActionChange(item.Change.Spec), Block = item.Change.Block,
                        BlockingActivity = item.Change.BlockingActivity
                    });
            }
            GlobalDecisionSnapshot global = null;
            var groups = new List<DecisionGroupSnapshot>();
            foreach (var group in mGroups.Values)
                if (group.Scope.Group == 0) global = new GlobalDecisionSnapshot(group);
                else groups.Add(new DecisionGroupSnapshot(group));
            return new AgentSnapshot(Demands, CandidateDemands)
            {
                Agent = Agent, Batch = mHeader.Batch, Balance = Balance,
                Budget = mHeader.Budget, Spent = mHeader.Spent,
                Facts = new List<FactState>(mFacts.Values).AsReadOnly(),
                Preferences = new List<PreferenceState>(mPreferences.Values).AsReadOnly(),
                Activities = new List<ActivityState>(mActivities.Values).AsReadOnly(),
                Feedback = mIntents.ConvertAll(item => new IntentFeedback(item)).AsReadOnly(),
                Memories = new List<MemoryState>(Memories.Values).AsReadOnly(), Thoughts = thoughts.AsReadOnly(),
                Candidates = candidates.AsReadOnly(), Global = global, Groups = groups.AsReadOnly()
            };
        }
    }
}
