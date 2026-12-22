using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using NexusFramework.DataCarrier;
using Unity.Entities;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.ECS
{
    public sealed partial class ECSRuntimeService
    {
        private enum FrameStage { Dormant, Open, Executing, Between, Dispatching, Faulted, Closed }

        private static readonly ConditionalWeakTable<CarrierPendingReference, ReferenceScope> sReferences = new();
        private readonly Guid mInstance = Guid.NewGuid();
        private FrameStage mStage;
        private long mFrame = 1;
        private long mSequence;
        private bool mCopying;
        private CarrierSnapshot mPublished = CarrierSnapshot.Empty;
        private CarrierSnapshot mCandidate;
        private List<SnapshotEvent> mEvents;
        private List<Submission> mCollected = new();
        private List<Submission> mSealed;

        private ECSCarrierService Carriers => (ECSCarrierService)Architecture.GetService<ICarrierService>();
        private ECSTagService Tags => (ECSTagService)Architecture.GetService<ITagService>();

        internal CarrierSnapshot Published
        {
            get { CheckOwnerThread(); return mPublished; }
        }

        private void CheckOwnerThread()
        {
            if (mOwnerThread != 0 && Thread.CurrentThread.ManagedThreadId != mOwnerThread)
                throw new InvalidOperationException("The ECS runtime is accessible only on its owner thread.");
        }

        public bool TryBeginFrame()
        {
            CheckOwnerThread();
            if (!CanAccess || mCopying || IsLifecycleTransitioning || Architecture.State != ArchitectureState.Initialized ||
                mStage is not (FrameStage.Dormant or FrameStage.Between)) return false;

            FreezeSystems();
            if (mCandidate != null) RunNotification(PublishCandidate);

            if (mStage is FrameStage.Closed or FrameStage.Faulted || ClosingRequested ||
                Architecture.State != ArchitectureState.Initialized) return false;
            mStage = FrameStage.Open;
            return true;
        }

        private void PublishCandidate()
        {
            mStage = FrameStage.Dispatching;
            mPublished = mCandidate;
            mCandidate = null;
            var delivered = mSealed;
            mSealed = null;
            foreach (var submission in delivered) submission.Completion.Complete(submission.Results);
            foreach (var evt in mEvents) Dispatch(evt);
            mEvents = null;
            try { mExtension?.Publish(); }
            catch (Exception error)
            {
                // 已发布的快照和回执不回滚；未发布工作不得留在无法推进的帧里。
                if (!ClosingRequested) FailPublication(error);
                throw;
            }
            if (!ClosingRequested)
                try { ReleaseRetiredIds(); }
                catch (Exception error) { FailPublication(error); }
            if (mStage != FrameStage.Faulted) mStage = FrameStage.Between;
        }

        public void EndFrame() => EndFrame(0f);

        public void EndFrame(float elapsedSeconds)
        {
            CheckOwnerThread();
            if (elapsedSeconds < 0f || float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds))
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            if (!CanAccess || mCopying || mStage != FrameStage.Open || Architecture.State != ArchitectureState.Initialized)
                throw new InvalidOperationException("There is no open ECS frame to end.");

            RunExecution(() =>
            {
                mStage = FrameStage.Executing;
                mSealed = mCollected;
                mCollected = new List<Submission>();
                var frame = mFrame++;
                try
                {
                    var dirty = Execute(mSealed);
                    if (!ClosingRequested) mExtension?.Advance(elapsedSeconds, dirty);
                    if (!ClosingRequested) RunSystems(elapsedSeconds, dirty);
                    if (!ClosingRequested) RuntimeProjection(frame, dirty);
                    mStage = FrameStage.Between;
                }
                catch (Exception error)
                {
                    RunNotification(() => FailPublication(error));
                }
            });
        }

        private void RuntimeProjection(long frame, HashSet<int> dirty)
        {
            RunAttributePhase(() =>
            {
                var changed = new Dictionary<int, SnapshotRow>();
                foreach (var id in dirty)
                {
                    var row = Carriers.CaptureRow(id, Tags);
                    if (ClosingRequested) return false;
                    changed.Add(id, row);
                }
                mEvents = new List<SnapshotEvent>();
                mCandidate = mPublished.Apply(frame, changed, mEvents);
                return true;
            });
        }

        private bool CanSubmit() => CanAccess && !mCopying && Architecture.State == ArchitectureState.Initialized &&
            mStage is FrameStage.Open or FrameStage.Between or FrameStage.Dispatching;

        internal CarrierBatchResult Submit(IReadOnlyList<CarrierOperation> operations)
        {
            CheckOwnerThread();
            if (operations == null || !CanSubmit()) return CarrierBatchResult.Rejected;
            return RunExecution(() =>
            {
                var carrier = Carriers;
                var root = mPublished;
                Operation[] input;
                mCopying = true;
                try
                {
                    input = new Operation[operations.Count];
                    for (var i = 0; i < input.Length; i++)
                    {
                        var operation = operations[i];
                        if (operation != null && !carrier.Supports(operation.Kind)) return CarrierBatchResult.Rejected;
                        input[i] = new Operation(operation, root);
                    }
                }
                finally { mCopying = false; }
                if (!CanSubmit()) return CarrierBatchResult.Rejected;

                return QueueSubmission(input);
            });
        }

        internal CarrierBatchResult SubmitReferences(ECSCarrierService.ReferenceBinding[] bindings)
        {
            CheckOwnerThread();
            if (!CanSubmit()) return CarrierBatchResult.Rejected;
            return QueueSubmission(new[] { new Operation(bindings) });
        }

        private CarrierBatchResult QueueSubmission(Operation[] input)
        {
            var scope = new ReferenceScope(mInstance, mFrame);
            foreach (var op in input) op.RegisterReferences(scope);
            var result = CarrierBatchResult.Queued(mInstance, mFrame, ++mSequence, input.Length, out var completion);
            mCollected.Add(new Submission(input, completion));
            return result;
        }

        private void Dispatch(SnapshotEvent evt)
        {
            switch (evt.Kind)
            {
                case SnapshotEventKind.Destroyed:
                    PublishFrameEvent(new CarrierDestroyedEvent { Carrier = evt.CarrierId });
                    break;
                case SnapshotEventKind.TagAdded:
                    PublishFrameEvent(new CarrierTagAddedEvent { Carrier = evt.CarrierId, Key = evt.Key });
                    break;
                case SnapshotEventKind.TagRemoved:
                    PublishFrameEvent(new CarrierTagRemovedEvent { Carrier = evt.CarrierId, Key = evt.Key });
                    break;
            }
        }

        private void FailPublication(Exception error)
        {
            mStage = FrameStage.Faulted;
            mCandidate = null;
            mEvents = null;
            CompleteUnpublished(Status.PublicationFailed, error);
        }

        private void CompleteUnpublished(Status sealedStatus, Exception error = null)
        {
            var sealedWork = mSealed;
            var collected = mCollected;
            mSealed = null;
            mCollected = new List<Submission>();
            if (sealedWork != null) Cancel(sealedWork, sealedStatus, error);
            Cancel(collected, Status.Cancelled, null);
        }

        private static void Cancel(List<Submission> submissions, Status status, Exception error)
        {
            foreach (var submission in submissions)
            {
                Array.Fill(submission.Results, new CarrierOperationResult(status));
                submission.Completion.Complete(submission.Results, error);
            }
        }

        private sealed class Submission
        {
            internal readonly Operation[] Operations;
            internal readonly CarrierOperationResult[] Results;
            internal readonly CarrierBatchCompletion Completion;

            internal Submission(Operation[] operations, CarrierBatchCompletion completion)
            {
                Operations = operations;
                Results = new CarrierOperationResult[operations.Length];
                Completion = completion;
                for (var i = 0; i < operations.Length; i++)
                    operations[i].AssignResult(Results, i);
            }
        }

        private sealed class ReferenceScope
        {
            internal readonly Guid Instance;
            internal readonly long Frame;
            internal ReferenceScope(Guid instance, long frame) => (Instance, Frame) = (instance, frame);
        }

        private readonly struct BoundTarget
        {
            internal readonly CarrierPendingReference Reference;
            internal readonly int Id;
            internal readonly Entity Entity;

            internal BoundTarget(CarrierTarget target, CarrierSnapshot root)
            {
                Reference = target.PendingReference;
                Id = target.CarrierId;
                Entity = root.TryGet(Id, out var row) ? row.Entity : Entity.Null;
            }

            internal void RegisterReference(ReferenceScope scope)
            {
                if (Reference != null) sReferences.GetValue(Reference, _ => scope);
            }

            internal bool BelongsTo(Guid instance, long frame) => Reference != null &&
                sReferences.TryGetValue(Reference, out var binding) && binding.Instance == instance && binding.Frame == frame;
        }

        private sealed class Operation
        {
            internal readonly ECSCarrierService.ReferenceBinding[] References;
            internal Operation(ECSCarrierService.ReferenceBinding[] references) => References = references;

            internal readonly CarrierOperation Item;
            internal readonly CarrierExtensionCommand Extension;
            internal readonly BoundTarget Target;
            internal readonly BoundTarget[] Reads;
            internal readonly BoundTarget[] Writes;
            private CarrierOperationResult[] mResults;
            private int mIndex;

            internal Operation(CarrierOperation item, CarrierSnapshot root)
            {
                Item = item;
                if (item == null) return;
                Target = new BoundTarget(item.Target, root);
                if (item.Reads.Count != 0)
                {
                    Reads = new BoundTarget[item.Reads.Count];
                    for (var i = 0; i < Reads.Length; i++) Reads[i] = new BoundTarget(item.Reads[i].Target, root);
                }
                if (item.Writes.Count != 0)
                {
                    Writes = new BoundTarget[item.Writes.Count];
                    for (var i = 0; i < Writes.Length; i++)
                        if (item.Writes[i] != null) Writes[i] = new BoundTarget(item.Writes[i].Field.Target, root);
                }
            }

            internal Operation(CarrierExtensionCommand command, CarrierSnapshot root)
            {
                Extension = command;
                Target = new BoundTarget(command.Target, root);
                if (command.Related.HasValue) Reads = new[] { new BoundTarget(command.Related.Value, root) };
            }

            internal void AssignResult(CarrierOperationResult[] results, int index) => (mResults, mIndex) = (results, index);
            internal void Set(Status status, int id = 0) => mResults[mIndex] = new CarrierOperationResult(status, id);

            internal void RegisterReferences(ReferenceScope scope)
            {
                Target.RegisterReference(scope);
                if (Reads != null) foreach (var read in Reads) read.RegisterReference(scope);
                if (Writes != null) foreach (var write in Writes) write.RegisterReference(scope);
            }
        }
    }
}
