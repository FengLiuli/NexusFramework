using System;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public class MCModifiers:IComponentData
    {
        public EffectModifier[] Modifiers;
        
        public MCModifiers(EffectModifier[] modifiers)
        {
            Modifiers = modifiers;
        }
        
        public MCModifiers()
        {
        }
    }

    public struct EffectModifier
    {
        public int AttrSetCode;
        public int AttrCode;
        public GEOperation Operation;
        public float Magnitude;
        public ModMagnitudeCalculationBase MMC;
        
        public float Apply(MmcContext mmcContext, float currentValue)
        {
            var magnitude = MMC != null
                ? MMC.CalculateMagnitude(mmcContext, Magnitude)
                : Magnitude;
            return Operation switch  
            {  
                GEOperation.Add      => currentValue + magnitude,  
                GEOperation.Minus    => currentValue - magnitude,  
                GEOperation.Multiply => currentValue * magnitude,  
                GEOperation.Divide   => currentValue / magnitude,  
                GEOperation.Override => magnitude,  
                _                    => throw new ArgumentOutOfRangeException()  
            };  
        }
    }
}