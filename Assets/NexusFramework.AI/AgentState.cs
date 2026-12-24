using System;
using System.Collections.Generic;

namespace NexusFramework.AI
{
    // 一次批次或一次快照读取的临时工作区，不在 Service 中缓存。
    internal sealed partial class AgentState
    {
        internal readonly SortedDictionary<int, MemoryState> Memories = new();
        internal readonly SortedDictionary<int, Demand> Demands = new();
        internal readonly HashSet<int> Reviews = new();
        internal SortedSet<Thought> Thoughts { get; private set; } = new();
        internal AgentRef Agent => mHeader.Agent;
        internal long Batch => mHeader.Batch;
        internal double Balance { get => mHeader.Balance; set => mHeader.Balance = value; }

        internal int SpendPoint()
        {
            Balance -= 1;
            return ++mHeader.Spent;
        }

        private long NextGeneration() => checked(++mHeader.Generation);

        internal void Remember(int subject)
        {
            if (!Memories.ContainsKey(subject))
                Memories.Add(subject, new MemoryState { Subject = subject, Generation = NextGeneration() });
        }

        internal void Report(int subject, double x, double y)
        {
            Remember(subject);
            var memory = Memories[subject];
            memory.X = x;
            memory.Y = y;
            memory.Revision = checked(memory.Revision + 1);
            Memories[subject] = memory;
        }

        internal void Begin(long batch, AIService service, BatchTimer timer, bool rebind)
        {
            mHeader.Batch = batch;
            mHeader.Budget = Balance;
            mHeader.Spent = 0;
            // 从本批缓冲还原时已绑定原始值和依赖。仅余额变化时直接沿用，仍逐批检查阻挡和计算机会。
            if (rebind) Rebind();
            else
                foreach (var item in Thoughts) item.ResetBatch();
            ReviewBlockers();
            timer?.BeginSection();
            int readyCount = 0;
            foreach (var item in Thoughts)
            {
                service.Score(item);
                if (item.Progress.Ready) readyCount++;
            }
            Allocate(readyCount);
            timer?.EndAllocation();
        }

        private void Rebind()
        {
            var previous = Thoughts;
            ApplyGroupEdits();
            var bySource = BindDemands();
            var occupied = new HashSet<int>();
            foreach (var thought in Thoughts)
                if (previous.TryGetValue(thought, out var old) && thought.Retain(old))
                    occupied.Add(thought.Progress.Slot);

            // 先保留所有仍存活的问题，再按稳定键重用最小空槽。回收过的槽绝不沿用其旧代。
            int slot = 1;
            foreach (var thought in Thoughts)
            {
                if (thought.Progress.Slot != 0) continue;
                while (occupied.Contains(slot)) slot++;
                thought.Progress.Slot = slot++;
                thought.Progress.Generation = NextGeneration();
            }
            foreach (var source in Reviews)
                if (bySource.TryGetValue(source, out var thought)) thought.Progress.Review = true;
            foreach (var operation in CandidateReviews)
                if (mUtilities.TryGetValue(operation, out var utility)) utility.Progress.Review = true;
            ApplyReports();
            PrepareDecisions();
        }

        private Dictionary<int, Thought> BindDemands()
        {
            Thoughts = new SortedSet<Thought>();
            var bySource = new Dictionary<int, Thought>();
            // 按最终声明一次解析，缺少记忆对象或直接上游时，保留声明，撤下不再有效的问题。
            for (var stage = ThoughtStage.Consideration; stage <= ThoughtStage.Decision; stage++)
            {
                foreach (var demand in Demands.Values)
                {
                    var spec = demand.Spec;
                    if (spec.Stage != stage || !TryBind(demand, bySource, out var bindings)) continue;
                    var key = new Thought(this, spec, bindings);
                    if (!Thoughts.TryGetValue(key, out var item))
                    {
                        item = key;
                        Thoughts.Add(item);
                        foreach (var binding in bindings) binding.Parent?.Successors.Add(item);
                    }
                    item.Sources.Add(spec.Source);
                    item.Attention = Math.Max(item.Attention, spec.Attention);
                    bySource.Add(spec.Source, item);
                }
            }
            BindCandidates(bySource);
            return bySource;
        }

        private bool TryBind(Demand demand, Dictionary<int, Thought> bySource, out Binding[] bindings)
        {
            bindings = new Binding[demand.Inputs.Length];
            for (int i = 0; i < bindings.Length; i++)
            {
                var input = demand.Inputs[i];
                if (input.Kind is ThoughtInputKind.Result or ThoughtInputKind.Computation)
                {
                    if (!bySource.TryGetValue(input.Key, out var parent) || parent.Stage >= demand.Spec.Stage)
                        return false;
                    bindings[i] = new Binding(input.Kind, parent);
                }
                else if (!TryBindRaw(input, out bindings[i])) return false;
            }
            return true;
        }

        private static readonly Comparer<Thought> Priority = Comparer<Thought>.Create(static (a, b) =>
        {
            int order = b.Progress.Priority.CompareTo(a.Progress.Priority);
            return order != 0 ? order : a.CompareTo(b);
        });

        private void Allocate(int readyCount)
        {
            int remaining = (int)Math.Min(Thoughts.Count, Math.Floor(Balance));
            if (remaining == 0 || readyCount == 0) return;

            // 只有一类项需要竞争。就绪项全部获配后，余量才用于预留。
            bool allFit = remaining == Thoughts.Count;
            var grant = readyCount > remaining ? ThoughtGrant.Ready : ThoughtGrant.Reserved;
            Thought best = null;
            SortedSet<Thought> others = null;
            if (grant == ThoughtGrant.Ready)
            {
                foreach (var item in Thoughts)
                    if (item.Progress.Ready) Offer(item);
            }
            else
            {
                remaining -= readyCount;
                foreach (var item in Thoughts)
                {
                    if (item.Progress.Ready) item.Progress.Grant = ThoughtGrant.Ready;
                    if (remaining > 0 && item.Progress.Grant != ThoughtGrant.None) AddSuccessors(item);
                }
            }

            while (best != null)
            {
                var next = best;
                next.Progress.Grant = grant;
                if (--remaining == 0) return;
                best = others?.Count > 0 ? others.Min : null;
                if (best != null) others.Remove(best);
                if (grant == ThoughtGrant.Reserved) AddSuccessors(next);
            }

            void AddSuccessors(Thought item)
            {
                foreach (var child in item.Successors)
                {
                    if (child.Progress.Ready || child.Progress.Grant != ThoughtGrant.None ||
                        !child.Allowed || !child.HasResult || !child.HasInputs) continue;
                    // Thoughts 按阶段升序，依赖严格指向更早阶段。全额时可直接标记，轮到后继时继续扩展。
                    if (allFit) child.Progress.Grant = ThoughtGrant.Reserved;
                    else Offer(child);
                }
            }

            void Offer(Thought item)
            {
                if (best == null)
                {
                    best = item;
                    return;
                }
                int order = Priority.Compare(item, best);
                if (order == 0) return;
                if (order < 0) (best, item) = (item, best);
                if (remaining == 1) return;

                // 已排在剩余名额之外的项不会再入选。共享后继重复到达时不能挤掉另一项。
                others ??= new SortedSet<Thought>(Priority);
                var worst = others.Count == remaining - 1 ? others.Max : null;
                if (worst != null && Priority.Compare(item, worst) >= 0) return;
                if (others.Add(item) && worst != null) others.Remove(worst);
            }
        }
    }
}
