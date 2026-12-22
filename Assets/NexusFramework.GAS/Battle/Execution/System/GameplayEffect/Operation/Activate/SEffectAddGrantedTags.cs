using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGActivateEffect))]
    [UpdateBefore(typeof(SActivateEnd))]
    [DisableAutoCreation]
    public partial struct SEffectAddGrantedTags : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<WipActivateEffect>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CEffectGrantedTags>();
            state.RequireForUpdate<CEffectInUsage>();
            state.RequireForUpdate<SingletonGameplayTagMap>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var context = BattleTags.GetFor(manager);
            var tagMap = SystemAPI.GetSingleton<SingletonGameplayTagMap>();
            using var commands = new EntityCommandBuffer(Allocator.Temp);
            using var effects = new NativeList<(Entity Target, Entity Effect)>(Allocator.Temp);
            foreach (var (usage, granted, effect) in SystemAPI.Query<RefRO<CEffectInUsage>, RefRO<CEffectGrantedTags>>()
                         .WithAll<CEffectInstance, WipActivateEffect>().WithEntityAccess())
            {
                var target = usage.ValueRO.Target;
                if (context != null)
                {
                    effects.Add((target, effect));
                    continue;
                }

                foreach (var tag in granted.ValueRO.tags)
                    if (!GasTagHelperManaged.HasTemporaryTag(manager, tagMap, target, effect, tag))
                        commands.AppendToBuffer(target, new BTemporaryTag { source = effect, tag = tag });
            }

            // 首次挂载生产标签可能新增缓冲，不能在 ECS 查询枚举期间执行。
            foreach (var (target, effect) in effects)
                foreach (var tag in manager.GetComponentData<CEffectGrantedTags>(effect).tags)
                    context.Add(manager, target, tag, effect);

            commands.Playback(manager);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {

        }
    }
}
