using System.Collections.Generic;
using System.Linq;

namespace NexusFramework.AI
{
    internal sealed partial class AgentState
    {
        internal void Decide()
        {
            if (mGroups.Count == 0) return;

            // 只有成功写回的候选效用能改变批首可比集合或分数。尚无计算开始时不用遍历效用。
            bool refresh = mHeader.Spent > 0 && mUtilities.Values.Any(item => item.Progress.Status == ThoughtStatus.Succeeded);
            if (mGroups.Count == 1)
            {
                if (!mGroups.TryGetValue(0, out var group)) group = mGroups.Values.First();
                DecideSingle(group, refresh);
                return;
            }

            DecideMultiple(refresh);
        }

        private void DecideSingle(DecisionGroup group, bool refresh)
        {
            // 单组无需组间裁决。即使刚从多组切回，只有仍存活的这一组能保留原序号。
            var prior = group.Choice;
            long sequence = group.Scope.Support == IntentSupport.None ? 0 : group.Scope.LastIntentSequence;
            if (refresh) group.Refresh(mUtilities.Values);
            group.Decide(this);

            if (group.Decided)
            {
                if (group.Choice.Operation == 0) group.Resolve(ProposalStatus.Keep);
                else Accept(group, group.Choice.SameAs(prior) ? sequence : 0);
            }
            else if (group.Scope.Support == IntentSupport.Active && !group.ChoiceEligible)
                group.Scope.Support = IntentSupport.Suspended;

            for (int i = mIntents.Count - 1; i >= 0; i--)
            {
                var item = mIntents[i];
                var support = item.Sequence == group.Scope.LastIntentSequence ? group.Scope.Support : IntentSupport.None;
                if (!RetainIntent(item, support)) mIntents.RemoveAt(i);
            }
        }

        private void DecideMultiple(bool refresh)
        {
            // 键存在表示至少有一个存活组支持过该序号。值留给裁决后的支持情况，暂停的旧项也能沿用原号。
            var support = new Dictionary<long, IntentSupport>(mIntents.Count);
            List<DecisionGroup> proposals = null;
            foreach (var group in mGroups.Values)
            {
                if (group.Scope.Support != IntentSupport.None)
                    support[group.Scope.LastIntentSequence] = IntentSupport.None;
                if (refresh) group.Refresh(mUtilities.Values);
                group.Decide(this);
                if (!group.Decided) continue;
                if (group.Choice.Operation == 0) group.Resolve(ProposalStatus.Keep);
                else (proposals ??= new List<DecisionGroup>()).Add(group);
            }

            if (proposals == null && mIntents.Count == 0) return;
            if (proposals != null) Arbitrate(proposals, support);
            UpdateSupport(proposals, support);
            for (int i = mIntents.Count - 1; i >= 0; i--)
            {
                var item = mIntents[i];
                support.TryGetValue(item.Sequence, out var state);
                if (!RetainIntent(item, state)) mIntents.RemoveAt(i);
            }
        }

        // 只有本批实际选中的改变需要排序。列表前缀保存已采纳项，受阻项不能阻挡后面的组。
        private void Arbitrate(List<DecisionGroup> proposals, Dictionary<long, IntentSupport> previous)
        {
            if (proposals.Count > 1)
                proposals.Sort((a, b) =>
                {
                    int order = a.Scope.Order.CompareTo(b.Scope.Order);
                    return order != 0 ? order : a.Scope.Group.CompareTo(b.Scope.Group);
                });

            int priorCount = previous.Count == 0 ? 0 : mIntents.Count;
            int accepted = 0;
            for (int i = 0; i < proposals.Count; i++)
            {
                var group = proposals[i];
                var choice = group.Choice;
                DecisionGroup related = null;
                for (int j = 0; j < accepted; j++)
                {
                    var other = proposals[j];
                    if (!other.Choice.SameAs(choice) && !Conflicts(other.Choice.Operation, choice.Operation)) continue;
                    related = other;
                    break;
                }
                if (related != null)
                {
                    group.Resolve(related.Choice.SameAs(choice) ? ProposalStatus.Duplicate : ProposalStatus.Blocked, related);
                    continue;
                }

                long original = 0;
                for (int j = 0; j < priorCount; j++)
                {
                    var item = mIntents[j];
                    if (!item.Candidate.SameAs(choice) || !previous.ContainsKey(item.Sequence)) continue;
                    original = item.Sequence;
                    break;
                }
                Accept(group, original);
                proposals[accepted++] = group;
            }
            proposals.RemoveRange(accepted, proposals.Count - accepted);
        }

