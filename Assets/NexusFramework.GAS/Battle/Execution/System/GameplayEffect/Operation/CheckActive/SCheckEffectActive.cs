using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGCheckActivateEffect))]
    [DisableAutoCreation]
    public partial struct SCheckEffectActive : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<WipCheckActiveEffect>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CEffectInUsage>();
            state.RequireForUpdate<CDuration>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var context = BattleTags.GetFor(state.EntityManager);
            SingletonGameplayTagMap tagMap = default;
            if (context == null && !SystemAPI.TryGetSingleton<SingletonGameplayTagMap>(out tagMap)) return;

            using var ecb = new EntityCommandBuffer(Allocator.Temp);

            foreach (var (_,_,_, inUsage, ge) in
                     SystemAPI.Query<
                         RefRO<CEffectInstance>,
                         RefRO<WipCheckActiveEffect>,
                         RefRO<CDuration>,
                         RefRO<CEffectInUsage>
                     >().WithEntityAccess())
            {
                var resolved = state.EntityManager.HasComponent<CTriggeredCooldown>(ge);
                var active = resolved
                    ? state.EntityManager.GetComponentData<CTriggeredCooldown>(ge).Activates
                    : Allows(state.EntityManager, ge, inUsage.ValueRO.Target, context, tagMap);
                if (active) ecb.AddComponent<WipActivateEffect>(ge);
                else ecb.AddComponent<WipDeactivateEffect>(ge);
                if (resolved) ecb.RemoveComponent<CTriggeredCooldown>(ge);

                // 完成检查，移除标记组件
                ecb.RemoveComponent<WipCheckActiveEffect>(ge);
            }

            ecb.Playback(state.EntityManager);
        }

        internal static bool Allows(EntityManager manager, Entity effect, Entity target,
            BattleTags.Context context, in SingletonGameplayTagMap legacyMap) =>
            !manager.HasComponent<COngoingRequiredTags>(effect) ||
            BattleTags.EvaluateRequirement(manager, target, manager.GetComponentData<COngoingRequiredTags>(effect).requirement, context, legacyMap);

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {

        }
    }
}
