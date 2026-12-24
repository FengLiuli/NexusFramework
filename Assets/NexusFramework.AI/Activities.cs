using System;
using System.Collections.Generic;

namespace NexusFramework.AI
{
    [Serializable]
    public struct ActivityRef
    {
        public AgentRef Owner;
        public int Behavior;
        public long Instance, Generation;

        internal readonly bool SameAs(in ActivityRef other) =>
            Behavior == other.Behavior && Instance == other.Instance && Generation == other.Generation &&
            Owner.SameAs(other.Owner);
    }

    [Serializable]
    public struct ActivityState
    {
        public ActivityRef Ref;
        public bool Interruptible;
        public long Revision;
    }

    public sealed partial class AIService
    {
        /// <summary>一个行为键同时只记录一个已知实例。替换时先用完整引用结束旧代。</summary>
        public bool ReportActivity(AgentRef agent, int behavior, long instance, bool interruptible = false)
        {
            if (behavior <= 0 || instance <= 0) return false;
            bool startNew = false;
            return Enqueue(agent, state =>
            {
                // 对已发布旧实例的重复报告不能在上一批结束它之后重新创建它。
                if (startNew) state.ReportActivity(behavior, instance, interruptible);
            }, (data, pending) =>
            {
                if (pending.Starts.TryGetValue(behavior, out var start))
                    return start.Instance == instance && start.Interruptible == interruptible;
                foreach (var current in data.Activities)
                    if (current.Ref.Behavior == behavior && !pending.Ends.Contains(current.Ref))
                        return current.Ref.Instance == instance && current.Interruptible == interruptible;
                pending.Starts.Add(behavior, (instance, interruptible));
                startNew = true;
                return true;
            });
        }

        public bool SetInterruptible(AgentRef agent, ActivityRef activity, bool interruptible) =>
            Enqueue(agent, state => state.SetInterruptible(activity, interruptible),
                (data, pending) => pending.IsCurrent(data, activity));

        public bool EndActivity(AgentRef agent, ActivityRef activity) =>
            Enqueue(agent, state => state.EndActivity(activity),
                (data, pending) => pending.IsCurrent(data, activity) && pending.Ends.Add(activity));

        /// <summary>声明开始操作与当前或将来获知的该行为冲突。解除许可另按实例声明。</summary>
        public bool SetActivityConflict(AgentRef agent, int operation, int behavior, bool conflict = true) =>
            CanReferenceOperation(agent, operation) && behavior > 0 &&
            Enqueue(agent, state => state.SetActivityConflict(operation, behavior, conflict));

        public bool SetReleaseAllowed(AgentRef agent, int operation, ActivityRef activity, bool allowed = true) =>
            CanReferenceOperation(agent, operation) && Enqueue(agent, state => state.SetRelease(operation, activity, allowed),
                (data, pending) => pending.IsCurrent(data, activity));
    }

    [Serializable]
    internal struct ActivityRule
    {
        public int Operation, Behavior;
        public bool Conflict;
        public long PermittedGeneration;
    }

    internal sealed partial class AgentState
    {
        private readonly SortedDictionary<int, ActivityState> mActivities = new();
        private readonly SortedDictionary<(int Operation, int Behavior), ActivityRule> mActivityRules = new();

        internal bool HasActivity(ActivityRef activity) =>
            mActivities.TryGetValue(activity.Behavior, out var current) && current.Ref.Equals(activity);

        internal void ReportActivity(int behavior, long instance, bool interruptible)
        {
            if (mActivities.ContainsKey(behavior)) return;
            mActivities.Add(behavior, new ActivityState
            {
                Ref = new ActivityRef
                {
                    Owner = Agent, Behavior = behavior, Instance = instance, Generation = NextGeneration()
                },
                Revision = 1, Interruptible = interruptible
            });
            foreach (var intent in mIntents)
                if (intent.Details.Change.Binding.Behavior == behavior) intent.Details.EndReported = false;
        }

        internal void SetInterruptible(ActivityRef activity, bool interruptible)
        {
            if (!HasActivity(activity)) return;
            var state = mActivities[activity.Behavior];
            if (state.Interruptible == interruptible) return;
            state.Interruptible = interruptible;
            state.Revision = checked(state.Revision + 1);
            mActivities[activity.Behavior] = state;
        }

        internal void EndActivity(ActivityRef activity)
        {
            if (!HasActivity(activity)) return;
            mActivities.Remove(activity.Behavior);
            // 新一代即使重用同一业务编号，也必须重新取得解除许可。
            foreach (var rule in new List<ActivityRule>(mActivityRules.Values))
                if (rule.PermittedGeneration == activity.Generation)
                {
                    var cleared = rule;
                    cleared.PermittedGeneration = 0;
                    SaveRule(cleared);
                }
            foreach (var intent in mIntents)
                if (intent.Active && intent.Details.Change.Binding.Equals(activity)) intent.Details.EndReported = true;
        }

        internal void SetActivityConflict(int operation, int behavior, bool conflict)
        {
            if (!HasOperationKey(operation)) return;
            mActivityRules.TryGetValue((operation, behavior), out var rule);
            rule.Operation = operation;
            rule.Behavior = behavior;
            rule.Conflict = conflict;
            SaveRule(rule);
        }

        internal void SetRelease(int operation, ActivityRef activity, bool allowed)
        {
            if (!HasOperationKey(operation) || !HasActivity(activity)) return;
            mActivityRules.TryGetValue((operation, activity.Behavior), out var rule);
            rule.Operation = operation;
            rule.Behavior = activity.Behavior;
            rule.PermittedGeneration = allowed ? activity.Generation : 0;
            SaveRule(rule);
        }

        private void SaveRule(ActivityRule rule)
        {
            var key = (rule.Operation, rule.Behavior);
            if (rule.Conflict || rule.PermittedGeneration != 0) mActivityRules[key] = rule;
            else mActivityRules.Remove(key);
        }
    }
}
