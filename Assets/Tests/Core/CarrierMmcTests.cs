using System;
using NexusFramework.DataCarrier;
using NUnit.Framework;
using Operation = NexusFramework.DataCarrier.CarrierModifierOperation;

namespace NexusFramework.Core.Tests
{
    [Serializable]
    public sealed class MixedNumericTrait : DataTrait
    {
        public string Title = "Example";
        public int Level = 1;
        public System.Collections.Generic.List<int> Items = new() { 7 };
        public NumericData Power = new(100);
        [NumericRange(0, 100)] public NumericData Energy = new(90);
    }

    [TestFixture]
    public class CarrierNumericTests
    {
        private BaseCarrierService service;
        private CoreTestArchitecture host;
        private static CarrierModifier Add(double value) => new(Operation.BaseAdd, value);
        private static CarrierField Power(int id) => new(id, typeof(MixedNumericTrait), nameof(MixedNumericTrait.Power));
        private CarrierField Create(double value = 100)
        {
            var id = service.CreateCarrier("test:worker");
            Assert.That(service.AddFixtureTrait(id, new MixedNumericTrait { Power = new NumericData(value) }), Is.True);
            return Power(id);
        }
        private bool Apply(CarrierField field, params CarrierModifier[] items) =>
            service.ModifyValue(field.Target.CarrierId, field.TraitType, field.Key, items);
        private void Check(CarrierField field, double basis, double current)
        {
            Assert.That(service.TryGetNumeric(field, out var actual), Is.True);
            Assert.That((actual.BaseValue, actual.CurrentValue), Is.EqualTo((basis, current)));
            Assert.That(service.TryGetValue(field.Target.CarrierId, field.TraitType, field.Key, out var value), Is.True);
            Assert.That(value, Is.EqualTo(current));
        }

        [SetUp] public void Start() => host = CarrierTestHost.Start(out service);
        [TearDown] public void Stop() => host.Shutdown();

        [Test]
        public void EquipmentAndUpgrade_KeepDetachedValuesAndRestoreOnlyBase()
        {
            var field = Create();
            var id = field.Target.CarrierId;
            var other = Create();
            Check(field, 100, 100);
            Assert.That(service.AddContribution(field, "test:ring", Add(20)), Is.True);
            Assert.That(service.AddContribution(field, "test:ring", Add(20)), Is.False);
            Check(field, 100, 120);
            var copy = service.GetTrait<MixedNumericTrait>(id);
            copy.Items.Clear();
            copy.Level++;
            var roundTrip = (MixedNumericTrait)copy.Clone();
            Assert.That((roundTrip.Power.BaseValue, roundTrip.Power.CurrentValue), Is.EqualTo((100d, 120d)));
            Assert.That(service.GetTrait<MixedNumericTrait>(id).Items, Is.EqualTo(new[] { 7 }));
            Assert.That(service.GetTrait<MixedNumericTrait>(other.Target.CarrierId).Level, Is.EqualTo(1));
            Assert.That(service.ModifyValue(id, field.TraitType, "Level", new[] { Add(1) }), Is.False);
            Assert.That(service.AddTrait<MixedNumericTrait>(id), Is.False);
            var restored = Power(service.DeserializeCarrier(service.SerializeCarrier(id)));
            Check(restored, 100, 100);
            Assert.That(service.AddContribution(restored, "test:ring", Add(20)), Is.True);
            Check(restored, 100, 120);
            Assert.That(service.RemoveContribution(restored, "test:ring"), Is.True);
            Check(restored, 100, 100);
            Assert.That(Apply(field, Add(10)), Is.True);
            Assert.That(service.Recalculate(field), Is.True);
            Check(field, 110, 130);
            Assert.That(service.SetContributionActive(field, "test:ring", false), Is.True);
            Check(field, 110, 110);
            Assert.That(service.SetContributionActive(field, "test:ring", true), Is.True);
            Check(field, 110, 130);
            Assert.That(service.RemoveContribution(field, "test:ring"), Is.True);
            Check(field, 110, 110);
            Check(other, 100, 100);
            Check(Create(), 100, 100);
        }

