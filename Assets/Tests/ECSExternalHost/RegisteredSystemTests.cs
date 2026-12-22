using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.Identity;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Op = NexusFramework.DataCarrier.CarrierModifierOperation;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.ExternalTests
{
    [DisableAutoCreation]
    public partial class ReadPositionSystem : SystemBase
    {
        protected override void OnUpdate() { }
    }

    [DisableAutoCreation]
    public partial class MovePositionSystem : SystemBase
    {
        public struct Position : IComponentData { public int X; }
        private struct Offset : IJob
        {
            public NativeArray<int> Result;
            public int Value;
            public void Execute() => Result[0] = Value;
        }

        public Entity Unit { get; private set; }
        public int Steps;
        public bool Reverse;
        public int X => EntityManager.GetComponentData<Position>(Unit).X;

        protected override void OnCreate() => Unit = EntityManager.CreateEntity(typeof(Position));

        protected override void OnUpdate()
        {
            using var a = new NativeArray<int>(1, Allocator.TempJob);
            using var b = new NativeArray<int>(1, Allocator.TempJob);
            var first = new Offset { Result = a, Value = Steps }.Schedule();
            var second = new Offset { Result = b, Value = Steps * 2 }.Schedule();
            if (Reverse) { second.Complete(); first.Complete(); }
            else { first.Complete(); second.Complete(); }
            EntityManager.SetComponentData(Unit, new Position { X = X + a[0] + b[0] });
        }
    }

    public sealed class RegisteredSystemTests
    {
        private const string Unit = "sample:unit";
        private const string Field = "value";

        [Serializable] public sealed class ValueTrait : DataTrait { public double Value; }

        private sealed class Host : Architecture
        {
            public readonly ECSRuntimeService Runtime = new();
            public readonly ECSCarrierService Store;
            public override string ArchitectureType => "external-systems";

            public Host()
            {
                Store = new ECSCarrierService(Runtime);
                Initialize();
                Assert.That(Store.RegisterType(Unit), Is.Positive);
                Assert.That(Store.RegisterAttributeSet(new Dictionary<string, double> { [Field] = 100 },
                    values => new ValueTrait { Value = values[Field] }));
            }

            protected override void RegisterComponents()
            {
                RegisterService(Runtime);
                RegisterService<ICarrierService>(Store);
                RegisterService<ITagService>(new ECSTagService(Runtime));
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
            }

            public int Spawn()
            {
                Assert.That(Runtime.TryBeginFrame());
                var target = new CarrierPendingReference();
                var receipt = Store.Submit(new[]
                {
                    CarrierOperation.CreateCarrier(Unit, target), CarrierOperation.AddTrait(target, typeof(ValueTrait))
                }).Receipt;
                Runtime.EndFrame(0);
                Assert.That(receipt.IsCompleted, Is.False);
                Assert.That(Runtime.TryBeginFrame());
                Assert.That(receipt.Results[1].Status, Is.EqualTo(Status.Succeeded));
                return receipt.Results[0].CarrierId;
            }

            public void CheckValue(int id, double expected)
            {
                Assert.That(Store.TryGetValue(id, typeof(ValueTrait), Field, out double value));
                Assert.That(value, Is.EqualTo(expected));
                Assert.That(Store.GetTrait<ValueTrait>(id).Value, Is.EqualTo(expected));
            }
        }

        [Test]
        public void EachWorldSortsIndependentlyAndFreezesBeforeUse()
        {
            using var a = new Host();
            using var b = new Host();
            var order = new List<int>();
            a.Runtime.RegisterSystem<ReadPositionSystem>(collect: (_, _) => order.Add(2),
                after: new[] { typeof(MovePositionSystem) });
            Assert.Throws<InvalidOperationException>(() => a.Runtime.TryBeginFrame());
            a.Runtime.RegisterSystem<MovePositionSystem>(collect: (_, _) => order.Add(1));
            b.Runtime.RegisterSystem<ReadPositionSystem>(collect: (_, _) => order.Add(3));
            b.Runtime.RegisterSystem<MovePositionSystem>(collect: (_, _) => order.Add(4),
                after: new[] { typeof(ReadPositionSystem) });
            Assert.That(a.Runtime.TryBeginFrame() && b.Runtime.TryBeginFrame());
            Assert.Throws<InvalidOperationException>(() => a.Runtime.RegisterSystem<ReadPositionSystem>());
            a.Runtime.EndFrame();
            b.Runtime.EndFrame();
            Assert.That(order, Is.EqualTo(new[] { 1, 2, 3, 4 }));
            using var cycle = new Host();
            cycle.Runtime.RegisterSystem<MovePositionSystem>(after: new[] { typeof(ReadPositionSystem) });
            cycle.Runtime.RegisterSystem<ReadPositionSystem>(after: new[] { typeof(MovePositionSystem) });
            Assert.Throws<InvalidOperationException>(() => cycle.Runtime.TryBeginFrame());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MoveWithoutRequestsPublishesAtNextBeginAndMatchesPlainWorld(bool reverse)
        {
            using var plain = new World("movement-only");
            var direct = plain.GetOrCreateSystemManaged<MovePositionSystem>();
            using var host = new Host();
            int id = 0, calls = 0, authoritative = 0;
            ECSSystemFrame stale = null;
            host.Runtime.RegisterSystem<MovePositionSystem>((system, frame) =>
            {
                system.Steps = (int)frame.ElapsedSeconds;
                system.Reverse = reverse;
            }, (system, frame) =>
            {
                calls++;
                if (id == 0) return;
                stale = frame;
                authoritative = system.X;
                if (!frame.SetBaseValue<ValueTrait>(id, Field, authoritative))
                    throw new InvalidOperationException("movement projection failed");
            });
            id = host.Spawn();
            direct.Steps = 3;
            direct.Reverse = reverse;
            direct.Update();
            host.Runtime.EndFrame(3);
            Assert.That(authoritative, Is.EqualTo(9));
            Assert.That(authoritative, Is.EqualTo(direct.X));
            Assert.That(stale.SetBaseValue<ValueTrait>(id, Field, 99), Is.False);
            host.CheckValue(id, 100);
            Assert.That(host.Runtime.TryBeginFrame());
            host.CheckValue(id, 9);
            Assert.That(calls, Is.EqualTo(2));
        }

        [TestCase(0)]
        [TestCase(3)]
        public void RefreshAndRemovalLeavePermanentUpgradeAndOneBatchPerFrame(int steps)
        {
            using var host = new Host();
            int id = 0, phase = 0;
            double observed = 0;
            host.Runtime.RegisterSystem<ReadPositionSystem>(collect: (_, frame) =>
            {
                if (id == 0) return;
                CarrierModifier? modifier = phase < 2 ? new CarrierModifier(Op.BaseAdd, 20) : null;
                if (!frame.SetContribution<ValueTrait>(id, Field, "sample:gear", modifier) ||
                    !frame.TryGetValue<ValueTrait>(id, Field, out observed))
                    throw new InvalidOperationException("contribution projection failed");
                phase++;
            });
            id = host.Spawn();
            host.Runtime.EndFrame(steps);
            Assert.That(observed, Is.EqualTo(120));
            host.CheckValue(id, 100);
            Assert.That(host.Runtime.TryBeginFrame());
            host.CheckValue(id, 120);
            var write = host.Store.Submit(new[]
            {
                CarrierOperation.ModifyValue(id, typeof(ValueTrait), Field, new[] { new CarrierModifier(Op.BaseAdd, 10) })
            }).Receipt;
            host.Runtime.EndFrame(steps);
            Assert.That(observed, Is.EqualTo(130));
            Assert.That(write.IsCompleted, Is.False);
            host.CheckValue(id, 120);
            Assert.That(host.Runtime.TryBeginFrame());
            Assert.That(write.Results[0].Status, Is.EqualTo(Status.Succeeded));
            host.CheckValue(id, 130);
            host.Runtime.EndFrame(steps);
            Assert.That(host.Runtime.TryBeginFrame());
            host.CheckValue(id, 110);
            Assert.That(phase, Is.EqualTo(3));
        }

        [Test]
        public void ClosingDuringSystemCollectionCancelsReceiptsBeforeProjection()
        {
            using var host = new Host();
            ShutdownRequest shutdown = null;
            host.Runtime.RegisterSystem<ReadPositionSystem>(collect: (_, _) => shutdown = host.RequestShutdown());
            Assert.That(host.Runtime.TryBeginFrame());
            var receipt = host.Store.Submit(new[] { CarrierOperation.CreateCarrier(Unit) }).Receipt;
            host.Runtime.EndFrame();
            Assert.That(shutdown.State, Is.EqualTo(ShutdownRequestState.Queued));
            Assert.That(shutdown.Success);
            Assert.That(receipt.Results[0].Status, Is.EqualTo(Status.Cancelled));
            Assert.That(host.State, Is.EqualTo(ArchitectureState.Shutdown));
        }

        [Test]
        public void ChangingOneSourceKeepsOtherSourcesAndDoesNotLeakAcrossRemount()
        {
            using var host = new Host();
            int id = 0, phase = 0;
            host.Runtime.RegisterSystem<ReadPositionSystem>(collect: (_, frame) =>
            {
                if (id == 0) return;
                switch (phase++)
                {
                    case 0:
                        frame.SetContribution<ValueTrait>(id, Field, "sample:gear", new CarrierModifier(Op.BaseAdd, 20));
                        frame.SetContribution<ValueTrait>(id, Field, "sample:weather", new CarrierModifier(Op.BaseAdd, 3));
                        break;
                    case 1:
                        frame.SetContribution<ValueTrait>(id, Field, "sample:gear", new CarrierModifier(Op.BaseAdd, 30));
                        break;
                    case 2:
                        frame.SetContribution<ValueTrait>(id, Field, "sample:weather", null);
                        break;
                }
            });
            id = host.Spawn();
            void Advance(double expected)
            {
                host.Runtime.EndFrame();
                Assert.That(host.Runtime.TryBeginFrame());
                host.CheckValue(id, expected);
            }
            Advance(123);
            Advance(133);
            Advance(130);
            var remove = host.Store.Submit(new[] { CarrierOperation.RemoveTrait(id, typeof(ValueTrait)) }).Receipt;
            host.Runtime.EndFrame();
            Assert.That(host.Runtime.TryBeginFrame());
            Assert.That(remove.Results[0].Status, Is.EqualTo(Status.Succeeded));
            var attach = host.Store.Submit(new[] { CarrierOperation.AddTrait(id, typeof(ValueTrait)) }).Receipt;
            Advance(100);
            Assert.That(attach.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(host.Store.ModifyValue(id, typeof(ValueTrait), Field,
                new[] { new CarrierModifier(Op.BaseAdd, 10) }));
            Advance(110);
        }

        private sealed class SerialHost : Architecture
        {
            public override string ArchitectureType => "serial";
            protected override void RegisterComponents() => RegisterCoreDefaults();
        }

        [Serializable]
        public sealed class SerialValue : DataTrait { public NumericData Points = new NumericData(100); }

        [Test]
        public void RefreshMatchesManagedReferenceAndReportsLocalCosts()
        {
            using var serial = new SerialHost();
            serial.Initialize();
            var reference = (BaseCarrierService)serial.GetService<ICarrierService>();
            int serialId = reference.CreateCarrier(Unit);
            Assert.That(reference.AddTrait<SerialValue>(serialId));
            var field = new CarrierField(serialId, typeof(SerialValue), nameof(SerialValue.Points));
            var plus = new CarrierModifier(Op.BaseAdd, 20);
            Assert.That(reference.AddContribution(field, "gear", plus), Is.False);
            Assert.That(reference.AddContribution(field, "sample:gear", plus));

            using var host = new Host();
            int id = 0;
            host.Runtime.RegisterSystem<ReadPositionSystem>(collect: (_, frame) =>
            {
                if (id != 0 && (frame.SetContribution<ValueTrait>(id, Field, "gear", plus) ||
                                !frame.SetContribution<ValueTrait>(id, Field, "sample:gear", plus)))
                    throw new InvalidOperationException("refresh failed");
            });
            id = host.Spawn();
            void Advance()
            {
                host.Runtime.EndFrame();
                if (!host.Runtime.TryBeginFrame()) throw new InvalidOperationException("publish failed");
            }
            Advance();
            Assert.That(reference.TryGetNumeric(field, out var value));
            host.CheckValue(id, value.CurrentValue);
            const int samples = 256;
            for (int i = 0; i < 8; i++) { reference.Recalculate(field); Advance(); }
            var watch = new System.Diagnostics.Stopwatch();
            long start = GC.GetAllocatedBytesForCurrentThread();
            watch.Start();
            for (int i = 0; i < samples; i++) reference.Recalculate(field);
            watch.Stop();
            long serialBytes = GC.GetAllocatedBytesForCurrentThread() - start;
            double serialMs = watch.Elapsed.TotalMilliseconds;
            start = GC.GetAllocatedBytesForCurrentThread();
            watch.Restart();
            for (int i = 0; i < samples; i++) Advance();
            watch.Stop();
            long frameBytes = GC.GetAllocatedBytesForCurrentThread() - start;
            host.CheckValue(id, 120);
            UnityEngine.Debug.Log($"ECS_REFRESH samples={samples} managedMs={serialMs:F4} managedBytes={serialBytes} " +
                $"frameMs={watch.Elapsed.TotalMilliseconds:F4} frameBytes={frameBytes}");
        }

        [Test]
        public void FaultStopsProjectionAndCompletesSealedReceipt()
        {
            using var host = new Host();
            bool fail = false;
            host.Runtime.RegisterSystem<ReadPositionSystem>(collect: (_, _) =>
            {
                if (fail) throw new InvalidOperationException("simulated failure");
            });
            int id = host.Spawn();
            fail = true;
            var write = CarrierOperation.ModifyValue(id, typeof(ValueTrait), Field,
                new[] { new CarrierModifier(Op.BaseAdd, 10) });
            var receipt = host.Store.Submit(new[] { write }).Receipt;
            host.Runtime.EndFrame();
            Assert.That(receipt.Results[0].Status, Is.EqualTo(Status.PublicationFailed));
            Assert.That(receipt.Error.Message, Does.Contain("simulated failure"));
            Assert.That(host.Runtime.TryBeginFrame(), Is.False);
            Assert.That(host.Store.Submit(new[] { write }).State, Is.EqualTo(CarrierBatchState.Rejected));
            host.CheckValue(id, 100);
        }
    }
}
