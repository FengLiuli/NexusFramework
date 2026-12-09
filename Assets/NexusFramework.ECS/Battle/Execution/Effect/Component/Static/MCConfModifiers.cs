using System;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public sealed class MCConfModifiers : GameplayEffectComponentConfig
    {
        public ModifierSetting[] modifierSettings;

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
                    MMC = setting.MMC.CreateMmc()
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
