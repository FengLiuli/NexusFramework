using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public sealed class ConfStacking : GameplayEffectComponentConfig
    {
        public EffectStackType StackType;
        public int StackingCode;
        public int LimitCount;
        public EffectDurationRefreshPolicy EffectDurationRefreshPolicy;
        public EffectPeriodResetPolicy EffectPeriodResetPolicy;
        public EffectExpirationPolicy EffectExpirationPolicy;
        public bool denyOverflowApplication;
        public bool clearStackOnOverflow;
        public GameplayEffectComponentConfig[][] overflowEffects;

        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity effect)
        {
            var prototypes = new NativeArray<Entity>(overflowEffects.Length, Allocator.Persistent);
            for (var i = 0; i < prototypes.Length; i++)
                prototypes[i] = GEConfigHelper.CreateGameplayEffectEntity(entityManager, overflowEffects[i]);

            entityManager.AddComponentData(effect, new CStacking
            {
                StackType = StackType,
                StackingCode = StackingCode,
                LimitCount = LimitCount,
                EffectDurationRefreshPolicy = EffectDurationRefreshPolicy,
                EffectPeriodResetPolicy = EffectPeriodResetPolicy,
                EffectExpirationPolicy = EffectExpirationPolicy,
                denyOverflowApplication = denyOverflowApplication,
                clearStackOnOverflow = clearStackOnOverflow,
                overflowEffects = prototypes
            });
        }
    }
}
