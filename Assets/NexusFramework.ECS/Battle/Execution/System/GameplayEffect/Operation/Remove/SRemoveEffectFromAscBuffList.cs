using Unity.Burst;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGRemoveEffect))]
    [UpdateBefore(typeof(SEffectRemoveEnd))]
    [DisableAutoCreation]
    public partial struct SRemoveEffectFromAscBuffList : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<WipRemoveEffect>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CEffectInUsage>();
            state.RequireForUpdate<CDuration>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (inUsage, effect) in SystemAPI.Query<RefRO<CEffectInUsage>>()
                         .WithAll<CEffectInstance, WipRemoveEffect, CDuration>().WithEntityAccess())
            {
                var effects = SystemAPI.GetBuffer<BGameplayEffect>(inUsage.ValueRO.Target);
                for (var i = effects.Length - 1; i >= 0; i--)
                {
                    if (effects[i].GameplayEffect != effect) continue;
                    // 缓冲删除不改变实体结构。查询顺序与缓冲顺序无关，不能缓存旧索引。
                    effects.RemoveAt(i);
                    break;
                }
            }
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }
    }
}
