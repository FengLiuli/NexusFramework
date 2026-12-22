using Unity.Burst;
using System.Collections.Generic;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGRunningEffect))]
    [DisableAutoCreation]
    public partial struct SEffectPeriodTick : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GlobalTimer>();
            state.RequireForUpdate<CPeriod>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<CDuration>();
            state.RequireForUpdate<CEffectInUsage>();
        }

        //[BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var globalFrameTimer = SystemAPI.GetSingletonRW<GlobalTimer>();
            var currentFrame = globalFrameTimer.ValueRO.Frame;
            var currentTurn = globalFrameTimer.ValueRO.Turn;
            var pending = new List<(Entity Prototype, CEffectInUsage Usage)>();
            foreach (var (duration, inUsage, period,_) in SystemAPI
                         .Query<
                             RefRO<CDuration>, 
                             RefRO<CEffectInUsage>, 
                             RefRW<CPeriod>,
                             RefRO<CEffectInstance>
                         >())
            {
                // 过滤未激活的GE
                if (!duration.ValueRO.active) continue;
            
                var time = duration.ValueRO.timeUnit == TimeUnit.Frame ? currentFrame : currentTurn;
                if (period.ValueRO.StartTime == 0) period.ValueRW.StartTime = time - 1 < 0 ? 0 : time;
            
                if (time - period.ValueRO.StartTime >= period.ValueRO.Period)
                {
                    period.ValueRW.StartTime = time;
                    foreach (var ge in period.ValueRO.GameplayEffects)
                    {
                        pending.Add((ge, new CEffectInUsage
                        {
                            Level = inUsage.ValueRO.Level,
                            Target = inUsage.ValueRO.Target,
                            Source = inUsage.ValueRO.Source,
                        }));
                    }
                }
            }
            
            var manager = state.EntityManager;
            foreach (var (prototype, usage) in pending)
            {
                var effect = GEConfigHelper.CreateFromPrototype(manager, prototype);
                manager.AddComponent<WipInstantiateEffect>(effect);
                manager.AddComponentData(effect, usage);
            }
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }
    }
}
