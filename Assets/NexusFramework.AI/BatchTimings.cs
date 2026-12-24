using System.Diagnostics;
using System.Threading;

namespace NexusFramework.AI
{
    /// <summary>最近完成收集的 AI 批次。单位为 Stopwatch 计数，阶段内包含宿主计算及其同步。</summary>
    public readonly struct BatchTimings
    {
        public long Batch { get; }
        public long MaintenanceTicks { get; }
        public long AllocationTicks { get; }
        public long ConsiderationTicks { get; }
        public long ValuationTicks { get; }
        public long UtilityTicks { get; }
        public long DecisionTicks { get; }
        public long CollectionTicks { get; }

        internal BatchTimings(long batch, long maintenance, long allocation, long[] stages, long collection)
        {
            Batch = batch;
            MaintenanceTicks = maintenance;
            AllocationTicks = allocation;
            ConsiderationTicks = stages[(int)ThoughtStage.Consideration];
            ValuationTicks = stages[(int)ThoughtStage.Valuation];
            UtilityTicks = stages[(int)ThoughtStage.Utility];
            DecisionTicks = stages[(int)ThoughtStage.Decision];
            CollectionTicks = collection;
        }
    }

    internal sealed class BatchTimer
    {
        private readonly long mBatch;
        private readonly long[] mStages = new long[4];
        private readonly long mPrepareStart = Stopwatch.GetTimestamp();
        private long mStart, mMaintenance, mAllocation;

        internal BatchTimer(long batch) => mBatch = batch;

        internal void BeginSection() => mStart = Stopwatch.GetTimestamp();
        internal void EndAllocation() => mAllocation += Stopwatch.GetTimestamp() - mStart;
        internal void EndPrepare() => mMaintenance = Stopwatch.GetTimestamp() - mPrepareStart - mAllocation;
        internal void EndStage(ThoughtStage stage) => mStages[(int)stage] = Stopwatch.GetTimestamp() - mStart;
        internal BatchTimings EndCollection() =>
            new(mBatch, mMaintenance, mAllocation, mStages, Stopwatch.GetTimestamp() - mStart);
    }

    public sealed partial class AIService
    {
        private bool mTimingEnabled;
        private long mTimingAfter;
        private BatchTimings mTimings;

        /// <summary>默认关闭。开启后从下次准备批次起计时，关闭时立即清除上一次取样。</summary>
        public bool SetTimingEnabled(bool enabled)
        {
            if (Thread.CurrentThread.ManagedThreadId != mThread || mScoring || !Active) return false;
            if (enabled == mTimingEnabled) return true;
            mTimingEnabled = enabled;
            mTimingAfter = mBatch;
            mTimings = default;
            return true;
        }

        /// <summary>只用于测量。收集完成不代表后续 ECS 投影和开帧发布已经成功。</summary>
        public bool TryGetTimings(out BatchTimings timings)
        {
            timings = default;
            if (Thread.CurrentThread.ManagedThreadId != mThread || !mTimingEnabled || mTimings.Batch == 0)
                return false;
            timings = mTimings;
            return true;
        }

        internal void RecordTimings(BatchTimings timings)
        {
            if (mTimingEnabled && timings.Batch > mTimingAfter) mTimings = timings;
        }
    }
}
