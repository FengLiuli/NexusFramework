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

        [Test]
        public void ExtensionStartupFailureCleansBeforeThePrivateWorldIsDisposed()
        {
            using var host = new Host(failInitialization: true);
            Assert.Throws<InvalidOperationException>(host.Initialize);
            Assert.That(host.Extension.ShutdownCalls, Is.EqualTo(1));
            Assert.That(host.Extension.WorldAliveAtShutdown, Is.True);
            Assert.That(host.Extension.World.IsCreated, Is.False);
        }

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
            public void Publish() { }

            public void Shutdown()
            {
                ShutdownCalls++;
                WorldAliveAtShutdown = World.IsCreated;
                RootAliveAtShutdown = WorldAliveAtShutdown && World.EntityManager.Exists(Root);
                if (WorldAliveAtShutdown && World.EntityManager.Exists(Companion)) World.EntityManager.DestroyEntity(Companion);
            }
        }

        private sealed class Host : Architecture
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
