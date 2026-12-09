using System.Collections.Generic;

namespace NexusFramework.DataCarrier
{
    public interface IMMCUtility : IUtility
    {
        bool TryEvaluate(double currentValue, IReadOnlyList<CarrierModifier> modifiers, out double result);
    }

    #region 数值修改项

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

    #endregion
}
