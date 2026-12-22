using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace NexusFramework.GAS.ECS
{
    [DisableAutoCreation]
    [UpdateInGroup(typeof(SysGrpDisplay))]
    [UpdateAfter(typeof(SCueEnd))]
    public partial struct SCueDestroy : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ECKillCue>();
        }

        //[BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var em = state.EntityManager;
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<ECKillCue>(), ComponentType.ReadOnly<MCCue>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var cue in entities) DestroyCue(em, cue, terminate: false);
        }

        internal static void DestroyCue(EntityManager em, Entity entity, bool terminate)
        {
            if (!em.Exists(entity)) return;
            var cue = em.HasComponent<MCCue>(entity) ? em.GetComponentObject<MCCue>(entity)?.cue : null;
            // 退出时保留宿主原有的异常汇总。运行期间单个表现回调失败不阻止后续结算。
            bool shutting = AbilityLogicFactory.GetWorldContext(em)?.Architecture?.State == ArchitectureState.Shutting;
            try
            {
                if (terminate && cue != null)
                {
                    if (em.HasComponent<ECCuePlaying>(entity) && em.IsComponentEnabled<ECCuePlaying>(entity))
                    {
                        em.SetComponentEnabled<ECCuePlaying>(entity, false);
                        if (shutting) cue.OnDeactivate(Time.time);
                        else cue.TryDeactivate(Time.time);
                    }
                    if (cue.TargetAsc != Entity.Null)
                    {
                        try { cue.RemoveFromTargetAsc(); }
                        catch (System.Exception error) when (!shutting)
                        {
                            Debug.LogWarning($"[NF.GAS] Cue {cue.GetType().FullName}.OnRemove failed: {error.GetBaseException().Message}");
                        }
                    }
                }
            }
            finally
            {
                try { cue?.OnDestroy(Time.time); }
                catch (System.Exception error) when (!shutting)
                {
                    Debug.LogWarning($"[NF.GAS] Cue {cue.GetType().FullName}.OnDestroy failed: {error.GetBaseException().Message}");
                }
                finally
                {
                    if (em.HasComponent<CPlayRequiredTags>(entity))
                        DisposeRequirement(em.GetComponentData<CPlayRequiredTags>(entity).requirement);
                    if (em.HasComponent<CPlayImmunitedTags>(entity))
                        DisposeRequirement(em.GetComponentData<CPlayImmunitedTags>(entity).requirement);
                    em.DestroyEntity(entity);
                }
            }
        }

        private static void DisposeRequirement(TagRequirementData requirement)
        {
            if (requirement.all.IsCreated) requirement.all.Dispose();
            if (requirement.any.IsCreated) requirement.any.Dispose();
            if (requirement.none.IsCreated) requirement.none.Dispose();
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {

        }
    }
}
