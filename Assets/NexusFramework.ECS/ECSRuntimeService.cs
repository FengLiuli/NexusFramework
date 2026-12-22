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
        private Architecture mOwner;
        private IArchitectureLifecycleCoordinator mLegacyLifecycle;
        private IdDomainReservations mExternalDomains;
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
            return RunExecution(() =>
            {
                mEvaluatingAttributes = true;
                try { return execute(); }
                finally { mEvaluatingAttributes = false; }
            });
        }

        internal EntityManager Entities => CanAccess
            ? mWorld.EntityManager
            : throw new InvalidOperationException("The ECS runtime is not available.");

        internal void ValidateComposition(IArchitecture owner)
        {
            if (owner is not (NexusFramework.Architecture or IArchitectureLifecycleCoordinator) ||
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
            var owner = GetDefaultLifecycleOwner(Architecture);
            var legacy = owner == null ? (IArchitectureLifecycleCoordinator)Architecture : null;
            if (mWorld != null || !(owner?.IsInitializing(this) ?? legacy.IsInitializing(this)))
                throw new InvalidOperationException("The ECS runtime must be initialized by its architecture.");
            if (owner != null) owner.RegisterComponentShutdownPreparation(this, PrepareShutdown);
            else legacy.RegisterShutdownPreparation(PrepareShutdown);
            mOwnerThread = Thread.CurrentThread.ManagedThreadId;
            mOwner = owner;
            mLegacyLifecycle = legacy;
            // 派生宿主即使重实现协调接口，也已由 Architecture 统一绑定全部域。
            if (Architecture is not NexusFramework.Architecture)
            {
                var ids = Architecture.GetService<IIDService>();
                var carriers = Carriers;
                var tags = Tags;
                if (!ReferenceEquals(ids.Architecture, Architecture) || !ReferenceEquals(carriers.Architecture, Architecture) ||
                    !ReferenceEquals(tags.Architecture, Architecture))
                    throw new InvalidOperationException("External ECS services must belong to the same host.");
                mExternalDomains = new IdDomainReservations(ids, new ICanInit[] { carriers, tags });
            }
            try
            {
                if (mExternalDomains != null)
                {
                    Architecture.GetService<IIDService>().BindDomainReservations(mExternalDomains);
                    mExternalDomains.BindConsumers();
                }
                mWorld = new World($"NexusFramework ECS ({Architecture.ArchitectureId})");
            }
            catch
            {
                ReleaseExternalDomains();
                throw;
            }
        }

        private void ReleaseExternalDomains()
        {
            mExternalDomains?.Revoke();
            mExternalDomains = null;
        }

        private void PrepareShutdown()
        {
            mStopping = true;
            mStage = FrameStage.Closed;
            mCandidate = null;
            mEvents = null;
            RunNotification(() => CompleteUnpublished(CarrierOperationStatus.Cancelled));
        }

        #region 架构生命周期接入

        internal bool ClosingRequested => mOwner?.IsClosing ?? mLegacyLifecycle?.IsClosing ?? false;
        private bool IsLifecycleTransitioning => mOwner?.IsTransitioning ?? mLegacyLifecycle.IsLifecycleTransitioning;

        private T RunExecution<T>(Func<T> execute)
        {
            if (mOwner != null) return mOwner.RunExtensionExecution(execute);
            using (mLegacyLifecycle.ProtectExecution()) return execute();
        }

        private void RunExecution(Action execute)
        {
            if (mOwner != null) mOwner.RunExtensionExecution(execute);
            else using (mLegacyLifecycle.ProtectExecution()) execute();
        }

        private void RunNotification(Action notify)
        {
            if (mOwner != null) mOwner.RunExtensionNotification(notify);
            else using (mLegacyLifecycle.ProtectNotification()) notify();
        }

        internal void PublishFrameEvent<T>(T e) where T : struct
        {
            CheckOwnerThread();
            if (mStage != FrameStage.Dispatching)
                throw new InvalidOperationException("Frame events can only be sent during publication.");
            if (mOwner != null) mOwner.PublishExtensionEvent(e);
            else mLegacyLifecycle.SendProtectedEvent(e);
        }

        #endregion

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
            mOwner = null;
            mLegacyLifecycle = null;
            mRetiredIds.Clear();
            mRegisteredSystems.Clear();
            mSystemOrder = null;
            mPublished = CarrierSnapshot.Empty;
            try { ShutdownExtension(); }
            finally
            {
                ReleaseExternalDomains();
                if (world is { IsCreated: true }) world.Dispose();
            }
        }

        private static Architecture GetDefaultLifecycleOwner(IArchitecture owner)
        {
            if (owner is not Architecture architecture) return null;
            // 显式重实现协调接口的派生宿主仍使用原有接口派发。
            var methods = architecture.GetType().GetInterfaceMap(typeof(IArchitectureLifecycleCoordinator)).TargetMethods;
            foreach (var method in methods)
                if (method.DeclaringType != typeof(Architecture)) return null;
            return architecture;
        }

        internal static void RequireDeinitializing(IService service)
        {
            var owner = service.Architecture;
            var architecture = GetDefaultLifecycleOwner(owner);
            if (!(architecture != null ? architecture.IsDeinitializing(service) :
                owner is IArchitectureLifecycleCoordinator legacy && legacy.IsDeinitializing(service)))
                throw new InvalidOperationException("The ECS service must be deinitialized by its architecture.");
        }
    }
}
