using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public abstract class GameplayEffectComponentConfig
    {
        public abstract void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge);
    }
}
