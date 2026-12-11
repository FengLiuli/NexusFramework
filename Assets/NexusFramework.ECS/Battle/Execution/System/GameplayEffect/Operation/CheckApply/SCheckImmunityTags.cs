using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGCheckApplyEffect))]
    [UpdateBefore(typeof(SCheckApplyEnd))]
    [DisableAutoCreation]
    public partial struct SCheckImmunityTags : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CEffectImmunityTags>();
            state.RequireForUpdate<CEffectInUsage>();
            state.RequireForUpdate<WipCheckApplyEffect>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var context = BattleTags.GetFor(state.EntityManager);
            SingletonGameplayTagMap tagMap = default;
            if (context == null && !SystemAPI.TryGetSingleton<SingletonGameplayTagMap>(out tagMap)) return;

            using var ecb = new EntityCommandBuffer(Allocator.Temp);

            foreach (var (_, _, inUsage, ge) in
                     SystemAPI.Query<
                         RefRO<CEffectInstance>,
                         RefRO<WipCheckApplyEffect>,
                         RefRO<CEffectInUsage>
                     >().WithAll<CEffectImmunityTags>().WithEntityAccess())
            {
                var asc = inUsage.ValueRO.Target;
                var requirement = state.EntityManager.GetComponentData<CEffectImmunityTags>(ge).requirement;

                if (!BattleTags.EvaluateRequirement(state.EntityManager, asc, requirement, context, tagMap)) continue;

                ecb.RemoveComponent<CEffectInstance>(ge);
                ecb.AddComponent<CEffectDestroy>(ge);
                // TODO 触发免疫Cue

            }

            ecb.Playback(state.EntityManager);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {

        }
    }
}
