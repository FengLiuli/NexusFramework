using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public abstract class AbilityComponentConfig
    {
        public abstract void LoadToGameplayAbilityEntity(EntityManager entityManager, Entity ability);
    }
}
