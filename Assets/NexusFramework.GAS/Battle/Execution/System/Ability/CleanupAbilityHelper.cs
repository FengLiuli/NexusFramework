using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    /// <summary>按技能或效果来源清理战斗资源，保留其他来源的同名标签。</summary>
    internal static class CleanupAbilityHelper
    {
        /// <summary>消费已退出查询的技能列表；按来源移除全部激活标签，不缓存可能失效的缓冲索引。</summary>
        internal static void RemoveActivationTags(EntityManager manager, NativeList<Entity> pending)
        {
            foreach (var ability in pending)
            {
                if (!manager.HasComponent<CAbilityActivationOwnedTags>(ability) || !manager.HasComponent<CAbilityBaseInfo>(ability)) continue;
                var owner = manager.GetComponentData<CAbilityBaseInfo>(ability).Owner;
                RemoveSourcedTags(manager, owner, ability);
            }
        }

        internal static void DestroyAbility(EntityManager em, Entity ability, GlobalTimer timer)
        {
            if (!em.Exists(ability)) return;
            var owner = em.GetComponentData<CAbilityBaseInfo>(ability).Owner;
            if (em.RemoveComponent<CAbilityActive>(ability) && em.HasComponent<MCAbilityLogic>(ability))
                em.GetComponentObject<MCAbilityLogic>(ability)?.logic?.CancelAbility(timer);

            if (em.Exists(owner) && em.HasBuffer<BAbility>(owner))
            {
                var abilities = em.GetBuffer<BAbility>(owner);
                for (var i = abilities.Length - 1; i >= 0; i--)
                    if (abilities[i].Ability == ability) abilities.RemoveAt(i);
            }
            RemoveSourcedTags(em, owner, ability);
            DisposeAllAbilityNativeArrays(em, ability);
            em.DestroyEntity(ability);
        }

        internal static void RemoveSourcedTags(EntityManager em, Entity target, Entity source)
        {
            var context = BattleTags.GetFor(em);
            if (context != null)
            {
                context.RemoveSource(em, target, source);
                return;
            }

            if (!em.Exists(target) || !em.HasBuffer<BTemporaryTag>(target)) return;
            var tags = em.GetBuffer<BTemporaryTag>(target);
            for (var i = tags.Length - 1; i >= 0; i--)
                if (tags[i].source == source) tags.RemoveAt(i);
        }

        internal static void ReleaseEffectGrants(EntityManager em, Entity effect, GlobalTimer timer)
        {
            if (!em.HasComponent<MCGrantedAbilityRuntime>(effect)) return;
            var grants = em.GetComponentObject<MCGrantedAbilityRuntime>(effect).GrantedAbilityEntities;
            if (grants == null) return;
            for (var i = 0; i < grants.Length; i++)
            {
                var ability = grants[i];
                grants[i] = Entity.Null;
                if (!em.Exists(ability) || !em.HasComponent<CGrantedByEffect>(ability)) continue;
                var link = em.GetComponentData<CGrantedByEffect>(ability);
                if (link.SourceEffect != effect) continue;
                if (link.RemovePolicy == GrantedAbilityRemovePolicy.SyncWithEffect)
                    DestroyAbility(em, ability, timer);
                else
                    em.RemoveComponent<CGrantedByEffect>(ability);
            }
        }

        public static void DisposeAllAbilityNativeArrays(EntityManager em, Entity abilityEntity)
        {
            if (!em.Exists(abilityEntity)) return;

            if (em.HasComponent<CAbilityCost>(abilityEntity))
                SDestroyEffects.DisposePrototype(em, em.GetComponentData<CAbilityCost>(abilityEntity).ProtoGameplayEffectCost);
            if (em.HasComponent<CAbilityCooldown>(abilityEntity))
                SDestroyEffects.DisposePrototype(em, em.GetComponentData<CAbilityCooldown>(abilityEntity).ProtoGameplayEffectCooldown);

            DisposeIfExists<CAbilityCooldown>(em, abilityEntity, c => c.CooldownTags);
            DisposeIfExists<CAbilityAssetTags>(em, abilityEntity, c => c.tags);
            DisposeIfExists<CBlockAbilityWithTags>(em, abilityEntity, c => c.tags);
            DisposeIfExists<CCancelAbilityWithTags>(em, abilityEntity, c => c.tags);
            DisposeIfExists<CAbilityActivationOwnedTags>(em, abilityEntity, c => c.tags);

            DisposeTagRequirementIfExists<CAbilityActivationRequiredTags>(em, abilityEntity, c => c.requirement);
            DisposeTagRequirementIfExists<CAbilityActivationBlockedTags>(em, abilityEntity, c => c.requirement);
        }

        private static void DisposeIfExists<T>(EntityManager em, Entity e, System.Func<T, NativeArray<int>> selector)
            where T : unmanaged, IComponentData
        {
            if (em.HasComponent<T>(e))
            {
                var arr = selector(em.GetComponentData<T>(e));
                if (arr.IsCreated) arr.Dispose();
            }
        }

        private static void DisposeTagRequirementIfExists<T>(EntityManager em, Entity e,
            System.Func<T, TagRequirementData> selector) where T : unmanaged, IComponentData
        {
            if (em.HasComponent<T>(e))
            {
                var req = selector(em.GetComponentData<T>(e));
                if (req.all.IsCreated) req.all.Dispose();
                if (req.any.IsCreated) req.any.Dispose();
                if (req.none.IsCreated) req.none.Dispose();
            }
        }
    }
}
