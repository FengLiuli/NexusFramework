using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public sealed class ConfDuration : GameplayEffectComponentConfig
    {
        public int duration;
        public TimeUnit timeUnit;
        public bool ResetStartTimeWhenActivated;
        public bool StopTickWhenDeactivated;

        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity effect)
        {
            entityManager.AddComponentData(effect, new CDuration
            {
                duration = duration,
                timeUnit = timeUnit,
                ResetStartTimeWhenActivated = ResetStartTimeWhenActivated,
                StopTickWhenDeactivated = StopTickWhenDeactivated
            });
        }
    }
}
