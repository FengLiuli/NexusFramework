using System;
using NexusFramework.DataCarrier;
using NUnit.Framework;
using Operation = NexusFramework.DataCarrier.CarrierModifierOperation;

namespace NexusFramework.Core.Tests
{
    [TestFixture]
    public class CarrierMmcTests
    {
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

            Assert.That(CarrierMmc.TryEvaluate(100, modifiers, out var result), Is.True);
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

            Assert.That(CarrierMmc.TryEvaluate(currentValue, new[] { increment, decrement }, out var first), Is.True);
            Assert.That(first, Is.EqualTo(0d));
            Assert.That(CarrierMmc.TryEvaluate(currentValue, new[] { decrement, increment }, out var second), Is.True);
            Assert.That(second, Is.EqualTo(1d));
        }

        [Test]
        public void TryEvaluate_MultiplyDivide_UsesSubmissionOrder()
        {
            var multiply = new CarrierModifier(Operation.Multiply, 2);
            var divide = new CarrierModifier(Operation.Divide, 2);

            Assert.That(CarrierMmc.TryEvaluate(double.MaxValue, new[] { divide, multiply }, out var result), Is.True);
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

            Assert.That(CarrierMmc.TryEvaluate(100, modifiers, out var result), Is.True);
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

            Assert.That(CarrierMmc.TryEvaluate(100, modifiers, out var result), Is.True);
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

            Assert.That(CarrierMmc.TryEvaluate(100, firstModifiers, out var first), Is.True);
            Assert.That(first, Is.EqualTo(220d));
            Assert.That(CarrierMmc.TryEvaluate(first, secondModifiers, out var second), Is.True);
            Assert.That(second, Is.EqualTo(225d));
        }

        [TestCase(0d)]
        [TestCase(13d)]
        public void TryEvaluate_EmptyModifiers_PreservesCurrentValue(double currentValue)
        {
            Assert.That(CarrierMmc.TryEvaluate(currentValue, Array.Empty<CarrierModifier>(), out var result), Is.True);
            Assert.That(result, Is.EqualTo(currentValue));
        }

        [Test]
        public void TryEvaluate_ZeroMultiplier_IsValid()
        {
            var modifiers = new[] { new CarrierModifier(Operation.Multiply, 0) };

            Assert.That(CarrierMmc.TryEvaluate(13, modifiers, out var result), Is.True);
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
            Assert.That(CarrierMmc.TryEvaluate(currentValue, modifiers, out var result), Is.False);
            Assert.That(result.Equals(currentValue), Is.True);
        }
    }
}
