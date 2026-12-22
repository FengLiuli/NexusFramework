using System.Collections.Generic;
using Unity.Burst;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    /// <summary>为激活的效果授予技能，授权槽只记录成功装配的实体。</summary>
    [UpdateInGroup(typeof(SGActivateEffect))]
    [UpdateBefore(typeof(SActivateEnd))]
    [DisableAutoCreation]
    public partial struct SAddGrantedAbility : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<WipActivateEffect>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<MCGrantedAbility>();
            state.RequireForUpdate<CEffectInUsage>();
        }

        /// <summary>消费效果激活标记，首次成功授予后记录实体，后续激活沿用原槽。</summary>
        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var pending = new List<(Entity Effect, Entity Target, GrantedAbility[] Grants)>();

            foreach (var (_, _, grantedAbilityComp, inUsage, ge) in
                     SystemAPI.Query<
                         RefRO<CEffectInstance>,
                         RefRO<WipActivateEffect>,
                         MCGrantedAbility,
                         RefRO<CEffectInUsage>>().WithEntityAccess())
            {
                var targetAsc = inUsage.ValueRO.Target;
                var grantedAbilities = grantedAbilityComp.GrantedAbilities;
                if (grantedAbilities == null || grantedAbilities.Length == 0) continue;

                pending.Add((ge, targetAsc, grantedAbilities));
            }

            foreach (var (effect, target, grants) in pending)
            {
                if (!manager.Exists(effect) || !manager.Exists(target) || !manager.HasBuffer<BAbility>(target)) continue;
                if (manager.HasComponent<MCGrantedAbilityRuntime>(effect))
                {
                    var existing = manager.GetComponentObject<MCGrantedAbilityRuntime>(effect).GrantedAbilityEntities;
                    if (existing == null) continue;
                    for (var i = 0; i < existing.Length; i++)
                        if (grants[i].ActivationPolicy == GrantedAbilityActivationPolicy.SyncWithEffect &&
                            manager.Exists(existing[i]) && !manager.HasComponent<CAbilityActive>(existing[i]))
                            manager.AddComponent<CAbilityInTryActivate>(existing[i]);
                    continue;
                }

                var granted = new Entity[grants.Length];
                manager.AddComponentObject(effect, new MCGrantedAbilityRuntime(granted));
                for (var i = 0; i < grants.Length; i++)
                {
                    var grant = grants[i];
                    // 装配失败保留空槽，避免后续重激活或回收路径访问残缺技能。
                    if (!BattleRuntime.TryBuildAbility(manager, target, grant.AbilityConfig?.ComponentConfigs,
                        out var ability, level: grant.Level)) continue;
                    granted[i] = ability;
                    manager.AddComponentData(ability, new CGrantedByEffect
                    {
                        SourceEffect = effect,
                        ActivationPolicy = grant.ActivationPolicy,
                        DeactivationPolicy = grant.DeactivationPolicy,
                        RemovePolicy = grant.RemovePolicy
                    });
                    manager.GetBuffer<BAbility>(target).Add(new BAbility { Ability = ability });
                    if (grant.ActivationPolicy is GrantedAbilityActivationPolicy.WhenAdded or GrantedAbilityActivationPolicy.SyncWithEffect)
                        manager.AddComponent<CAbilityInTryActivate>(ability);
                }
            }
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }
    }
}
