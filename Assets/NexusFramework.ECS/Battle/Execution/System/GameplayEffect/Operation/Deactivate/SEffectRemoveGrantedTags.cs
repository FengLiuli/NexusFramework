using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGDeactivateEffect))]
    [UpdateBefore(typeof(SDeactivateEnd))]
    [DisableAutoCreation]
    public partial struct SEffectRemoveGrantedTags : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<WipDeactivateEffect>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CEffectGrantedTags>();
            state.RequireForUpdate<CEffectInUsage>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            using var effects = new NativeList<(Entity Target, Entity Effect)>(Allocator.Temp);
            foreach (var (usage, effect) in SystemAPI.Query<RefRO<CEffectInUsage>>()
                         .WithAll<CEffectInstance, WipDeactivateEffect, CEffectGrantedTags>().WithEntityAccess())
                effects.Add((usage.ValueRO.Target, effect));

            foreach (var (target, effect) in effects)
                CleanupAbilityHelper.RemoveSourcedTags(manager, target, effect);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {

        }
    }
}
