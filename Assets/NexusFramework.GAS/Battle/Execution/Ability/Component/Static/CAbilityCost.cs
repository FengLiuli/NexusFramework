using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public struct CAbilityCost : IComponentData
    {
        public Entity ProtoGameplayEffectCost;
    }
    
    public sealed class ConfAbilityCost:AbilityComponentConfig
    {
        public GameplayEffectComponentConfig[] CostComponentConfigs;
        
        public override void LoadToGameplayAbilityEntity(EntityManager entityManager, Entity ability)
        {
            entityManager.AddComponent<CAbilityCost>(ability);
            entityManager.SetComponentData(ability, new CAbilityCost
            {
                ProtoGameplayEffectCost = GEConfigHelper.CreateGameplayEffectEntity(entityManager, CostComponentConfigs)
            });
        }
    }
}