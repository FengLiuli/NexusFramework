using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using Unity.Entities;

namespace NexusFramework.ECS
{
    internal abstract class CarrierExtensionCommand
    {
        protected CarrierExtensionCommand(CarrierTarget target, CarrierTarget? related = null)
        {
            Target = target;
            Related = related;
        }

        internal CarrierTarget Target { get; }
        internal CarrierTarget? Related { get; }
    }

    internal interface ICarrierWorldExtension
    {
        void Initialize(World world);
        CarrierOperationStatus Execute(CarrierExtensionCommand command, Entity root, Entity related, HashSet<int> changed);
        void BeforeRootDestroyed(int carrierId, Entity root, HashSet<int> changed);
        void Advance(float elapsedSeconds, HashSet<int> changed);
        void Publish();
        void Shutdown();
    }

    /// <summary>扩展可提供随载体一起发布的不可变数据。不得保留可写的 World 引用。</summary>
    internal interface ICarrierSnapshotExtension
    {
        object Capture(Entity root);
    }

    /// <summary>提供当前字段正在生效的额外来源。值的结算与写入仍由公共数值槽负责。</summary>
    internal interface ICarrierModifierSource
    {
        void Collect(ECSCarrierService.BoundAttribute field, List<CarrierModifier> modifiers,
            out double? min, out double? max);
    }

    public sealed partial class ECSRuntimeService
    {
        private ICarrierWorldExtension mExtension;

        internal object CaptureExtension(Entity root) => (mExtension as ICarrierSnapshotExtension)?.Capture(root);
        internal ICarrierModifierSource ModifierSource => mExtension as ICarrierModifierSource;

        internal void AttachExtension(ICarrierWorldExtension extension)
        {
            if (extension == null) throw new ArgumentNullException(nameof(extension));
            if (!CanMutate || Architecture.State != ArchitectureState.Initializing || mStage != FrameStage.Dormant || mExtension != null)
                throw new InvalidOperationException("A world extension must be attached before the first frame.");
            if (Carriers.HasBufferElementFrom(extension.GetType().Assembly))
                throw new InvalidOperationException("A buffer from the world extension's assembly is already registered as a Carrier Trait.");

            mExtension = extension;
            try { extension.Initialize(mWorld); }
            catch (Exception startupError)
            {
                try { ShutdownExtension(); }
                catch (Exception cleanupError) { throw new AggregateException(startupError, cleanupError); }
                throw;
            }
        }

        internal CarrierBatchResult SubmitExtension(CarrierExtensionCommand command, CarrierOperation create = null)
        {
            CheckOwnerThread();
            if (mExtension == null || command == null || !CanSubmit()) return CarrierBatchResult.Rejected;
            var root = mPublished;
            if (create == null) return QueueSubmission(new[] { new Operation(command, root) });
            if (create.Kind != CarrierOperationKind.CreateCarrier || command.Target.PendingReference == null ||
                !ReferenceEquals(create.Target.PendingReference, command.Target.PendingReference))
                return CarrierBatchResult.Rejected;
            return QueueSubmission(new[] { new Operation(create, root), new Operation(command, root) });
        }

        internal void ReclaimRoot(int carrierId, Entity root, HashSet<int> changed)
        {
            if (mExtension == null) return;
            if (mStage != FrameStage.Executing || changed == null)
                throw new InvalidOperationException("An extended carrier must be reclaimed inside frame execution.");
            mExtension.BeforeRootDestroyed(carrierId, root, changed);
        }

        private void ShutdownExtension()
        {
            var extension = mExtension;
            mExtension = null;
            extension?.Shutdown();
        }
    }
}
