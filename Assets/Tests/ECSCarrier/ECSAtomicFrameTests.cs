using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.ECS.Tests
{
    public sealed class ECSAtomicFrameTests
    {
        private const string TypeKey = "core:atomic-probe";
        private const string ValueKey = "current";

        [Test]
        public void AtomicItemAppliesAfterOrdinaryWritesAndPublishesBothTargetsTogether()
        {
            using var host = new Host();
            var (first, second) = Seed(host);
            var receipt = Queue(host,
                CarrierOperation.ModifyValue(first, typeof(Balance), ValueKey, Add(3)),
                Atomic(Write(first, ValueKey, Add(4)), Write(second, ValueKey, Add(6)), Write(first, ValueKey, Add(2))));

            host.Runtime.EndFrame();
            Assert.That(receipt.IsCompleted, Is.False);
            Assert.That(Values(host, first, second), Is.EqualTo((10d, 10d)));
            Assert.That((ReadStored(host, first), ReadStored(host, second)), Is.EqualTo((19d, 16d)));

            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(receipt.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(receipt.Results[1].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(receipt.Results[1].CarrierId, Is.Zero);
            Assert.That(Values(host, first, second), Is.EqualTo((19d, 16d)));
        }

        [Test]
        public void InvalidAtomicItemLeavesEveryTargetUnchanged()
        {
            using var host = new Host();
            var (first, second) = Seed(host);
            var receipt = Queue(host, Atomic(Write(first, ValueKey, Add(4)), Write(second, "missing", Add(6))));

            host.Runtime.EndFrame();
            Assert.That((ReadStored(host, first), ReadStored(host, second)), Is.EqualTo((10d, 10d)));
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(receipt.Results[0].Status, Is.EqualTo(Status.ValidationFailed));
            Assert.That(Values(host, first, second), Is.EqualTo((10d, 10d)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WriteFaultRestoresAttemptedSlotsInReverseAndKeepsPreviousRoot(bool failRestore)
        {
            using var host = new Host();
            var (first, second) = Seed(host);
            var writeError = new InvalidOperationException("Injected second slot write fault.");
            var restoreError = new InvalidOperationException("Injected second slot restoration fault.");
            var trace = new List<(int Slot, bool Restoring, double First, double Second)>();
            var notifiedTags = 0;
            host.RegisterEvent<CarrierTagAddedEvent>(_ => notifiedTags++);
            host.Carrier.AtomicFaultProbe = (slot, restoring) =>
            {
                trace.Add((slot, restoring, ReadStored(host, first), ReadStored(host, second)));
                if (slot == 1 && !restoring) throw writeError;
                if (slot == 1 && restoring && failRestore) throw restoreError;
            };
            var receipt = Queue(host,
                CarrierOperation.ModifyValue(first, typeof(Balance), ValueKey, Add(3)),
                Atomic(Write(first, ValueKey, Add(4)), Write(second, ValueKey, Add(6))),
                CarrierOperation.AddTag(first, "probe.fault"));

            host.Runtime.EndFrame();

            Assert.That(trace, Is.EqualTo(new[]
            {
                (0, false, 17d, 10d), (1, false, 17d, 16d),
                (1, true, 17d, 16d), (0, true, 17d, failRestore ? 16d : 10d)
            }));
            Assert.That(receipt.IsCompleted, Is.True);
            Assert.That(receipt.Results[0].Status, Is.EqualTo(Status.PublicationFailed));
            Assert.That(receipt.Results[1].Status, Is.EqualTo(Status.PublicationFailed));
            Assert.That(receipt.Results[2].Status, Is.EqualTo(Status.PublicationFailed));
            if (failRestore)
            {
                Assert.That(receipt.Error, Is.TypeOf<AggregateException>());
                Assert.That(((AggregateException)receipt.Error).InnerExceptions, Is.EqualTo(new[] { writeError, restoreError }));
            }
            else Assert.That(receipt.Error, Is.SameAs(writeError));
            Assert.That(host.Runtime.CanAccess, Is.False);
            Assert.That(host.Runtime.TryBeginFrame(), Is.False);
            Assert.That(Values(host, first, second), Is.EqualTo((10d, 10d)));
            Assert.That(host.Tags.HasTag(first, "probe.fault"), Is.False);
            Assert.That(notifiedTags, Is.Zero);
        }

        private static (int First, int Second) Seed(Host host)
        {
            host.Initialize();
            Assert.That(host.Carrier.RegisterType(TypeKey), Is.Positive);
            Assert.That(host.Carrier.RegisterAttributeSet<Balance>(new Dictionary<string, double> { [ValueKey] = 10d },
                values => new Balance { Value = values[ValueKey] }), Is.True);
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var first = new CarrierPendingReference();
            var second = new CarrierPendingReference();
            var receipt = Queue(host,
                CarrierOperation.CreateCarrier(TypeKey, first), CarrierOperation.AddTrait(first, typeof(Balance)),
                CarrierOperation.CreateCarrier(TypeKey, second), CarrierOperation.AddTrait(second, typeof(Balance)));
            host.Runtime.EndFrame();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(receipt.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(receipt.Results[1].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(receipt.Results[2].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(receipt.Results[3].Status, Is.EqualTo(Status.Succeeded));
            return (receipt.Results[0].CarrierId, receipt.Results[2].CarrierId);
        }

        private static CarrierBatchReceipt Queue(Host host, params CarrierOperation[] operations)
        {
            var result = host.Carrier.Submit(operations);
            Assert.That(result.State, Is.EqualTo(CarrierBatchState.Queued));
            return result.Receipt;
        }

        private static CarrierOperation Atomic(params CarrierValueWrite[] writes) => CarrierOperation.ModifyValuesAtomically(writes);
        private static CarrierValueWrite Write(int id, string key, CarrierModifier[] modifiers) => new(new CarrierField(id, typeof(Balance), key), modifiers);
        private static CarrierModifier[] Add(double amount) => new[] { new CarrierModifier(CarrierModifierOperation.BaseAdd, amount) };

        private static (double, double) Values(Host host, int first, int second)
        {
            Assert.That(host.Carrier.TryGetValue(first, typeof(Balance), ValueKey, out var a), Is.True);
            Assert.That(host.Carrier.TryGetValue(second, typeof(Balance), ValueKey, out var b), Is.True);
            return (a, b);
        }

        private static double ReadStored(Host host, int id)
        {
            Assert.That(host.Carrier.TryBindStoredAttribute(id, typeof(Balance), ValueKey, out var attribute), Is.True);
            Assert.That(host.Carrier.TryGetStoredValue(attribute, out var value), Is.True);
            return value;
        }

        private sealed class Balance : IDataTrait
        {
            public string TraitTypeName => nameof(Balance);
            public double Value { get; set; }
            public IDataTrait Clone() => new Balance { Value = Value };
            public string ToJson() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            public void FromJson(string json) => Value = double.Parse(json, System.Globalization.CultureInfo.InvariantCulture);
        }

        private sealed class Host : Architecture
        {
            internal ECSRuntimeService Runtime { get; } = new();
            internal ECSCarrierService Carrier { get; }
            internal ECSTagService Tags { get; }

            public override string ArchitectureType => "ecs-atomic-test";

            internal Host()
            {
                Carrier = new ECSCarrierService(Runtime);
                Tags = new ECSTagService(Runtime);
            }

            protected override void RegisterComponents()
            {
                RegisterService(Runtime);
                RegisterService<ICarrierService>(Carrier);
                RegisterService<ITagService>(Tags);
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
            }
        }
    }
}
