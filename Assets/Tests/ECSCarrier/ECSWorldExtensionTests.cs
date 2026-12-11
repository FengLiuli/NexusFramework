using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;
using Unity.Entities;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.ECS.Tests
{
    public sealed class ECSWorldExtensionTests
    {
        private const string TypeKey = "core:extension/actor";
        private const string InstanceDomain = "carrier.instance/" + TypeKey;

        [Test]
        public void ExtensionUsesExistingRootAndReclaimsBeforePublicationAndIdRelease()
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var create = host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).Receipt;
            host.Advance();
            var id = create.Results[0].CarrierId;
            Assert.That(host.Carrier.TryGetStoredEntity(id, out var root), Is.True);

            var enable = host.Runtime.SubmitExtension(new Enable(id)).Receipt;
            host.Runtime.EndFrame(0.25f);
            Assert.That(enable.IsCompleted, Is.False);
            Assert.That(host.Runtime.Entities.HasComponent<ExtensionState>(root), Is.True);
            Assert.That(host.Extension.Root, Is.EqualTo(root));
            var companion = host.Extension.Companion;
            Assert.That(host.Runtime.Entities.Exists(companion), Is.True);
            Assert.That(host.Extension.Elapsed, Is.EqualTo(0.25f));
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(enable.Results[0].CarrierId, Is.EqualTo(id));
            Assert.That(host.Carrier.TryGetStoredEntity(id, out var unchanged), Is.True);
            Assert.That(unchanged, Is.EqualTo(root));

            var wasInvisible = false;
            var wasReserved = false;
            host.RegisterEvent<CarrierDestroyedEvent>(evt =>
            {
                wasInvisible = !host.Carrier.IsCarrierValid(evt.Carrier);
                wasReserved = host.GetService<IIDService>().IsAlive(InstanceDomain, evt.Carrier);
            });
            var destroy = host.Carrier.Submit(new[] { CarrierOperation.DestroyCarrier(id) }).Receipt;
            host.Runtime.EndFrame();
            Assert.That(host.Carrier.IsCarrierValid(id), Is.True);
            Assert.That(host.Runtime.Entities.Exists(root), Is.False);
            Assert.That(host.Runtime.Entities.Exists(companion), Is.False);
            Assert.That(host.Extension.Reclaimed, Is.EqualTo(1));
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(destroy.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(wasInvisible && wasReserved, Is.True);
            Assert.That(host.GetService<IIDService>().IsAlive(InstanceDomain, id), Is.False);
        }

        [Test]
        public void CreationAndExtensionShareAFrameAndDestroyedRelatedTargetBlocksExecution()
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var pending = new CarrierPendingReference();
            var combined = host.Runtime.SubmitExtension(new Enable(pending), CarrierOperation.CreateCarrier(TypeKey, pending)).Receipt;
            var second = host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).Receipt;
            host.Advance();
            var firstId = combined.Results[0].CarrierId;
            var secondId = second.Results[0].CarrierId;
            Assert.That(combined.Results[1].CarrierId, Is.EqualTo(firstId));
            Assert.That(host.Extension.Executed, Is.EqualTo(1));

            var use = host.Runtime.SubmitExtension(new Enable(firstId, secondId)).Receipt;
            host.Carrier.Submit(new[] { CarrierOperation.DestroyCarrier(secondId) });
            host.Advance();
            Assert.That(use.Results[0].Status, Is.EqualTo(Status.Conflict));
            Assert.That(host.Extension.Executed, Is.EqualTo(1));
            Assert.That(host.Carrier.IsCarrierValid(firstId), Is.True);
        }

        [Test]
        public void InvalidExtensionStatusFaultsTheEntireFrame()
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var first = host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).Receipt;
            host.Advance();

            host.Extension.CommandStatus = Status.PublicationFailed;
            var invalid = host.Runtime.SubmitExtension(new Enable(first.Results[0].CarrierId)).Receipt;
            var other = host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).Receipt;
            host.Runtime.EndFrame();

            Assert.That(host.Runtime.TryBeginFrame(), Is.False);
            Assert.That(host.Carrier.TotalCarrierCount, Is.EqualTo(1));
            Assert.That(invalid.Results[0].Status, Is.EqualTo(Status.PublicationFailed));
            Assert.That(other.Results[0].Status, Is.EqualTo(Status.PublicationFailed));
            Assert.That(invalid.Error, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void ShutdownRequestedByReclamationCancelsWithoutDeletingTheRootFirst()
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var pending = new CarrierPendingReference();
            var enabled = host.Runtime.SubmitExtension(new Enable(pending), CarrierOperation.CreateCarrier(TypeKey, pending)).Receipt;
            host.Advance();

            var id = enabled.Results[0].CarrierId;
            ShutdownRequest request = null;
            host.Extension.Reclaiming = () => request = host.RequestShutdown();
            var destroy = host.Carrier.Submit(new[] { CarrierOperation.DestroyCarrier(id) }).Receipt;
            host.Runtime.EndFrame();

            Assert.That(host.Extension.RootAliveAtShutdown, Is.True);
            Assert.That(request?.Success, Is.True);
            Assert.That(destroy.Results[0].Status, Is.EqualTo(Status.Cancelled));
            Assert.That(host.Extension.World.IsCreated, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClosingFrame_CannotReplaceAcceptedNotificationsWithPublicEvents(bool protectedDelivery)
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var tags = host.GetService<ITagService>();
            var trace = new List<string>();
            var pending = new CarrierPendingReference();
            const string tag = "test.frame.ready";
            var first = host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey, pending) }).Receipt;
            var tagged = host.Carrier.Submit(new[] { CarrierOperation.AddTag(pending, tag) }).Receipt;
            ShutdownRequest request = null;
            CarrierBatchReceipt unpublished = null;
            var queuedInsideReceipt = false;
            var rejectedAfterRequest = false;
            var snapshotReadable = false;
            var worldAliveInPublish = false;
            var worldAliveInCancellation = false;
            host.RegisterEvent<CarrierTagAddedEvent>(evt =>
            {
                trace.Add("tag event");
                snapshotReadable = tags.HasExactTag(evt.Carrier, tag) && !request.IsCompleted;
            });
            host.RegisterEvent<ExtensionPublishedEvent>(_ => trace.Add("extension event"));
            host.Extension.Publishing = () =>
            {
                trace.Add("extension publish");
                worldAliveInPublish = host.Extension.World.IsCreated && !request.IsCompleted;
                if (protectedDelivery) host.Runtime.PublishFrameEvent(new ExtensionPublishedEvent());
                else host.SendEvent(new ExtensionPublishedEvent());
            };
            Assert.That(first.TryRegisterCompletion(_ =>
            {
                trace.Add("first receipt");
                unpublished = host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).Receipt;
                unpublished.TryRegisterCompletion(_ =>
                {
                    trace.Add("cancel unpublished");
                    worldAliveInCancellation = host.Extension.World.IsCreated && !request.IsCompleted;
                });
                request = host.RequestShutdown();
                queuedInsideReceipt = request.State == ShutdownRequestState.Queued && !request.IsCompleted;
                rejectedAfterRequest = host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).State == CarrierBatchState.Rejected;
            }), Is.True);
            Assert.That(tagged.TryRegisterCompletion(_ => trace.Add("second receipt")), Is.True);

            host.Runtime.EndFrame();
            Assert.That(host.Runtime.TryBeginFrame(), Is.False);

            Assert.That(trace, Is.EqualTo(protectedDelivery
                ? new[] { "first receipt", "second receipt", "tag event", "extension publish", "extension event", "cancel unpublished" }
                : new[] { "first receipt", "second receipt", "tag event", "extension publish", "cancel unpublished" }));
            Assert.That(queuedInsideReceipt && rejectedAfterRequest && snapshotReadable, Is.True);
            Assert.That(worldAliveInPublish && worldAliveInCancellation, Is.True);
            Assert.That(tagged.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(unpublished.Results[0].Status, Is.EqualTo(Status.Cancelled));
            Assert.That(request.IsCompleted && request.Success, Is.True);
            Assert.That(host.Extension.ShutdownCalls, Is.EqualTo(1));
            Assert.That(host.Extension.World.IsCreated, Is.False);
        }

        [Test]
        public void FrameEventsKeepListenerSnapshotAndIsolateListenerFailure()
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var calls = new List<string>();
            Action<ExtensionPublishedEvent> later = _ => calls.Add("later");
            host.RegisterEvent(later);
            host.RegisterEvent<ExtensionPublishedEvent>(_ =>
            {
                calls.Add("first");
                host.UnregisterEvent(later);
                throw new InvalidOperationException("Frame listener failed.");
            });
            host.Extension.Publishing = () =>
            {
                host.Runtime.PublishFrameEvent(new ExtensionPublishedEvent());
                host.Runtime.PublishFrameEvent(new ExtensionPublishedEvent());
            };
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, "Error handling event ExtensionPublishedEvent: Frame listener failed.");
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, "Error handling event ExtensionPublishedEvent: Frame listener failed.");
            host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) });
            host.Advance();
            Assert.That(calls, Is.EqualTo(new[] { "first", "later", "first" }));
        }

        [Test]
        public void PublishingExceptionStillDrainsRequestedShutdown()
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            ShutdownRequest request = null;
            var expected = new InvalidOperationException("Extension publish failed.");
            var pendingDuringPublish = false;
            host.Extension.Publishing = () =>
            {
                request = host.RequestShutdown();
                pendingDuringPublish = !request.IsCompleted && host.Extension.World.IsCreated;
                throw expected;
            };
            var receipt = host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) }).Receipt;
            host.Runtime.EndFrame();

            Assert.That(Assert.Throws<InvalidOperationException>(() => host.Runtime.TryBeginFrame()), Is.SameAs(expected));
            Assert.That(pendingDuringPublish, Is.True);
            Assert.That(receipt.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(request.IsCompleted && request.Success, Is.True);
            Assert.That(host.Extension.ShutdownCalls, Is.EqualTo(1));
            Assert.That(host.Extension.World.IsCreated, Is.False);
        }

        [Test]
        public void PublishingExceptionWithoutShutdownFaultsFrameAndSettlesUnpublishedWork()
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var expected = new InvalidOperationException("Extension publish failed.");
            var operations = new[] { CarrierOperation.CreateCarrier(TypeKey) };
            CarrierBatchReceipt unpublished = null;
            host.Extension.Publishing = () =>
            {
                unpublished = host.Carrier.Submit(operations).Receipt;
                throw expected;
            };
            var delivered = host.Carrier.Submit(operations).Receipt;
            host.Runtime.EndFrame();

            Assert.That(Assert.Throws<InvalidOperationException>(() => host.Runtime.TryBeginFrame()), Is.SameAs(expected));
            Assert.That(delivered.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(host.Carrier.IsCarrierValid(delivered.Results[0].CarrierId), Is.True);
            Assert.That(unpublished.Results[0].Status, Is.EqualTo(Status.Cancelled));
            Assert.That(host.Runtime.TryBeginFrame(), Is.False);
            Assert.That(host.Carrier.Submit(operations).State, Is.EqualTo(CarrierBatchState.Rejected));
        }

        [Test]
        public void LegacyOverrideStillReceivesAcceptedFrameEvents()
        {
            using var host = new LegacyHost();
            host.Initialize();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            host.Extension.Publishing = () => host.Runtime.PublishFrameEvent(new ExtensionPublishedEvent());
            host.Carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeKey) });
            host.Advance();
            Assert.That(host.Forwarded, Is.EqualTo(1));
        }

        [Test]
        public void ExtensionStartupFailureCleansBeforeThePrivateWorldIsDisposed()
        {
            using var host = new Host(failInitialization: true);
            Assert.Throws<InvalidOperationException>(host.Initialize);
            Assert.That(host.Extension.ShutdownCalls, Is.EqualTo(1));
            Assert.That(host.Extension.WorldAliveAtShutdown, Is.True);
            Assert.That(host.Extension.World.IsCreated, Is.False);
        }

        private struct ExtensionPublishedEvent { }
        internal struct ExtensionState : IComponentData { }

        private sealed class Enable : CarrierExtensionCommand
        {
            internal Enable(CarrierTarget target, CarrierTarget? related = null) : base(target, related) { }
        }

        private sealed class Probe : ICarrierWorldExtension
        {
            internal World World;
            internal Entity Root;
            internal Entity Companion;
            internal int Executed;
            internal int Reclaimed;
            internal float Elapsed;
            internal int ShutdownCalls;
            internal bool WorldAliveAtShutdown;
            internal bool FailInitialization;
            internal Status CommandStatus = Status.Succeeded;
            internal Action Reclaiming;
            internal Action Publishing;
            internal bool RootAliveAtShutdown;



            public void Initialize(World world)
            {
                World = world;
                if (FailInitialization) throw new InvalidOperationException("Injected extension initialization failure.");
            }

            public Status Execute(CarrierExtensionCommand command, Entity root, Entity related, HashSet<int> changed)
            {
                Executed++;
                if (CommandStatus != Status.Succeeded) return CommandStatus;
                if (!World.EntityManager.AddComponent<ExtensionState>(root)) return Status.ValidationFailed;
                Root = root;
                Companion = World.EntityManager.CreateEntity();
                return Status.Succeeded;
            }

            public void BeforeRootDestroyed(int carrierId, Entity root, HashSet<int> changed)
            {
                if (!World.EntityManager.HasComponent<ExtensionState>(root)) return;
                World.EntityManager.DestroyEntity(Companion);
                Reclaimed++;
                Reclaiming?.Invoke();
            }

            public void Advance(float elapsedSeconds, HashSet<int> changed) => Elapsed += elapsedSeconds;
            public void Publish() => Publishing?.Invoke();

            public void Shutdown()
            {
                ShutdownCalls++;
                WorldAliveAtShutdown = World.IsCreated;
                RootAliveAtShutdown = WorldAliveAtShutdown && World.EntityManager.Exists(Root);
                if (WorldAliveAtShutdown && World.EntityManager.Exists(Companion)) World.EntityManager.DestroyEntity(Companion);
            }
        }

        private sealed class LegacyHost : Host, IArchitectureLifecycleCoordinator
        {
            internal int Forwarded;

            void IArchitectureLifecycleCoordinator.SendProtectedEvent<T>(T e) => Forwarded++;
        }

        private class Host : Architecture
        {
            internal readonly ECSRuntimeService Runtime = new();
            internal readonly ECSCarrierService Carrier;
            internal readonly Probe Extension;

            internal Host(bool failInitialization = false)
            {
                Extension = new Probe { FailInitialization = failInitialization };
                Carrier = new ECSCarrierService(Runtime);
            }

            public override string ArchitectureType => "world-extension-test";

            protected override void RegisterComponents()
            {
                RegisterService(Runtime);
                RegisterService<ICarrierService>(Carrier);
                RegisterService<ITagService>(new ECSTagService(Runtime));
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
            }

            protected override void OnInit()
            {
                Runtime.AttachExtension(Extension);
                Carrier.RegisterType(TypeKey);
            }

            internal void Advance()
            {
                Runtime.EndFrame();
                Assert.That(Runtime.TryBeginFrame(), Is.True);
            }
        }
    }
}
