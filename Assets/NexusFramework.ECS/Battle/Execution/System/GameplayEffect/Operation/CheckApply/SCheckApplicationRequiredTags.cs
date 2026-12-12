﻿using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGCheckApplyEffect))]
    [UpdateBefore(typeof(SCheckApplyEnd))]
    [DisableAutoCreation]
    public partial struct SCheckApplicationRequiredTags : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CApplicationRequiredTags>();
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
                     >().WithAll<CApplicationRequiredTags>().WithEntityAccess())
            {
                if (state.EntityManager.HasComponent<CTriggeredCooldown>(ge) ||
                    Allows(state.EntityManager, ge, inUsage.ValueRO.Target, context, tagMap)) continue;
                ecb.RemoveComponent<CEffectInstance>(ge);
                ecb.AddComponent<CEffectDestroy>(ge);
            }

            ecb.Playback(state.EntityManager);
        }

        internal static bool Allows(EntityManager manager, Entity effect, Entity target,
            BattleTags.Context context, in SingletonGameplayTagMap legacyMap) =>
            !manager.HasComponent<CApplicationRequiredTags>(effect) ||
            BattleTags.EvaluateRequirement(manager, target, manager.GetComponentData<CApplicationRequiredTags>(effect).requirement, context, legacyMap);

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {

        }
    }
}
