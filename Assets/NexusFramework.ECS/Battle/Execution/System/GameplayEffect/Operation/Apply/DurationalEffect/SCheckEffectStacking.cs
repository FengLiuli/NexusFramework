using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGDurationalEffect))]
    [DisableAutoCreation]
    public partial struct SCheckEffectStacking : ISystem
    {
        private GlobalTimer _globalTimer;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CEffectInUsage>();
            state.RequireForUpdate<WipApplyEffect>();
            state.RequireForUpdate<CStacking>();
        }

        //[BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            _globalTimer = SystemAPI.GetSingletonRW<GlobalTimer>().ValueRO;
            var ecb = new EntityCommandBuffer(Allocator.Temp);

            var triggered = new System.Collections.Generic.List<(int Order, Entity Effect, Entity StackTarget)>();
            foreach (var (decision, _, _, effect) in SystemAPI.Query<RefRO<CTriggeredCooldown>, RefRO<CStacking>, RefRO<CEffectInUsage>>()
                         .WithAll<CEffectInstance, WipApplyEffect, CDuration>().WithEntityAccess())
                triggered.Add((decision.ValueRO.Order, effect, decision.ValueRO.StackTarget));

            // 先落实触发时选出的栈，避免普通待处理效果抢占同一栈；其余仍按原查询结算。
            triggered.Sort((left, right) => left.Order.CompareTo(right.Order));
            foreach (var (_, effect, stackTarget) in triggered)
            {
                var usage = state.EntityManager.GetComponentData<CEffectInUsage>(effect);
                ApplyStack(state.EntityManager, ecb, effect, usage.Target, stackTarget);
            }

            foreach (var (usage, stacking, effect) in SystemAPI.Query<RefRO<CEffectInUsage>, RefRO<CStacking>>()
                         .WithAll<CEffectInstance, WipApplyEffect, CDuration>().WithNone<CTriggeredCooldown>().WithEntityAccess())
            {
                var target = usage.ValueRO.Target;
                var stack = FindStack(state.EntityManager, stacking.ValueRO, target, usage.ValueRO.Source);
                ApplyStack(state.EntityManager, ecb, effect, target, stack);
            }

            ecb.Playback(state.EntityManager);
            ecb.Dispose();
        }

        internal static Entity FindStack(EntityManager manager, in CStacking stacking, Entity target, Entity source) =>
            stacking.StackType switch
            {
                EffectStackType.AggregateBySource => GameplayEffectHelper.GetStackingEffectBySource(manager, stacking.StackingCode, target, source),
                EffectStackType.AggregateByTarget => GameplayEffectHelper.GetStackingEffectByTarget(manager, stacking.StackingCode, target),
                _ => Entity.Null
            };

        private void ApplyStack(EntityManager manager, EntityCommandBuffer commands, Entity effect, Entity target, Entity stack)
        {
            if (stack == Entity.Null) AddToAscBuffList(manager, effect, target);
            else
            {
                commands.RemoveComponent<CEffectInstance>(effect);
                commands.AddComponent<CEffectDestroy>(effect);
            }

            var operated = stack == Entity.Null ? effect : stack;
            var existing = manager.GetComponentData<CStacking>(operated);
            TryChangeStackCount(manager, commands, operated, existing, existing.StackCount + 1);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }

        [BurstCompile]
        private void AddToAscBuffList(EntityManager entityManager, Entity ge, Entity asc)
        {
            var geBuff = entityManager.GetBuffer<BGameplayEffect>(asc);
            var alreadyExist = false;
            foreach (var geElem in geBuff)
                if (geElem.GameplayEffect == ge)
                {
                    alreadyExist = true;
                    break;
                }

            if (!alreadyExist) geBuff.Add(new BGameplayEffect { GameplayEffect = ge });
        }

        private void TryChangeStackCount(EntityManager entityManager, EntityCommandBuffer ecb, Entity ge, CStacking stacking, int stackCount)
        {
            // 获取旧Stacking数据
            var globalFrameTimer = _globalTimer;
            var oldStackCount = entityManager.GetComponentData<CStacking>(ge).StackCount;
            var newStackCount = stackCount;  
            if (stackCount <= 0)  
            {  
                // 层数减到0，销毁GE  
                newStackCount = 0;  
                ecb.RemoveComponent<CEffectApplied>(ge);  
                ecb.AddComponent<CEffectDestroy>(ge);  
            }  
            else if (stackCount <= stacking.LimitCount)  
            {  
                // 更新栈数  
                newStackCount = stackCount;  
                stacking.StackCount = newStackCount;  
                entityManager.SetComponentData(ge, stacking);

                // 是否刷新Duration
                if (stacking.EffectDurationRefreshPolicy == EffectDurationRefreshPolicy.RefreshOnSuccessfulApplication)
                {
                    var duration = entityManager.GetComponentData<CDuration>(ge);
                    duration = RefreshDuration(duration, globalFrameTimer);  
                    entityManager.SetComponentData(ge, duration);
                }

                // 是否重置Period
                if (stacking.EffectPeriodResetPolicy == EffectPeriodResetPolicy.ResetOnSuccessfulApplication)
                {
                    var hasPeriodTicker = entityManager.HasComponent<CPeriod>(ge);
                    if (hasPeriodTicker)
                    {
                        // 重置Period
                        var period = entityManager.GetComponentData<CPeriod>(ge);
                        var currentFrame = globalFrameTimer.Frame;
                        var currentTurn = globalFrameTimer.Turn;
                        var duration = entityManager.GetComponentData<CDuration>(ge);
                        var time = duration.timeUnit == TimeUnit.Frame ? currentFrame : currentTurn;
                        period.StartTime = time;
                        entityManager.SetComponentData(ge, period);
                    }
                }
            }
            else  
            {  
                // 1. 溢出GE生效  
                if (stacking.overflowEffects.Length > 0)  
                {  
                    var inUsage = entityManager.GetComponentData<CEffectInUsage>(ge);  
                    var target = inUsage.Target;  
                    var source = inUsage.Source;  
                    foreach (var overflowEffect in stacking.overflowEffects)  
                        GameplayEffectHelper.ApplyGameplayEffectImmediate(entityManager, ecb, overflowEffect, target, source);  
                }  
  
                // 2. 检查是否拒绝溢出应用  
                if (stacking.denyOverflowApplication)  
                {  
                    // 当DenyOverflowApplication为True时，溢出时是否直接删除所有层数  
                    if (stacking.clearStackOnOverflow)  
                    {  
                        ecb.RemoveComponent<CEffectApplied>(ge);  
                        ecb.AddComponent<CEffectDestroy>(ge);  
                    }  
                    // denyOverflow=true 时不刷新Duration（无论策略如何）  
                }  
                else  
                {  
                    // 3. 未拒绝溢出，根据策略刷新Duration  
                    if (stacking.EffectDurationRefreshPolicy == EffectDurationRefreshPolicy.RefreshOnSuccessfulApplication)  
                    {  
                        var duration = entityManager.GetComponentData<CDuration>(ge);  
                        duration = RefreshDuration(duration, globalFrameTimer);  
                        entityManager.SetComponentData(ge, duration);  
                    }  
                }  
            }

            if (oldStackCount != newStackCount)
            {
                GASInternalBridge.GetFor(entityManager)?.Enqueue(new EffectStackChangedEvent
                {
                    EffectEntity = ge, OldStackCount = oldStackCount, NewStackCount = newStackCount
                });
            }
        }

        /// <summary>  
        /// 刷新Duration的激活时间（用于Stacking的Duration刷新）。  
        /// 无论当前是否已激活，都强制重置 activeTime 为当前时间。  
        /// </summary>  
        private CDuration RefreshDuration(CDuration duration, GlobalTimer globalFrameTimer)  
        {  
            var currentFrame = globalFrameTimer.Frame;  
            var currentTurn = globalFrameTimer.Turn;  
  
            duration.active = true;  
            if (duration.timeUnit == TimeUnit.Frame)  
            {  
                duration.activeTime = currentFrame;  
                duration.lastActiveTime = currentFrame;  
            }  
            else  
            {  
                duration.activeTime = currentTurn;  
                duration.lastActiveTime = currentTurn;  
            }  
  
            return duration;  
        }

    }
}
