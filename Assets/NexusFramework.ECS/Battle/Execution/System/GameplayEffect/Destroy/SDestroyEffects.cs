using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGEffectDestroy))]
    [DisableAutoCreation]
    public partial struct SDestroyEffects : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CEffectDestroy>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var em = state.EntityManager;
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<CEffectDestroy>());
            using var effects = query.ToEntityArray(Allocator.Temp);
            var timer = SystemAPI.TryGetSingleton<GlobalTimer>(out var currentTimer) ? currentTimer : default;
            foreach (var effect in effects)
            {
                if (!em.Exists(effect)) continue;
                CleanupAbilityHelper.ReleaseEffectGrants(em, effect, timer);
                DestroyEffect(em, effect);
            }
        }

        internal static void DestroyEffect(EntityManager em, Entity effect, bool reclaimCues = false)
        {
            if (!em.Exists(effect)) return;
            if (em.HasComponent<CEffectInUsage>(effect))
            {
                var target = em.GetComponentData<CEffectInUsage>(effect).Target;
                CleanupAbilityHelper.RemoveSourcedTags(em, target, effect);
                if (em.Exists(target) && em.HasBuffer<BGameplayEffect>(target))
                {
                    var buffer = em.GetBuffer<BGameplayEffect>(target);
                    for (var i = buffer.Length - 1; i >= 0; i--)
                        if (buffer[i].GameplayEffect == effect) buffer.RemoveAt(i);
                }
            }
            DisposeAllNativeArrays(em, effect, reclaimCues);
            em.DestroyEntity(effect);
        }

        internal static void ReclaimCarrier(EntityManager em, Entity root, GlobalTimer timer)
        {
            if (!em.Exists(root)) return;
            using var abilitiesQuery = em.CreateEntityQuery(ComponentType.ReadOnly<CAbilityBaseInfo>());
            using var abilities = abilitiesQuery.ToEntityArray(Allocator.Temp);
            var owned = new System.Collections.Generic.HashSet<Entity>();
            foreach (var ability in abilities)
                if (em.GetComponentData<CAbilityBaseInfo>(ability).Owner == root) owned.Add(ability);

            foreach (var ability in abilities)
                if (owned.Contains(ability)) CleanupAbilityHelper.DestroyAbility(em, ability, timer);

            // 取消技能后再取请求列表；未应用的效果不在 ASC 的效果缓冲中。
            using var effectsQuery = em.CreateEntityQuery(ComponentType.ReadOnly<CEffectInUsage>());
            using var effects = effectsQuery.ToEntityArray(Allocator.Temp);
            foreach (var effect in effects)
            {
                if (!em.Exists(effect)) continue;
                var usage = em.GetComponentData<CEffectInUsage>(effect);
                if (usage.Source != root && usage.Target != root &&
                    (!em.HasComponent<CCreatedByAbility>(effect) ||
                     !owned.Contains(em.GetComponentData<CCreatedByAbility>(effect).sourceAbility))) continue;
                ReclaimEffect(em, effect, usage.Target, timer);
            }

            using var cuesQuery = em.CreateEntityQuery(ComponentType.ReadOnly<MCCue>());
            using var cues = cuesQuery.ToEntityArray(Allocator.Temp);
            foreach (var cue in cues)
                if (em.Exists(cue) && em.GetComponentObject<MCCue>(cue)?.cue?.TargetAsc == root)
                    SCueDestroy.DestroyCue(em, cue, terminate: true);

            if (!em.HasBuffer<BEAttrSet>(root)) return;
            var sets = em.GetBuffer<BEAttrSet>(root);
            foreach (var set in sets)
                if (set.Attributes.IsCreated) set.Attributes.Dispose();
            sets.Clear();
        }

        private static void ReclaimEffect(EntityManager em, Entity effect, Entity target, GlobalTimer timer)
        {
            CleanupAbilityHelper.RemoveSourcedTags(em, target, effect);
            CleanupAbilityHelper.ReleaseEffectGrants(em, effect, timer);

            if (em.HasComponent<CDuration>(effect))
            {
                var duration = em.GetComponentData<CDuration>(effect);
                if (duration.active)
                {
                    duration.active = false;
                    em.SetComponentData(effect, duration);
                    if (em.HasComponent<MCModifiers>(effect))
                    {
                        var modifiers = em.GetComponentObject<MCModifiers>(effect)?.Modifiers;
                        if (modifiers != null)
                            foreach (var modifier in modifiers)
                            {
                                modifier.MMC?.OnRemoveMmc();
                                if (em.Exists(target))
                                    AttributeHelper.RecalculateCurrentValue(em, target, modifier.AttrSetCode, modifier.AttrCode);
                            }
                    }
                    if (em.Exists(target))
                        GASInternalBridge.GetFor(em)?.Enqueue(new GERemovedEvent { Target = target, EffectCode = effect.Index });
                }
            }
            DestroyEffect(em, effect, reclaimCues: true);
        }

        private static void DisposeAllNativeArrays(EntityManager em, Entity ge, bool reclaimCues)
        {
            DisposePrototypesIfExists<CStacking>(em, ge, s => s.overflowEffects);
            DisposePrototypesIfExists<CPeriod>(em, ge, p => p.GameplayEffects);

            DisposeTagRequirementIfExists<CApplicationRequiredTags>(em, ge, c => c.requirement);
            DisposeTagRequirementIfExists<COngoingRequiredTags>(em, ge, c => c.requirement);
            DisposeTagRequirementIfExists<CRemoveEffectWithTags>(em, ge, c => c.requirement);
            DisposeTagRequirementIfExists<CEffectImmunityTags>(em, ge, c => c.requirement);

            DisposeIfExists<CEffectAssetTags>(em, ge, c => c.tags);
            DisposeIfExists<CEffectGrantedTags>(em, ge, c => c.tags);
            DisposeIfExists<CApplicationCondition>(em, ge, c => c.conditions);
            DisposeCuesIfExists<CCueOnApply>(em, ge, c => c.cues, reclaimCues);
            DisposeCuesIfExists<CCueOnActivate>(em, ge, c => c.cues, reclaimCues);
            DisposeCuesIfExists<CCueOnDeactivate>(em, ge, c => c.cues, reclaimCues);
            DisposeCuesIfExists<CCueOnAdd>(em, ge, c => c.cues, reclaimCues);
            DisposeCuesIfExists<CCueOnRemove>(em, ge, c => c.cues, reclaimCues);
            // 持续 Cue 与效果同寿命；自然结束或驱散也要回收，不能只释放实体列表。
            DisposeCuesIfExists<CCueOnTick>(em, ge, c => c.cues, reclaimCues: true);
        }

        private static void DisposeIfExists<T>(EntityManager em, Entity ge, System.Func<T, NativeArray<int>> selector)
            where T : unmanaged, IComponentData
        {
            if (em.HasComponent<T>(ge))
            {
                var comp = em.GetComponentData<T>(ge);
                var arr = selector(comp);
                if (arr.IsCreated)
                    arr.Dispose();
            }
        }

        private static void DisposePrototypesIfExists<T>(EntityManager em, Entity ge, System.Func<T, NativeArray<Entity>> selector)
            where T : unmanaged, IComponentData
        {
            if (!em.HasComponent<T>(ge)) return;
            var prototypes = selector(em.GetComponentData<T>(ge));
            if (!prototypes.IsCreated) return;
            foreach (var prototype in prototypes) DisposePrototype(em, prototype);
            prototypes.Dispose();
        }

        internal static void DisposePrototype(EntityManager em, Entity prototype)
        {
            if (prototype == Entity.Null || !em.Exists(prototype)) return;
            DestroyEffect(em, prototype, reclaimCues: true);
        }

        private static void DisposeCuesIfExists<T>(EntityManager em, Entity ge, System.Func<T, NativeArray<Entity>> selector,
            bool reclaimCues)
            where T : unmanaged, IComponentData
        {
            if (!em.HasComponent<T>(ge)) return;
            var cues = selector(em.GetComponentData<T>(ge));
            if (!cues.IsCreated) return;
            try
            {
                if (reclaimCues)
                    foreach (var cue in cues) SCueDestroy.DestroyCue(em, cue, terminate: true);
            }
            finally { cues.Dispose(); }
        }

        private static void DisposeTagRequirementIfExists<T>(EntityManager em, Entity ge,
            System.Func<T, TagRequirementData> selector) where T : unmanaged, IComponentData
        {
            if (em.HasComponent<T>(ge))
            {
                var comp = em.GetComponentData<T>(ge);
                var req = selector(comp);
                if (req.all.IsCreated) req.all.Dispose();
                if (req.any.IsCreated) req.any.Dispose();
                if (req.none.IsCreated) req.none.Dispose();
            }
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }
    }
}
