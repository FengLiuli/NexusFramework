using System;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    /// <summary>把效果修饰器配置装配为当前实体独占的运行时实例。</summary>
    public sealed class MCConfModifiers : GameplayEffectComponentConfig
    {
        public ModifierSetting[] modifierSettings;

        /// <summary>逐项创建修饰器；未指定 MMC 时直接使用基础幅值。</summary>
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity effect)
        {
            var modifiers = new EffectModifier[modifierSettings.Length];
            for (var i = 0; i < modifierSettings.Length; i++)
            {
                var setting = modifierSettings[i];
                modifiers[i] = new EffectModifier
                {
                    AttrSetCode = setting.AttrSetCode,
                    AttrCode = setting.AttrCode,
                    Operation = setting.Operation,
                    Magnitude = setting.Magnitude,
                    // C# 直接配置可省略可选计算器，语义与空 MMCConfig 一致。
                    MMC = setting.MMC?.CreateMmc()
                };
            }
            entityManager.AddComponentObject(effect, new MCModifiers(modifiers));
        }
    }

    [Serializable]
    public struct ModifierSetting
    {
        public int AttrSetCode;
        public int AttrCode;
        public GEOperation Operation;
        public float Magnitude;
        public MMCConfig MMC;
    }
}
