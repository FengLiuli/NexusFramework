using System;
using System.Collections.Generic;

namespace NexusFramework.AI
{
    // 绑定固定输入身份，跨阶段读取时才取值。上游引用只在本次批次工作区内使用。
    internal readonly struct Binding : IComparable<Binding>
    {
        private readonly ThoughtValue mValue;
        internal readonly Thought Parent;

        internal Binding(ThoughtValue value) => (mValue, Parent) = (value, null);

        internal Binding(ThoughtInputKind kind, Thought parent) =>
            (mValue, Parent) = (new ThoughtValue { Kind = kind }, parent);

        public int CompareTo(Binding other)
        {
            var order = ((int)mValue.Kind).CompareTo((int)other.mValue.Kind);
            if (order != 0) return order;
            if (Parent != null) return Parent.CompareTo(other.Parent);
            order = mValue.Subject.CompareTo(other.mValue.Subject);
            if (order == 0) order = mValue.MemoryGeneration.CompareTo(other.mValue.MemoryGeneration);
            return order != 0 ? order : mValue.Key.CompareTo(other.mValue.Key);
        }

        internal ThoughtValue Read()
        {
            if (Parent == null) return mValue;
            return new ThoughtValue
            {
                Kind = mValue.Kind, Dependency = Parent.Ref, X = Parent.Progress.Result,
                Revision = mValue.Kind == ThoughtInputKind.Result ? Parent.Progress.ResultRev : Parent.Progress.ComputationRev
            };
        }
    }

    internal sealed class Thought : IComparable<Thought>
    {
        private readonly AgentState mOwner;
        private readonly SourceSpec mSpec;
        private readonly Binding[] mBindings;
        private readonly long mTargetGeneration;
        private readonly DecisionGroup mDecision;
        private ThoughtValue[] mStartedInputs;
        internal readonly List<int> Sources = new();
        internal readonly List<Thought> Successors = new();
        internal Progress Progress;
        internal ThoughtValue[] Basis = Array.Empty<ThoughtValue>();
        internal double Attention;
        internal ThoughtStage Stage => mSpec.Stage;
        internal int Definition => mSpec.Definition;
        internal ThoughtRef Ref => new() { Owner = mOwner.Agent, Slot = Progress.Slot, Generation = Progress.Generation };
        internal bool IsGroupDecision => mDecision != null;
        internal int Operation => mSpec.Operation;
        internal readonly ResolvedChange Change;
        internal bool Allowed => Operation == 0 || mSpec.Allowed && Change.Block == ChangeBlock.None;
        // 候选与专属效用同生共灭，复用其本次分配的代次。
        internal CandidateRef Candidate => Operation == 0 ? default : new CandidateRef
        {
            Owner = mOwner.Agent, Operation = Operation, Target = mSpec.Target,
            TargetGeneration = mTargetGeneration, Generation = Progress.Generation
        };
        internal bool Started => mStartedInputs != null;
        internal bool Finished => Progress.Status is ThoughtStatus.Cancelled or ThoughtStatus.Failed or ThoughtStatus.Succeeded;
        internal bool HasResult => Progress.ComputationRev != 0;

        internal Thought(AgentState owner, SourceSpec spec, Binding[] bindings, long targetGeneration = 0,
            ResolvedChange change = default) =>
            (mOwner, mSpec, mBindings, mTargetGeneration, Change) = (owner, spec, bindings, targetGeneration, change);

        // 组键固定问题身份，注意系数和操作筛选范围可以变化。
        internal Thought(AgentState owner, DecisionGroup decision)
            : this(owner, new SourceSpec { Stage = ThoughtStage.Decision }, Array.Empty<Binding>())
        {
            mDecision = decision;
            Attention = decision.Scope.Attention;
        }

        // 同时用于同一个体的键判等和稳定排序。不能用来源编号、分配到的槽号或本批数值破同分。
        public int CompareTo(Thought other)
        {
            if (ReferenceEquals(this, other)) return 0;
            int order = ((int)Stage).CompareTo((int)other.Stage);
            if (order == 0 && (IsGroupDecision || other.IsGroupDecision))
            {
                if (!IsGroupDecision) return 1;
                if (!other.IsGroupDecision) return -1;
                return mDecision.Scope.Group.CompareTo(other.mDecision.Scope.Group);
            }
            if (order == 0) order = Operation.CompareTo(other.Operation);
            if (order == 0) order = mSpec.Target.CompareTo(other.mSpec.Target);
            if (order == 0) order = mTargetGeneration.CompareTo(other.mTargetGeneration);
            if (order == 0) order = mSpec.Definition.CompareTo(other.mSpec.Definition);
            if (order == 0) order = mSpec.Parameter.CompareTo(other.mSpec.Parameter);
            if (order == 0) order = mSpec.Assumption.CompareTo(other.mSpec.Assumption);
            if (order == 0) order = mBindings.Length.CompareTo(other.mBindings.Length);
            for (int i = 0; i < mBindings.Length && order == 0; i++)
                order = mBindings[i].CompareTo(other.mBindings[i]);
            return order;
        }