        private void Accept(DecisionGroup group, long original)
        {
            group.Resolve(ProposalStatus.Accepted);
            if (original != 0)
            {
                group.Scope.LastIntentSequence = original;
                return;
            }
            group.Scope.LastIntentSequence = checked(++mHeader.LastIntentSequence);
            mIntents.Add(new IntentState
            {
                Origin = new IntentOrigin
                {
                    Sequence = group.Scope.LastIntentSequence, Group = group.Scope.Group,
                    Candidate = group.Choice, Decision = group.Item.Ref, Batch = mHeader.Batch,
                    ComputationRev = group.Item.Progress.ComputationRev, ResultRev = group.Item.Progress.ResultRev
                },
                Details = new IntentDetails { Change = mUtilities[group.Choice.Operation].Change.Spec }
            });
        }

        private void UpdateSupport(List<DecisionGroup> accepted, Dictionary<long, IntentSupport> support)
        {
            // 没有新采纳项且冲突声明未增加时，活跃操作只会减少，不会形成新的互斥对。
            bool checkConflicts = mConflicts.Count != 0 && (accepted != null || ConflictEdits.Count != 0);
            HashSet<int> activeOperations = null;
            foreach (var group in mGroups.Values)
            {
                if (group.Scope.Support == IntentSupport.None) continue;
                var operation = group.Choice.Operation;
                if (!group.Decided)
                {
                    // 新获采纳的改变优先于未复核的旧意图。恢复资格后仍需真正重选。
                    if (accepted != null)
                        foreach (var change in accepted)
                        {
                            if (!Conflicts(change.Choice.Operation, operation)) continue;
                            group.Scope.Blocker = change.Choice;
                            group.Scope.Support = IntentSupport.None;
                            break;
                        }
                    if (group.Scope.Support == IntentSupport.Active && !group.ChoiceEligible)
                        group.Scope.Support = IntentSupport.Suspended;
                }
                if (group.Scope.Support == IntentSupport.None) continue;
                if (!checkConflicts) MergeSupport(group, support);
                else if (group.Scope.Support == IntentSupport.Active)
                    (activeOperations ??= new HashSet<int>()).Add(operation);
            }
            if (!checkConflicts) return;

            // 新约束可能使两个旧改变互斥。先找出全部冲突，再同时暂停。
            HashSet<int> suspend = null;
            if (activeOperations != null && activeOperations.Count > 1)
                foreach (var pair in mConflicts)
                    if (activeOperations.Contains(pair.First) && activeOperations.Contains(pair.Second))
                    {
                        (suspend ??= new HashSet<int>()).Add(pair.First);
                        suspend.Add(pair.Second);
                    }

            foreach (var group in mGroups.Values)
            {
                if (group.Scope.Support == IntentSupport.None) continue;
                if (suspend?.Contains(group.Choice.Operation) == true) group.Scope.Support = IntentSupport.Suspended;
                MergeSupport(group, support);
            }
        }

        // 同一意图有多个支持方时，任一方仍有效就可以读取。
        private static void MergeSupport(DecisionGroup group, Dictionary<long, IntentSupport> support)
        {
            long sequence = group.Scope.LastIntentSequence;
            if (group.Scope.Support == IntentSupport.Active ||
                !support.TryGetValue(sequence, out var current) || current == IntentSupport.None)
                support[sequence] = group.Scope.Support;
        }

        private bool RetainIntent(IntentState item, IntentSupport support)
        {
            // 复核可能立即改选。仍给本批刚接纳的结果一次发布机会，供调用方核对。
            if (support == IntentSupport.None && item.Details.FeedbackBatch != mHeader.Batch) return false;
            item.Details.Active = support == IntentSupport.Active;
            if (item.Details.EndReported && !CanFinishReport(item)) item.Details.EndReported = false;
            return true;
        }
    }
}
