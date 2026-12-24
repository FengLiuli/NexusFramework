using System;
using System.Collections.Generic;

namespace NexusFramework.AI
{
    public enum ThoughtStage { Consideration, Valuation, Utility, Decision }
    public enum ThoughtInputKind { Position, Result, Computation, Fact, Preference }
    public enum ThoughtGrant { None, Ready, Reserved }
    public enum ThoughtStatus { Idle, Waiting, Skipped, Cancelled, Failed, Succeeded }
    public enum ThoughtReceipt
    {
        Accepted, Closed, WrongBatch, WrongOwner, WrongSlot, WrongGeneration, WrongBasis,
        NotGranted, NotStarted, Finished, InvalidResult
    }

    [Serializable]
    public struct AgentRef
    {
        public long World;
        public int CarrierId;
        public long Lifetime;

        internal readonly bool SameAs(in AgentRef other) =>
            World == other.World && CarrierId == other.CarrierId && Lifetime == other.Lifetime;
    }

    [Serializable]
    public struct ThoughtRef
    {
        public AgentRef Owner;
        public int Slot;
        public long Generation;

        internal readonly bool SameAs(in ThoughtRef other) =>
            Slot == other.Slot && Generation == other.Generation && Owner.SameAs(other.Owner);
    }

    /// <summary>输入数组的顺序约定角色。结果输入通过本个体的需求来源找到上游项。</summary>
    [Serializable]
    public struct ThoughtInput
    {
        public ThoughtInputKind Kind;
        public int Key;
        public int Subject;

        public static ThoughtInput Position(int subject) =>
            new() { Kind = ThoughtInputKind.Position, Key = subject };

        public static ThoughtInput Fact(int subject, int key) =>
            new() { Kind = ThoughtInputKind.Fact, Subject = subject, Key = key };

        public static ThoughtInput Preference(int key) =>
            new() { Kind = ThoughtInputKind.Preference, Key = key };

        public static ThoughtInput Result(int source, bool trackComputation = false) =>
            new() { Kind = trackComputation ? ThoughtInputKind.Computation : ThoughtInputKind.Result, Key = source };

        internal bool ValidFor(ThoughtStage stage, int source)
        {
            if (Key <= 0 || Kind != ThoughtInputKind.Fact && Subject != 0) return false;
            return Kind switch
            {
                ThoughtInputKind.Position => stage == ThoughtStage.Consideration,
                ThoughtInputKind.Fact => stage == ThoughtStage.Consideration && Subject > 0,
                ThoughtInputKind.Preference => stage == ThoughtStage.Valuation,
                ThoughtInputKind.Result or ThoughtInputKind.Computation =>
                    stage != ThoughtStage.Consideration && Key != source,
                _ => false
            };
        }
    }

    [Serializable]
    public struct MemoryState
    {
        public int Subject;
        public long Generation;
        public long Revision;
        public double X, Y;
        public bool HasPosition => Revision != 0;
    }

    /// <summary>位置和事实提供对象与代次，事实和偏好提供 Key。标量读 Value，直接依赖另有 Dependency。</summary>
    [Serializable]
    public struct ThoughtValue
    {
        public ThoughtInputKind Kind;
        public int Subject;
        public int Key;
        public long MemoryGeneration;
        public ThoughtRef Dependency;
        public long Revision;
        public double X, Y;
        public bool Available => Revision != 0;
        public double Value => X;
    }

    public sealed class ThoughtSnapshot
    {
        internal ThoughtSnapshot() { }
        public ThoughtRef Ref { get; internal set; }
        public CandidateRef Candidate { get; internal set; }
        public ThoughtStage Stage { get; internal set; }
        public int Definition { get; internal set; }
        public int Parameter { get; internal set; }
        public int Assumption { get; internal set; }
        public double Attention { get; internal set; }
        public double Reliability { get; internal set; }
        public double Priority { get; internal set; }
        public bool Ready { get; internal set; }
        public IReadOnlyList<int> Sources { get; internal set; }
        public IReadOnlyList<ThoughtValue> Current { get; internal set; }
        public IReadOnlyList<ThoughtValue> Basis { get; internal set; }
        public bool HasResult => ComputationRev != 0;
        public double Result { get; internal set; }
        public long ComputationRev { get; internal set; }
        public long ResultRev { get; internal set; }
        public bool Pending { get; internal set; }
        public ThoughtGrant Grant { get; internal set; }
        public ThoughtStatus Status { get; internal set; }
        public bool Started => Status == ThoughtStatus.Succeeded || Status == ThoughtStatus.Failed;
        public int StartOrder { get; internal set; }
        public long LastSuccessBatch { get; internal set; }
        public int FailureCode { get; internal set; }
    }

