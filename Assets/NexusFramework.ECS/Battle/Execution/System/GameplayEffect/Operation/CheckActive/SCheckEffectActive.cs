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
                var asc = inUsage.ValueRO.Target;
                var hasRequirement = state.EntityManager.HasComponent<COngoingRequiredTags>(ge);

                if (hasRequirement)
                {
                    var requirement = state.EntityManager.GetComponentData<COngoingRequiredTags>(ge).requirement;

                    if (BattleTags.EvaluateRequirement(state.EntityManager, asc, requirement, context, tagMap))
                    {
                        // 分配到激活阶段 Activate Effect
                        ecb.AddComponent<WipActivateEffect>(ge);
                    }
                    else
                    {
                        // 分配到失活阶段 Deactivate Effect
                        ecb.AddComponent<WipDeactivateEffect>(ge);
                    }
                }
                else
                {
                    // 分配到激活阶段 Activate Effect
                    ecb.AddComponent<WipActivateEffect>(ge);
                }

                // 完成检查，移除标记组件
                ecb.RemoveComponent<WipCheckActiveEffect>(ge);
            }

            ecb.Playback(state.EntityManager);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {

        }
    }
}
