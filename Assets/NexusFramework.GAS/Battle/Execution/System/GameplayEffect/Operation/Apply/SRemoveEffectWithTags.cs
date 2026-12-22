using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGApplyEffect))]
    // 瞬时效果结算会移除驱散请求的实例标记；持续效果入列前只筛选已有项。
    [UpdateBefore(typeof(SGInstantEffect))]
    [UpdateBefore(typeof(SGDurationalEffect))]
    [DisableAutoCreation]
    public partial struct SRemoveEffectWithTags : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<SingletonGameplayTagMap>();
            state.RequireForUpdate<CRemoveEffectWithTags>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CEffectInUsage>();
            state.RequireForUpdate<WipApplyEffect>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var context = BattleTags.GetFor(manager);
            var tagMap = context == null ? SystemAPI.GetSingleton<SingletonGameplayTagMap>() : default;
            using var selected = new NativeHashSet<Entity>(16, Allocator.Temp);
            using var ecb = new EntityCommandBuffer(Allocator.Temp);

            foreach (var (inUsage, dispel) in SystemAPI.Query<RefRO<CEffectInUsage>>()
                         .WithAll<CEffectInstance, WipApplyEffect, CRemoveEffectWithTags>().WithEntityAccess())
            {
                var requirement = manager.GetComponentData<CRemoveEffectWithTags>(dispel).requirement;
                var effects = SystemAPI.GetBuffer<BGameplayEffect>(inUsage.ValueRO.Target);
                for (var i = effects.Length - 1; i >= 0; i--)
                {
                    var effect = effects[i].GameplayEffect;
                    if (effect == dispel || !manager.Exists(effect) || !manager.HasComponent<CEffectInstance>(effect) ||
                        manager.HasComponent<WipRemoveEffect>(effect) || manager.HasComponent<CEffectDestroy>(effect) ||
                        !tagMap.EffectEvaluateTagRequirement(manager, effect, requirement, context) || !selected.Add(effect))
                        continue;

                    if (!manager.HasComponent<WipDeactivateEffect>(effect)) ecb.AddComponent<WipDeactivateEffect>(effect);
                    ecb.AddComponent<WipRemoveEffect>(effect);
                }
            }

            ecb.Playback(manager);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }
    }
}