        [TestCase(NumericRefresh.Capture, 250, 250)]
        [TestCase(NumericRefresh.Dynamic, 250, 300)]
        [TestCase(NumericRefresh.Automatic, 300, 300)]
        public void InputPolicy_SeparatesReadFromTrigger(NumericRefresh refresh, double next, double forced)
        {
            var a = Create();
            var b = Create(200);
            var input = new NumericInput(a, NumericValueKind.Base, refresh);
            Assert.That(service.AddContribution(b, "test:boost", Add(.5), input), Is.True);
            Check(b, 200, 250);
            Assert.That(Apply(a, Add(100)), Is.True);
            Check(b, 200, next);
            Assert.That(service.Recalculate(b), Is.True);
            Check(b, 200, forced);
            Assert.That(service.RemoveContribution(b, "test:boost"), Is.True);
            Assert.That(Apply(a, Add(1)), Is.True);
            Check(b, 200, 200);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Chain_RejectsCyclesAndReleasesInputBeforeReuse(bool destroy)
        {
            var a = Create(40);
            var b = Create();
            var c = Create();
            NumericInput Current(CarrierField f) => new(f, NumericValueKind.Current, NumericRefresh.Automatic);
            Assert.That(service.AddContribution(c, "test:b", Add(1), Current(b)), Is.True);
            Assert.That(service.AddContribution(b, "test:a", Add(.5), Current(a)), Is.True);
            Assert.That(service.AddContribution(a, "test:self", Add(1), Current(a)), Is.False);
            Assert.That(service.AddContribution(a, "test:cycle", Add(1), Current(c)), Is.False);
            Check(b, 100, 120);
            Check(c, 100, 220);
            Assert.That(service.AddContribution(a, "test:ring", Add(20)), Is.True);
            Check(c, 100, 230);
            var id = a.Target.CarrierId;
            if (destroy) { Assert.That(service.DestroyCarrier(id), Is.True); Create(99); }
            else { Assert.That(service.RemoveTrait<MixedNumericTrait>(id), Is.True); Assert.That(service.AddTrait<MixedNumericTrait>(id), Is.True); }
            Check(b, 100, 100);
            Check(c, 100, 200);
        }

        [Test]
        public void ReachableGraph_OrdersParallelAndDynamicPathsWithoutWaitingForExternalInputs()
        {
            var a = Create();
            var b = Create();
            var target = Create();
            var external = Create();
            NumericInput Read(CarrierField f, NumericRefresh mode = NumericRefresh.Automatic) =>
                new(f, NumericValueKind.Current, mode);
            Assert.That(service.AddContribution(target, "test:direct", Add(1), Read(a)), Is.True);
            Assert.That(service.AddContribution(target, "test:external", Add(1), Read(external)), Is.True);
            Assert.That(service.AddContribution(b, "test:first", Add(.5), Read(a)), Is.True);
            Assert.That(service.AddContribution(b, "test:second", Add(.5), Read(a)), Is.True);
            Assert.That(service.AddContribution(target, "test:dynamic", Add(1), Read(b, NumericRefresh.Dynamic)), Is.True);
            Assert.That(Apply(a, Add(10)), Is.True);
            Check(b, 100, 210);
            Check(target, 100, 520);
            Assert.That(service.RemoveContribution(target, "test:direct"), Is.True);
            Assert.That(Apply(a, Add(10)), Is.True);
            Check(b, 100, 220);
            Check(target, 100, 410);
            Assert.That(Apply(external, Add(1)), Is.True);
            Check(target, 100, 421);
        }

        [Test]
        public void RejectedTopologyAndDisabledSource_PreserveOnlyCommittedTriggers()
        {
            var a = Create();
            var b = Create();
            NumericInput Read(CarrierField f) => new(f, NumericValueKind.Base, NumericRefresh.Automatic);
            Assert.That(service.AddContribution(b, "test:a", Add(1), Read(a)), Is.True);
            Assert.That(service.AddContribution(a, "test:cycle", Add(1), Read(b)), Is.False);
            Assert.That(service.AddContribution(b, "test:bad", new CarrierModifier(Operation.Divide, 0), Read(a)), Is.False);
            Assert.That(Apply(a, Add(1)), Is.True);
            Check(b, 100, 201);
            Assert.That(service.SetContributionActive(b, "test:a", false), Is.True);
            Assert.That(service.AddContribution(a, "test:cycle", Add(1), Read(b)), Is.False);
            Assert.That(Apply(a, Add(1)), Is.True);
            Check(b, 100, 100);
            Assert.That(service.SetContributionActive(b, "test:a", true), Is.True);
            Assert.That(Apply(a, Add(1)), Is.True);
            Check(b, 100, 203);
        }

        [Test]
        public void MultipleSources_DistinguishBaseAndCurrentAndLeaveSpentValueAlone()
        {
            var source = Create();
            var target = Create(200);
            var input = new NumericInput(source, NumericValueKind.Base, NumericRefresh.Automatic);
            Assert.That(service.AddContribution(target, "test:base", Add(.5), input), Is.True);
            Assert.That(service.AddContribution(target, "test:bonus", Add(10)), Is.True);
            Assert.That(service.AddContribution(source, "test:ring", Add(100)), Is.True);
            Check(target, 200, 260);
            Assert.That(Apply(target, Add(-7)), Is.True);
            Assert.That(service.RemoveContribution(target, "test:base"), Is.True);
            Check(target, 193, 203);
            Assert.That(service.RemoveContribution(target, "test:bonus"), Is.True);
            Check(target, 193, 193);
        }

        private sealed class ReentrantModifiers : System.Collections.Generic.IReadOnlyList<CarrierModifier>
        {
            public Action OnRead;
            public int Count
            {
                get
                {
                    var callback = OnRead;
                    OnRead = null;
                    callback?.Invoke();
                    return 1;
                }
            }
            public CarrierModifier this[int index] => Add(10);
            public System.Collections.Generic.IEnumerator<CarrierModifier> GetEnumerator() { yield return this[0]; }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        [Test]
        public void ReplaceDuringInputRead_DoesNotWriteOldRequestToNewTrait()
        {
            var field = Create(30);
            var id = field.Target.CarrierId;
            Assert.That(service.AddContribution(Create(), "test:other", Add(1)), Is.True);
            var items = new ReentrantModifiers { OnRead = () =>
            {
                Assert.That(service.RemoveTrait<MixedNumericTrait>(id), Is.True);
                Assert.That(service.AddTrait<MixedNumericTrait>(id), Is.True);
            } };
            Assert.That(service.ModifyValue(id, field.TraitType, field.Key, items), Is.False);
            Check(field, 100, 100);
        }

        [Test]
        public void OverflowAfterWithdrawal_RejectsInvalidStateWithoutPartialRemoval()
        {
            var a = Create();
            var b = Create();
            var maximum = new CarrierModifier(Operation.BaseOverride, double.MaxValue);
            Assert.That(Apply(a, maximum), Is.True);
            Assert.That(Apply(b, maximum), Is.True);
            var input = new NumericInput(a, NumericValueKind.Base, NumericRefresh.Automatic);
            Assert.That(service.AddContribution(b, "test:offset", Add(-1), input), Is.True);
            Assert.That(service.AddContribution(b, "test:extra", Add(double.MaxValue)), Is.True);
            Assert.That(service.DestroyCarrier(a.Target.CarrierId), Is.False);
            Check(a, double.MaxValue, double.MaxValue);
            Check(b, double.MaxValue, double.MaxValue);
            Assert.That(service.RemoveContribution(b, "test:extra"), Is.True);
            Check(b, double.MaxValue, 0);
            Assert.That(service.DestroyCarrier(a.Target.CarrierId), Is.True);
            Check(b, double.MaxValue, double.MaxValue);
        }

        [Test]
        public void PrecisionOrderClampAndInvalidRequests()
        {
            var field = Create(16777216);
            Assert.That(Apply(field, Add(1)), Is.True);
            Check(field, 16777217, 16777217);
            var energy = new CarrierField(field.Target, field.TraitType, "Energy");
            Assert.That(Apply(energy, Add(20), Add(-10)), Is.True);
            Check(energy, 100, 100);
            Assert.That(Apply(energy, Add(20)), Is.True);
            Assert.That(Apply(energy, Add(-10)), Is.True);
            Check(energy, 90, 90);
            var twice = new CarrierModifier(Operation.Multiply, 2);
            var pre = Create();
            Assert.That(Apply(pre, twice, Add(20)), Is.True);
            Check(pre, 240, 240);
            var post = Create();
            Assert.That(Apply(post, twice, new CarrierModifier(Operation.FinalAdd, 20)), Is.True);
            Assert.That(Apply(post, Add(10), new CarrierModifier(Operation.Divide, 0)), Is.False);
            Assert.That(service.AddContribution(post, "test:bad", Add(double.NaN)), Is.False);
            Assert.That(Apply(post, Add(double.PositiveInfinity)), Is.False);
            Check(post, 220, 220);
        }
    }

    [TestFixture]
    public class CarrierMmcTests
    {
        private static readonly IMMCUtility Mmc = new MMCUtility();
        [Test]
        public void TryEvaluate_InterleavedOperations_UsesStageOrder()
        {
            var modifiers = new[]
            {
                new CarrierModifier(Operation.FinalSubtract, 4),
                new CarrierModifier(Operation.Multiply, 3),
                new CarrierModifier(Operation.BaseSubtract, 1),
                new CarrierModifier(Operation.FinalAdd, 6),
                new CarrierModifier(Operation.Divide, 2),
                new CarrierModifier(Operation.BaseAdd, 5),
                new CarrierModifier(Operation.BaseOverride, 10)
            };

            Assert.That(Mmc.TryEvaluate(100, modifiers, out var result), Is.True);
            Assert.That(result, Is.EqualTo(23d));
        }

        [TestCase(Operation.BaseAdd, Operation.BaseSubtract)]
        [TestCase(Operation.FinalAdd, Operation.FinalSubtract)]
        public void TryEvaluate_AddSubtract_UsesSubmissionOrder(Operation add, Operation subtract)
        {
            // 2^53 + 1 会舍入为 2^53；先减后加则得到 1。
            const double currentValue = 9007199254740992d;
            var increment = new CarrierModifier(add, 1);
            var decrement = new CarrierModifier(subtract, currentValue);

            Assert.That(Mmc.TryEvaluate(currentValue, new[] { increment, decrement }, out var first), Is.True);
            Assert.That(first, Is.EqualTo(0d));
            Assert.That(Mmc.TryEvaluate(currentValue, new[] { decrement, increment }, out var second), Is.True);
            Assert.That(second, Is.EqualTo(1d));
        }

        [Test]
        public void TryEvaluate_MultiplyDivide_UsesSubmissionOrder()
        {
            var multiply = new CarrierModifier(Operation.Multiply, 2);
            var divide = new CarrierModifier(Operation.Divide, 2);

            Assert.That(Mmc.TryEvaluate(double.MaxValue, new[] { divide, multiply }, out var result), Is.True);
            Assert.That(result, Is.EqualTo(double.MaxValue));
            AssertRejected(double.MaxValue, multiply, divide);
        }

        [Test]
        public void TryEvaluate_BaseOverrides_UsesLastOverrideBeforeArithmetic()
        {
            var modifiers = new[]
            {
                new CarrierModifier(Operation.BaseOverride, 9),
                new CarrierModifier(Operation.BaseAdd, 2),
                new CarrierModifier(Operation.BaseOverride, 0)
            };

            Assert.That(Mmc.TryEvaluate(100, modifiers, out var result), Is.True);
            Assert.That(result, Is.EqualTo(2d));
        }

        [Test]
        public void TryEvaluate_FinalOverrides_UsesLastOverrideAfterArithmetic()
        {
            var modifiers = new[]
            {
                new CarrierModifier(Operation.FinalOverride, 9),
                new CarrierModifier(Operation.FinalOverride, 0),
                new CarrierModifier(Operation.FinalAdd, 2)
            };

            Assert.That(Mmc.TryEvaluate(100, modifiers, out var result), Is.True);
            Assert.That(result, Is.EqualTo(0d));
        }

        [Test]
        public void TryEvaluate_ConsecutiveCalls_UsePreviousResultAsNewStart()
        {
            var firstModifiers = new[]
            {
                new CarrierModifier(Operation.BaseAdd, 10),
                new CarrierModifier(Operation.Multiply, 2)
            };
            var secondModifiers = new[] { new CarrierModifier(Operation.BaseAdd, 5) };

            Assert.That(Mmc.TryEvaluate(100, firstModifiers, out var first), Is.True);
            Assert.That(first, Is.EqualTo(220d));
            Assert.That(Mmc.TryEvaluate(first, secondModifiers, out var second), Is.True);
            Assert.That(second, Is.EqualTo(225d));
        }

        [TestCase(0d)]
        [TestCase(13d)]
        public void TryEvaluate_EmptyModifiers_PreservesCurrentValue(double currentValue)
        {
            Assert.That(Mmc.TryEvaluate(currentValue, Array.Empty<CarrierModifier>(), out var result), Is.True);
            Assert.That(result, Is.EqualTo(currentValue));
        }

        [Test]
        public void TryEvaluate_ZeroMultiplier_IsValid()
        {
            var modifiers = new[] { new CarrierModifier(Operation.Multiply, 0) };

            Assert.That(Mmc.TryEvaluate(13, modifiers, out var result), Is.True);
            Assert.That(result, Is.EqualTo(0d));
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void TryEvaluate_NonFiniteCurrentValue_IsRejectedEvenWhenOverridden(double currentValue)
        {
            AssertRejected(currentValue, new CarrierModifier(Operation.BaseOverride, 2));
        }

        [TestCase(Operation.BaseOverride, double.NaN)]
        [TestCase(Operation.FinalOverride, double.PositiveInfinity)]
        [TestCase(Operation.BaseAdd, double.NegativeInfinity)]
        public void TryEvaluate_NonFiniteModifier_IsRejectedEvenWhenOverridden(Operation operation, double value)
        {
            AssertRejected(17,
                new CarrierModifier(operation, value),
                new CarrierModifier(Operation.BaseOverride, 2),
                new CarrierModifier(Operation.FinalOverride, 3));
        }

        [TestCase(0L)]
        [TestCase(long.MinValue)]
        public void TryEvaluate_DivisionByEitherSignedZero_IsRejected(long divisorBits)
        {
            AssertRejected(17,
                new CarrierModifier(Operation.BaseAdd, 2),
                new CarrierModifier(Operation.Divide, BitConverter.Int64BitsToDouble(divisorBits)),
                new CarrierModifier(Operation.FinalOverride, 3));
        }

        [TestCase(-1)]
        [TestCase(8)]
        public void TryEvaluate_UnknownOperation_IsRejected(int operation)
        {
            AssertRejected(17, new CarrierModifier(Operation.BaseAdd, 2), new CarrierModifier((Operation)operation, 1));
        }

        [TestCase(Operation.BaseAdd, double.MaxValue)]
        [TestCase(Operation.BaseSubtract, -double.MaxValue)]
        [TestCase(Operation.Multiply, 2d)]
        [TestCase(Operation.Divide, 0.5d)]
        [TestCase(Operation.FinalAdd, double.MaxValue)]
        [TestCase(Operation.FinalSubtract, -double.MaxValue)]
        public void TryEvaluate_IntermediateOverflow_IsRejectedEvenWithFinalOverride(Operation operation, double operand)
        {
            AssertRejected(17,
                new CarrierModifier(Operation.BaseOverride, double.MaxValue),
                new CarrierModifier(operation, operand),
                new CarrierModifier(Operation.FinalOverride, 3));
        }

        [Test]
        public void TryEvaluate_NullModifiers_IsRejected()
        {
            AssertRejected(17, null);
        }

        private static void AssertRejected(double currentValue, params CarrierModifier[] modifiers)
        {
            Assert.That(Mmc.TryEvaluate(currentValue, modifiers, out var result), Is.False);
            Assert.That(result.Equals(currentValue), Is.True);
        }
    }
}
