using Unity.Burst;
using Unity.Entities;
using UnityEngine;

namespace NexusFramework.GAS.ECS
{
    [DisableAutoCreation]
    [UpdateInGroup(typeof(SysGrpDisplay))]
    public partial struct SCueStart : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ECCuePlayable>();
            state.RequireForUpdate<ECCuePlaying>();
        }

        //[BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (_, mcCue, cue) in
                     SystemAPI.Query<RefRO<ECCuePlayable>, MCCue>()
                         .WithDisabled<ECCuePlaying>()
                         .WithEntityAccess())
            {
                SystemAPI.SetComponentEnabled<ECCuePlaying>(cue, true);
                // 激活Cue
                if (mcCue.cue.TryPlayFrame(true, Time.time)) continue;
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
