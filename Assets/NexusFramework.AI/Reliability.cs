using System;
using System.Collections.Generic;
using System.Threading;

namespace NexusFramework.AI
{
    /// <summary>按输入角色比较当前值与最近一次成功计算的依据。缺值或身份不一致时返回 0。</summary>
    public static class Reliability
    {
        public static double ByRevision(IReadOnlyList<ThoughtValue> current, IReadOnlyList<ThoughtValue> basis)
        {
            if (!Comparable(current, basis)) return 0;
            for (int i = 0; i < current.Count; i++)
                if (current[i].Revision != basis[i].Revision) return 0;
            return 1;
        }

        /// <summary>以各角色中最大的位移或标量绝对差计算，差值从零到 threshold 时可靠性从 1 线性降至 0。</summary>
        public static Func<IReadOnlyList<ThoughtValue>, IReadOnlyList<ThoughtValue>, double> ByDelta(double threshold)
        {
            ValidateThreshold(threshold);
            return (current, basis) => Math.Max(0, 1 - MaxDelta(current, basis) / threshold);
        }

        /// <summary>任一角色的差值达到 threshold 时返回 0，否则返回 1。</summary>
        public static Func<IReadOnlyList<ThoughtValue>, IReadOnlyList<ThoughtValue>, double> ByThreshold(double threshold)
        {
            ValidateThreshold(threshold);
            return (current, basis) => MaxDelta(current, basis) < threshold ? 1 : 0;
        }

        private static void ValidateThreshold(double threshold)
        {
            if (!AIService.Finite(threshold) || threshold <= 0)
                throw new ArgumentOutOfRangeException(nameof(threshold));
        }

        private static bool Comparable(IReadOnlyList<ThoughtValue> current, IReadOnlyList<ThoughtValue> basis)
        {
            if (current == null || basis == null || current.Count != basis.Count) return false;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i];
                var b = basis[i];
                if (!a.Available || !b.Available || a.Kind != b.Kind || a.Subject != b.Subject || a.Key != b.Key ||
                    a.MemoryGeneration != b.MemoryGeneration || !a.Dependency.Equals(b.Dependency)) return false;
            }
            return true;
        }

        private static double MaxDelta(IReadOnlyList<ThoughtValue> current, IReadOnlyList<ThoughtValue> basis)
        {
            if (!Comparable(current, basis)) return double.PositiveInfinity;
            double largest = 0;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i];
                var b = basis[i];
                double dx = Math.Abs(a.X - b.X);
                double dy = a.Kind == ThoughtInputKind.Position ? Math.Abs(a.Y - b.Y) : 0;
                double scale = Math.Max(dx, dy);
                if (!AIService.Finite(scale)) return double.PositiveInfinity;
                if (scale == 0) continue;
                // 归一化后再平方，避免有限的大坐标在中间计算时溢出。
                double ratio = Math.Min(dx, dy) / scale;
                largest = Math.Max(largest, scale * Math.Sqrt(1 + ratio * ratio));
            }
            return largest;
        }
    }

    public sealed partial class AIService
    {
        private readonly Dictionary<int, Func<IReadOnlyList<ThoughtValue>, IReadOnlyList<ThoughtValue>, double>>
            mReliability = new();
        private Func<double, double, double> mPriority;
        private bool mScoring;

        /// <summary>设置此服务上指定定义的可靠性检查。依次传入当前输入和上次成功依据，null 恢复默认。</summary>
        public bool SetReliability(int definition, Func<IReadOnlyList<ThoughtValue>, IReadOnlyList<ThoughtValue>, double> evaluate)
        {
            if (definition <= 0 || Thread.CurrentThread.ManagedThreadId != mThread || mScoring || !Active) return false;
            if (evaluate == null) mReliability.Remove(definition);
            else mReliability[definition] = evaluate;
            return true;
        }

        /// <summary>按注意系数和批首可靠性计算优先级。有限值越大越先分配，null 恢复默认。</summary>
        public bool SetPriority(Func<double, double, double> evaluate)
        {
            if (Thread.CurrentThread.ManagedThreadId != mThread || mScoring || !Active) return false;
            mPriority = evaluate;
            return true;
        }

        internal void Score(Thought item)
        {
            bool pending = item.Pending;
            if (pending) item.Progress.Status = ThoughtStatus.Waiting;
            item.Progress.Ready = pending && item.Allowed && item.HasInputs;
            mScoring = true;
            try
            {
                double reliability = GetReliability(item, pending);
                double standard = item.Attention * (1 - reliability);
                double priority = mPriority?.Invoke(item.Attention, reliability) ?? standard;
                item.Progress.Reliability = reliability;
                item.Progress.Priority = Finite(priority) ? priority : standard;
            }
            finally { mScoring = false; }
        }

        private double GetReliability(Thought item, bool pending)
        {
            if (!item.HasResult) return 0;
            if (!pending) return 1;
            if (item.IsGroupDecision || item.Progress.Review || !mReliability.TryGetValue(item.Definition, out var evaluate))
                return 0;

            // 自定义公式只能接触独立输入副本。评分不推进依据，不改变 Pending 或计算修订。
            var current = Array.AsReadOnly(item.ReadInputs());
            var basis = Array.AsReadOnly((ThoughtValue[])item.Basis.Clone());
            double value = evaluate(current, basis);
            return Finite(value) && value >= 0 && value <= 1 ? value : 0;
        }
    }
}