    public sealed partial class AgentSnapshot
    {
        public AgentRef Agent { get; internal set; }
        public long Batch { get; internal set; }
        public double Budget { get; internal set; }
        public int Spent { get; internal set; }
        public double Balance { get; internal set; }
        public IReadOnlyList<MemoryState> Memories { get; internal set; }
        public IReadOnlyList<FactState> Facts { get; internal set; }
        public IReadOnlyList<PreferenceState> Preferences { get; internal set; }
        public IReadOnlyList<ActivityState> Activities { get; internal set; }
        public IReadOnlyList<IntentFeedback> Feedback { get; internal set; }
        public IReadOnlyList<ThoughtSnapshot> Thoughts { get; internal set; }
        public IReadOnlyList<CandidateSnapshot> Candidates { get; internal set; }
        public GlobalDecisionSnapshot Global { get; internal set; }
        public IReadOnlyList<DecisionGroupSnapshot> Groups { get; internal set; }

        public bool TryGetFact(int subject, int key, out FactState fact)
        {
            foreach (var item in Facts)
                if (item.Subject == subject && item.Key == key) { fact = item; return true; }
            fact = default;
            return false;
        }

        public bool TryGetPreference(int key, out PreferenceState preference)
        {
            foreach (var item in Preferences)
                if (item.Key == key) { preference = item; return true; }
            preference = default;
            return false;
        }

        public bool TryGetActivity(int behavior, out ActivityState activity)
        {
            foreach (var item in Activities)
                if (item.Ref.Behavior == behavior) { activity = item; return true; }
            activity = default;
            return false;
        }

        public bool TryGetFeedback(long sequence, out IntentFeedback feedback)
        {
            foreach (var item in Feedback)
                if (item.Intent.Sequence == sequence) { feedback = item; return true; }
            feedback = default;
            return false;
        }

        public bool TryGetGroup(int group, out DecisionGroupSnapshot decision)
        {
            foreach (var item in Groups)
                if (item.Group == group) { decision = item; return true; }
            decision = null;
            return false;
        }

        public bool TryGetCandidate(int operation, out CandidateSnapshot candidate)
        {
            foreach (var item in Candidates)
                if (item.Ref.Operation == operation) { candidate = item; return true; }
            candidate = null;
            return false;
        }

        public bool TryGetMemory(int subject, out MemoryState memory)
        {
            foreach (var item in Memories)
                if (item.Subject == subject) { memory = item; return true; }
            memory = default;
            return false;
        }

        public bool TryGetThought(int source, out ThoughtSnapshot thought)
        {
            foreach (var item in Thoughts)
                foreach (var id in item.Sources)
                    if (id == source) { thought = item; return true; }
            thought = null;
            return false;
        }
    }

    /// <summary>工作回传票据。字段和依据数组均为副本，回传时逐项复核。</summary>
    public struct ThoughtTicket
    {
        internal object Origin;
        internal int Index;
        public long Batch;
        public ThoughtRef Thought;
        public ThoughtValue[] Basis;
    }

    public sealed class ThoughtWork
    {
        private readonly ThoughtTicket mTicket;
        internal ThoughtWork(ThoughtTicket ticket) => mTicket = ticket;
        public ThoughtRef Ref { get; internal set; }
        public CandidateRef Candidate { get; internal set; }
        public ActionChange Change { get; internal set; }
        public ThoughtStage Stage { get; internal set; }
        public int Definition { get; internal set; }
        public int Parameter { get; internal set; }
        public int Assumption { get; internal set; }
        public IReadOnlyList<ThoughtValue> Inputs { get; internal set; }
        public ThoughtTicket Ticket
        {
            get
            {
                var copy = mTicket;
                copy.Basis = (ThoughtValue[])mTicket.Basis.Clone();
                return copy;
            }
        }
    }
}
