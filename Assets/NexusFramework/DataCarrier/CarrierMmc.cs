using System.Collections.Generic;

namespace NexusFramework.DataCarrier
{
    public enum CarrierModifierOperation
    {
        BaseOverride,
        BaseAdd,
        BaseSubtract,
        Multiply,
        Divide,
        FinalAdd,
        FinalSubtract,
        FinalOverride
    }

    public readonly struct CarrierModifier
    {
        public CarrierModifier(CarrierModifierOperation operation, double value)
        {
            Operation = operation;
            Value = value;
        }

        public CarrierModifierOperation Operation { get; }
        public double Value { get; }
    }

    public static class CarrierMmc
    {
        /// <summary>
        ///     按基础覆盖、基础加减、乘除、终值加减、终值覆盖的顺序求值。
        ///     阶段内沿用列表顺序，覆盖取最后一条；拒绝时 result 保持 currentValue。
        /// </summary>
        public static bool TryEvaluate(double currentValue, IReadOnlyList<CarrierModifier> modifiers, out double result)
        {
            result = currentValue;
            if (!IsFinite(currentValue) || modifiers == null)
                return false;

            var value = currentValue;
            double? finalOverride = null;
            var count = modifiers.Count;

            // 即使修改项随后被覆盖，也必须校验其操作和值。
            for (var i = 0; i < count; i++)
            {
                var modifier = modifiers[i];
                if (!IsFinite(modifier.Value))
                    return false;

                switch (modifier.Operation)
                {
                    case CarrierModifierOperation.BaseOverride:
                        value = modifier.Value;
                        break;
                    case CarrierModifierOperation.FinalOverride:
                        finalOverride = modifier.Value;
                        break;
                    case CarrierModifierOperation.Divide when modifier.Value == 0:
                        return false;
                    case CarrierModifierOperation.BaseAdd:
                    case CarrierModifierOperation.BaseSubtract:
                    case CarrierModifierOperation.Multiply:
                    case CarrierModifierOperation.Divide:
                    case CarrierModifierOperation.FinalAdd:
                    case CarrierModifierOperation.FinalSubtract:
                        break;
                    default:
                        return false;
                }
            }

            for (var i = 0; i < count; i++)
            {
                var modifier = modifiers[i];
                if (modifier.Operation == CarrierModifierOperation.BaseAdd)
                    value += modifier.Value;
                else if (modifier.Operation == CarrierModifierOperation.BaseSubtract)
                    value -= modifier.Value;
                else
                    continue;

                if (!IsFinite(value))
                    return false;
            }

            for (var i = 0; i < count; i++)
            {
                var modifier = modifiers[i];
                if (modifier.Operation == CarrierModifierOperation.Multiply)
                    value *= modifier.Value;
                else if (modifier.Operation == CarrierModifierOperation.Divide)
                    value /= modifier.Value;
                else
                    continue;

                if (!IsFinite(value))
                    return false;
            }

            for (var i = 0; i < count; i++)
            {
                var modifier = modifiers[i];
                if (modifier.Operation == CarrierModifierOperation.FinalAdd)
                    value += modifier.Value;
                else if (modifier.Operation == CarrierModifierOperation.FinalSubtract)
                    value -= modifier.Value;
                else
                    continue;

                if (!IsFinite(value))
                    return false;
            }

            result = finalOverride ?? value;
            return true;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
