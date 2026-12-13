using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.Identity;
using NUnit.Framework;

namespace NexusFramework.ExternalTests
{
    public sealed class ExternalEcsHostTests
    {
        private const string TypeKey = "sample:external/unit";
        private const string TagKey = "sample.external.visible";

        [Test]
        public void ExternalCoordinatorDrainsPublicationBeforeShutdown()
        {
            using var host = new Coordinator();
            host.Initialize();
            var runtime = host.Runtime;
            var carriers = host.Carriers;
            Assert.That(carriers.RegisterType(TypeKey), Is.Positive);
            Assert.That(host.Ids.Intern("carrier.type", "sample:other"), Is.Zero);
            Assert.That(host.Ids.Intern("core.tag", TagKey), Is.Zero);
            Assert.That(runtime.TryBeginFrame(), Is.True);
            var pending = new CarrierPendingReference();
            var create = carriers.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey, pending) }).Receipt;
            var tag = carriers.Submit(new[] { CarrierOperation.AddTag(pending, TagKey) }).Receipt;
            ShutdownRequest shutdown = null;
            CarrierBatchReceipt next = null;
            var deferred = false;
            var rejected = false;
            var visible = false;
            create.TryRegisterCompletion(receipt =>
            {
                next = carriers.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).Receipt;
                shutdown = host.RequestShutdown(() => host.Trace.Add("complete"));
                deferred = shutdown.State == ShutdownRequestState.Queued && !shutdown.IsCompleted;
                rejected = carriers.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).State == CarrierBatchState.Rejected;
                host.Trace.Add("create");
            });
            tag.TryRegisterCompletion(receipt =>
            {
                visible = host.Tags.HasTag(create.Results[0].CarrierId, TagKey);
                host.Trace.Add("tag");
            });
            runtime.EndFrame();
            Assert.That(create.IsCompleted, Is.False);
            Assert.That(runtime.TryBeginFrame(), Is.False);
            Assert.That(deferred && rejected && visible, Is.True);
            Assert.That(next.Results[0].Status, Is.EqualTo(CarrierOperationStatus.Cancelled));
            Assert.That(host.Trace, Is.EqualTo(new[] { "create", "tag", TagKey, "prepare", "deinit", "complete" }));
            Assert.That(host.ExecutionCount, Is.Positive);
            Assert.That(host.HasProtectedExecution, Is.False);
            Assert.That(shutdown.Success, Is.True, shutdown.Error?.ToString());
            Assert.That(host.Ids.Allocate("sample.external"), Is.Zero);
        }

        [Test]
        public void ExternalHostWithoutCoordinatorFailsBeforeStartingWorld()
        {
            using var host = new Host();
            var error = Assert.Throws<InvalidOperationException>(host.Initialize);
            StringAssert.Contains("coordinated architecture", error.Message);
            Assert.That(host.State, Is.EqualTo(ArchitectureState.InitializationFailed));
        }

        [Test]
        public void ExternalStartupRollbackSkipsPreparationAndRevokesDomains()
        {
            using var host = new Coordinator { FailAfterStart = true };
            var error = Assert.Throws<InvalidOperationException>(host.Initialize);
            Assert.That(error.Message, Is.EqualTo("Startup aborted."));
            Assert.That(host.Trace, Is.EqualTo(new[] { "deinit" }));
            Assert.That(host.Ids.Allocate("sample.external"), Is.Zero);
            Assert.That(host.Runtime.TryBeginFrame(), Is.False);
        }

        private class Host : IArchitecture
        {
            internal readonly ECSRuntimeService Runtime = new();
            internal readonly IDService Ids = new();
            internal readonly ECSCarrierService Carriers;
            internal readonly ECSTagService Tags;
            internal readonly List<string> Trace = new();
            private readonly IOCContainer mContainer = new();
            private readonly List<ICanInit> mComponents = new();
            protected ICanInit Current;
            protected Action Prepare;
            internal bool FailAfterStart;
            public byte ArchitectureId => 1;
            public string ArchitectureType => "ExternalEcsTest";
            public ArchitectureState State { get; private set; }

            internal Host()
            {
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
                RegisterService<IIDService>(Ids);
                RegisterService(Runtime);
                RegisterService<ICarrierService>(Carriers = new ECSCarrierService(Runtime));
                RegisterService<ITagService>(Tags = new ECSTagService(Runtime));
            }

            private void Register<T>(T component) where T : ICanInit
            {
                mContainer.Register(component);
                mComponents.Add(component);
                if (component is IBelongToArchitecture owned) owned.Architecture = this;
            }

            public void Initialize()
            {
                State = ArchitectureState.Initializing;
                try
                {
                    foreach (var component in mComponents)
                    {
                        Current = component;
                        component.Init();
                        component.Initialized = true;
                    }
                    Current = null;
                    if (FailAfterStart) throw new InvalidOperationException("Startup aborted.");
                    State = ArchitectureState.Initialized;
                }
                catch
                {
                    State = ArchitectureState.InitializationFailed;
                    Cleanup();
                    throw;
                }
            }

            private void Cleanup()
            {
                for (var i = mComponents.Count - 1; i >= 0; --i)
                {
                    Current = mComponents[i];
                    if (Current.Initialized)
                    {
                        if (Current == Runtime) Trace.Add("deinit");
                        Current.Deinit();
                        Current.Initialized = false;
                    }
                    if (Current is IBelongToArchitecture owned) owned.Architecture = null;
                }
                Current = null;
            }

            public void Shutdown()
            {
                if (State != ArchitectureState.Initialized) return;
                State = ArchitectureState.Shutting;
                Trace.Add("prepare");
                try { Prepare?.Invoke(); }
                finally { Cleanup(); }
                State = ArchitectureState.Shutdown;
            }

            public void Dispose() => Shutdown();
            public void RegisterService<T>(T service) where T : IService => Register(service);
            public void RegisterModel<T>(T model) where T : IModel => Register(model);
            public void RegisterUtility<T>(T utility) where T : IUtility => Register(utility);
            public T GetService<T>() where T : class, IService => mContainer.Get<T>();
            public T GetModel<T>() where T : class, IModel => mContainer.Get<T>();
            public T GetUtility<T>() where T : class, IUtility => mContainer.Get<T>();
            public void Pause() => throw new NotSupportedException();
            public void Resume() => throw new NotSupportedException();
            public void SendCommand<T>(T command) where T : ICommand => throw new NotSupportedException();
            public TResult SendCommand<TResult>(ICommand<TResult> command) => throw new NotSupportedException();
            public TResult SendQuery<TResult>(IQuery<TResult> query) => throw new NotSupportedException();
            public void SendEvent<T>(T e) where T : struct => throw new NotSupportedException();
            public IUnRegister RegisterEvent<T>(Action<T> onEvent) where T : struct => throw new NotSupportedException();
            public void UnregisterEvent<T>(Action<T> onEvent) where T : struct => throw new NotSupportedException();
        }

        private sealed class Coordinator : Host, IArchitectureLifecycleCoordinator
        {
            private int mDepth;
            private Action mPending;
            internal int ExecutionCount;
            public bool IsClosing { get; private set; }
            public bool HasProtectedExecution => mDepth > 0;
            public bool IsLifecycleTransitioning => State is ArchitectureState.Initializing or ArchitectureState.Shutting;
            public bool IsInitializing(ICanInit component) => State == ArchitectureState.Initializing && Current == component;
            public bool IsDeinitializing(ICanInit component) => Current == component &&
                (State == ArchitectureState.Shutting || State == ArchitectureState.InitializationFailed);
            public void RegisterShutdownPreparation(Action prepare) => Prepare += prepare;
            public void SendProtectedEvent<T>(T e) where T : struct
            {
                if (HasProtectedExecution && IsClosing && e is CarrierTagAddedEvent added) Trace.Add(added.Key);
            }

            public ShutdownRequest RequestShutdown(Action onSuccessfulShutdown = null)
            {
                if (IsClosing || State != ArchitectureState.Initialized) return ShutdownRequest.Rejected;
                IsClosing = true;
                Exception Finish()
                {
                    try { Shutdown(); onSuccessfulShutdown?.Invoke(); return null; }
                    catch (Exception error) { return error; }
                }
                if (!HasProtectedExecution) return ShutdownRequest.Completed(Finish());
                var request = ShutdownRequest.CreateQueued(out var complete);
                mPending = () => complete(Finish());
                return request;
            }

            public IDisposable ProtectExecution()
            {
                ExecutionCount++;
                return new Scope(this);
            }
            public IDisposable ProtectNotification() => new Scope(this);

            private sealed class Scope : IDisposable
            {
                private readonly Coordinator mOwner;
                internal Scope(Coordinator owner) { mOwner = owner; owner.mDepth++; }
                public void Dispose()
                {
                    if (--mOwner.mDepth != 0) return;
                    var pending = mOwner.mPending;
                    mOwner.mPending = null;
                    pending?.Invoke();
                }
            }
        }
    }
}
