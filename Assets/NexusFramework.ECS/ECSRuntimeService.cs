using System;
using System.Collections.Generic;
using System.Threading;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using Unity.Entities;

namespace NexusFramework.ECS
{
    public sealed partial class ECSRuntimeService : AbstractService, IComponentDependencies
    {
        private static readonly IReadOnlyCollection<Type> Dependencies = Array.AsReadOnly(new[]
        {
            typeof(ICarrierService), typeof(ITagService), typeof(IIDService), typeof(IMMCUtility)
        });

        private World mWorld;
        private IArchitectureLifecycleCoordinator mLifecycle;
        private int mOwnerThread;
        private bool mStopping;
        private bool mEvaluatingAttributes;
        private readonly Queue<(string Domain, int Id, IdDomainAccess Access)> mRetiredIds = new();

        public IReadOnlyCollection<Type> RequiredContracts => Dependencies;

        internal bool CanAccess
        {
            get
            {
                if (mWorld == null) return false;
                CheckOwnerThread();
                return mWorld.IsCreated && !mStopping && !ClosingRequested && mStage != FrameStage.Faulted;
            }
        }

        internal bool CanMutate => CanAccess && !mEvaluatingAttributes;

        internal T RunAttributePhase<T>(Func<T> execute)
        {
            if (!CanMutate) throw new InvalidOperationException("Attribute evaluation cannot be reentered.");
            using var protection = mLifecycle.ProtectExecution();
            mEvaluatingAttributes = true;
            try { return execute(); }
            finally { mEvaluatingAttributes = false; }
        }

        internal EntityManager Entities => CanAccess
            ? mWorld.EntityManager
            : throw new InvalidOperationException("The ECS runtime is not available.");

        internal void ValidateComposition(IArchitecture owner)
        {
            if (owner is not IArchitectureLifecycleCoordinator ||
                !ReferenceEquals(owner.GetService<ECSRuntimeService>(), this) ||
                owner.GetService<ICarrierService>() is not ECSCarrierService carriers ||
                owner.GetService<ITagService>() is not ECSTagService tags ||
                !ReferenceEquals(carriers.Runtime, this) || !ReferenceEquals(tags.Runtime, this) ||
                owner.GetService<IIDService>() is not IDService)
                throw new InvalidOperationException("ECS requires a coordinated architecture, paired ECS services and the default ID service.");
        }

        protected override void OnInit()
        {
            ValidateComposition(Architecture);
            var lifecycle = (IArchitectureLifecycleCoordinator)Architecture;
            if (!lifecycle.IsInitializing(this) || mWorld != null)
                throw new InvalidOperationException("The ECS runtime must be initialized by its architecture.");
            lifecycle.RegisterShutdownPreparation(PrepareShutdown);
            mOwnerThread = Thread.CurrentThread.ManagedThreadId;
            mLifecycle = lifecycle;
            mWorld = new World($"NexusFramework ECS ({Architecture.ArchitectureId})");
        }

        private void PrepareShutdown()
        {
            mStopping = true;
            mStage = FrameStage.Closed;
            mCandidate = null;
            mEvents = null;
            using (mLifecycle.ProtectNotification()) CompleteUnpublished(CarrierOperationStatus.Cancelled);
        }

        internal void DeferRelease(string domain, int id, IdDomainAccess access) => mRetiredIds.Enqueue((domain, id, access));

        internal void ReleaseRetiredIds()
        {
            if (!CanMutate) throw new InvalidOperationException("The ECS runtime is not accepting mutations.");
            var ids = Architecture.GetService<IIDService>();
            while (mRetiredIds.Count > 0)
            {
                var (domain, id, access) = mRetiredIds.Peek();
                if (!ids.Release(domain, id, access))
                    throw new InvalidOperationException("The retired carrier ID could not be released.");
                mRetiredIds.Dequeue();
            }
        }

        protected override void OnDeinit()
        {
            RequireDeinitializing(this);
            var world = mWorld;
            mWorld = null;
            mLifecycle = null;
            mRetiredIds.Clear();
            mPublished = CarrierSnapshot.Empty;
            try { ShutdownExtension(); }
            finally { if (world is { IsCreated: true }) world.Dispose(); }
        }

        internal static void RequireDeinitializing(IService service)
        {
            if (service.Architecture is not IArchitectureLifecycleCoordinator lifecycle || !lifecycle.IsDeinitializing(service))
                throw new InvalidOperationException("The ECS service must be deinitialized by its architecture.");
        }
    }
}
