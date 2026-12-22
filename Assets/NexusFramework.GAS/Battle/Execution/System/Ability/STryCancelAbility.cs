using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    /// <summary>消费取消请求，清理活跃技能自身授予的标签后再执行取消回调。</summary>
    [DisableAutoCreation]
    [UpdateInGroup(typeof(SGAbility))]
    [UpdateAfter(typeof(STryActivateAbility))]
    public partial struct STryCancelAbility : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CAbilityInTryCancel>();
        }

        /// <summary>先收集待取消的活跃技能，退出查询并清理所有来源后再交还项目逻辑。</summary>
        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var timer = SystemAPI.GetSingleton<GlobalTimer>();
            using var commands = new EntityCommandBuffer(Allocator.Temp);
            using var pending = new NativeList<Entity>(Allocator.Temp);
            foreach (var (_, ability) in SystemAPI.Query<RefRO<CAbilityInTryCancel>>().WithEntityAccess())
            {
                if (manager.HasComponent<CAbilityActive>(ability))
                {
                    commands.RemoveComponent<CAbilityActive>(ability);
                    pending.Add(ability);
                }
                commands.RemoveComponent<CAbilityInTryCancel>(ability);
            }

            // 最后一个来源被移除时会删除根的标签缓冲，必须在查询结束后操作。
            CleanupAbilityHelper.RemoveActivationTags(manager, pending);
            commands.Playback(manager);
            foreach (var ability in pending)
                if (manager.HasComponent<MCAbilityLogic>(ability))
                    manager.GetComponentObject<MCAbilityLogic>(ability)?.logic?.CancelAbility(timer);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }
    }
}