        internal bool Retain(Thought previous)
        {
            // 同一操作键的目标改变、实例换代或组合拆开时，旧效用不参与新选择。
            if (Operation != 0 && !Change.SameAs(previous.Change)) return false;
            // 调用时先前阶段已经完成匹配。即使数值与修订相同，也不能沿用失效代次的直接输入。
            for (int i = 0; i < mBindings.Length; i++)
                if (mBindings[i].Parent != null &&
                    !mBindings[i].Parent.Ref.SameAs(previous.mBindings[i].Parent.Ref)) return false;
            Progress = previous.Progress;
            Basis = previous.Basis;
            ResetBatch();
            return true;
        }

        internal void ResetBatch()
        {
            Progress.Grant = ThoughtGrant.None;
            Progress.Status = ThoughtStatus.Idle;
            Progress.StartOrder = 0;
            Progress.FailureCode = 0;
        }

        internal bool HasInputs
        {
            get
            {
                if (IsGroupDecision) return mDecision.Current.Length != 0;
                foreach (var binding in mBindings)
                    if (!binding.Read().Available) return false;
                return true;
            }
        }

        internal bool Pending
        {
            get
            {
                if (!HasResult || Progress.Review) return true;
                if (IsGroupDecision) return mDecision.InputsChanged;
                for (int i = 0; i < mBindings.Length; i++)
                    if (mBindings[i].Read().Revision != Basis[i].Revision) return true;
                return false;
            }
        }

        internal ThoughtValue[] ReadInputs() => Array.ConvertAll(mBindings, binding => binding.Read());

        internal ThoughtWork Start(long batch, int index, object origin)
        {
            mStartedInputs = ReadInputs();
            Progress.StartOrder = mOwner.SpendPoint();
            var ticket = new ThoughtTicket
            {
                Origin = origin, Index = index, Batch = batch, Thought = Ref, Basis = mStartedInputs
            };
            return new ThoughtWork(ticket)
            {
                Change = new ActionChange(Change.Spec),
                Ref = Ref, Candidate = Candidate, Stage = Stage, Definition = mSpec.Definition, Parameter = mSpec.Parameter,
                Assumption = mSpec.Assumption, Inputs = Array.AsReadOnly((ThoughtValue[])mStartedInputs.Clone())
            };
        }

        internal bool MatchesInputs(ThoughtValue[] inputs)
        {
            if (inputs == null || inputs.Length != mStartedInputs.Length) return false;
            for (int i = 0; i < inputs.Length; i++)
            {
                ref readonly var input = ref inputs[i];
                ref readonly var started = ref mStartedInputs[i];
                if (input.Kind != started.Kind || input.Subject != started.Subject || input.Key != started.Key ||
                    input.MemoryGeneration != started.MemoryGeneration || !input.Dependency.SameAs(started.Dependency) ||
                    input.Revision != started.Revision || !input.X.Equals(started.X) || !input.Y.Equals(started.Y))
                    return false;
            }
            return true;
        }

        internal void Cancel() => Progress.Status = ThoughtStatus.Cancelled;

        internal void Fail(int code)
        {
            Progress.Status = ThoughtStatus.Failed;
            Progress.FailureCode = code;
        }

        internal void Complete(double value)
        {
            if (!HasResult || Progress.Result != value) Progress.ResultRev = checked(Progress.ResultRev + 1);
            Progress.ComputationRev = checked(Progress.ComputationRev + 1);
            Progress.LastSuccessBatch = mOwner.Batch;
            Progress.Result = value;
            Progress.Review = false;
            Progress.Status = ThoughtStatus.Succeeded;
            Basis = mStartedInputs;
        }

        internal ThoughtSnapshot Snapshot() => new()
        {
            Ref = Ref, Candidate = Candidate, Stage = Stage, Definition = mSpec.Definition, Parameter = mSpec.Parameter,
            Assumption = mSpec.Assumption, Attention = Attention, Sources = Sources.AsReadOnly(),
            Reliability = Progress.Reliability, Priority = Progress.Priority, Ready = Progress.Ready,
            StartOrder = Progress.StartOrder, LastSuccessBatch = Progress.LastSuccessBatch,
            Current = Array.AsReadOnly(ReadInputs()), Basis = Array.AsReadOnly(Basis), Result = Progress.Result,
            ComputationRev = Progress.ComputationRev, ResultRev = Progress.ResultRev, Pending = Pending,
            Grant = Progress.Grant, Status = Progress.Status, FailureCode = Progress.FailureCode
        };
    }
}
