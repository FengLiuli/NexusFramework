using Unity.Burst;
using Unity.Entities;
using UnityEngine;

namespace NexusFramework.GAS.ECS
{
    [DisableAutoCreation]
    [UpdateInGroup(typeof(SysGrpDisplay))]
    [UpdateAfter(typeof(SCueStart))]
    public partial struct SCueTick : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ECCuePlaying>();
        }

        //[BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (_, mcCue, cue) in SystemAPI.Query<RefRO<ECCuePlaying>, MCCue>().WithEntityAccess())
            {
                if (mcCue.cue.TryPlayFrame(false, Time.time)) continue;
                SystemAPI.SetComponentEnabled<ECCuePlaying>(cue, false);
                SystemAPI.SetComponentEnabled<ECCuePlayable>(cue, false);
            }
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }
    }
}
