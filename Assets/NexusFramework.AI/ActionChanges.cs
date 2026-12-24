using System;

namespace NexusFramework.AI
{
    public enum ChangeKind { None, Start, Adjust, Interrupt }
    public enum ChangeBlock { None, MissingActivity, NotInterruptible, ReleaseRequired, MultipleConflicts }

    /// <summary>Argument 是项目业务参数。Start 的 Release 只能由框架依据当前冲突和许可生成。</summary>
    public readonly struct ActionChange
    {
        internal ChangeSpec Spec { get; }
        public ChangeKind Kind => Spec.Kind;
        public int Behavior => Spec.Behavior;
        public int Argument => Spec.Argument;
        public ActivityRef Activity => Kind == ChangeKind.Start ? default : Spec.Binding;
        public ActivityRef Release => Kind == ChangeKind.Start ? Spec.Binding : default;
        public bool IsCombined => Release.Generation != 0;

        internal ActionChange(ChangeSpec spec) => Spec = spec;

        public static ActionChange Start(int behavior, int argument = 0) =>
            new(new ChangeSpec { Kind = ChangeKind.Start, Behavior = behavior, Argument = argument });

        public static ActionChange Adjust(ActivityRef activity, int argument = 0) =>
            new(new ChangeSpec
            {
                Kind = ChangeKind.Adjust, Behavior = activity.Behavior, Argument = argument, Binding = activity
            });

        public static ActionChange Interrupt(ActivityRef activity) =>
            new(new ChangeSpec { Kind = ChangeKind.Interrupt, Behavior = activity.Behavior, Binding = activity });
    }

    [Serializable]
    internal struct ChangeSpec
    {
        public ChangeKind Kind;
        public int Behavior, Argument;
        public ActivityRef Binding;
    }

    internal readonly struct ResolvedChange
    {
        internal readonly ChangeSpec Spec;
        internal readonly ChangeBlock Block;
        internal readonly ActivityRef BlockingActivity;

        internal ResolvedChange(ChangeSpec spec, ChangeBlock block = ChangeBlock.None, ActivityRef blocking = default) =>
            (Spec, Block, BlockingActivity) = (spec, block, blocking);

        internal bool SameAs(in ResolvedChange other) =>
            Block == other.Block && Spec.Kind == other.Spec.Kind && Spec.Behavior == other.Spec.Behavior &&
            Spec.Argument == other.Spec.Argument && Spec.Binding.SameAs(other.Spec.Binding) &&
            BlockingActivity.SameAs(other.BlockingActivity);
    }

    internal sealed partial class AgentState
    {
        private ResolvedChange ResolveChange(SourceSpec source)
        {
            var spec = source.Change;
            if (spec.Kind != ChangeKind.Start)
            {
                if (!HasActivity(spec.Binding))
                    return new ResolvedChange(spec, ChangeBlock.MissingActivity, spec.Binding);
                if (spec.Kind == ChangeKind.Interrupt && !mActivities[spec.Behavior].Interruptible)
                    return new ResolvedChange(spec, ChangeBlock.NotInterruptible, spec.Binding);
                return new ResolvedChange(spec);
            }

            // 只允许解除一个直接冲突。先数清冲突，再核对能力和本次实例的放弃许可。
            if (mActivityRules.Count == 0 || mActivities.Count == 0) return new ResolvedChange(spec);
            var conflict = default(ActivityState);
            bool permitted = false;
            foreach (var rule in mActivityRules.Values)
            {
                if (rule.Operation != source.Operation || !rule.Conflict ||
                    !mActivities.TryGetValue(rule.Behavior, out var activity)) continue;
                if (conflict.Ref.Generation != 0)
                    return new ResolvedChange(spec, ChangeBlock.MultipleConflicts, conflict.Ref);
                conflict = activity;
                permitted = rule.PermittedGeneration == activity.Ref.Generation;
            }
            if (conflict.Ref.Generation == 0) return new ResolvedChange(spec);
            if (!conflict.Interruptible)
                return new ResolvedChange(spec, ChangeBlock.NotInterruptible, conflict.Ref);
            if (!permitted)
                return new ResolvedChange(spec, ChangeBlock.ReleaseRequired, conflict.Ref);
            spec.Binding = conflict.Ref;
            return new ResolvedChange(spec);
        }
    }
}
