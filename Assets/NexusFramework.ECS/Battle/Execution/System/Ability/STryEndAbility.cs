using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    /// <summary>消费正常结束请求，已被取消的技能不会再次执行结束回调。</summary>
    [UpdateInGroup(typeof(SGAbility))]
    [UpdateAfter(typeof(STryCancelAbility))]
    [DisableAutoCreation]
    public partial struct STryEndAbility : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CAbilityInTryEnd>();
        }

        /// <summary>退出查询后按技能来源清理激活标签，播放状态变更后再执行项目回调。</summary>
        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var timer = SystemAPI.GetSingleton<GlobalTimer>();
            using var commands = new EntityCommandBuffer(Allocator.Temp);
            using var pending = new NativeList<Entity>(Allocator.Temp);
            foreach (var (_, _, ability) in SystemAPI.Query<RefRO<CAbilityInTryEnd>, RefRO<CAbilityBaseInfo>>().WithEntityAccess())
            {
                if (manager.HasComponent<CAbilityActive>(ability))
                {
                    commands.RemoveComponent<CAbilityActive>(ability);
                    pending.Add(ability);
                }
                commands.RemoveComponent<CAbilityInTryEnd>(ability);
            }

            // 回调可能创建或销毁实体，不能在标签清理和状态变更之间调用。
            CleanupAbilityHelper.RemoveActivationTags(manager, pending);
            commands.Playback(manager);
            foreach (var ability in pending)
                if (manager.HasComponent<MCAbilityLogic>(ability))
                    manager.GetComponentObject<MCAbilityLogic>(ability)?.logic?.EndAbility(timer);
        }
    }
}
