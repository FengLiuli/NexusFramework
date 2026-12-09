using System.Collections.Generic;
using Unity.Burst;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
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
                    if (grant.AbilityConfig?.ComponentConfigs == null) continue;
                    var ability = manager.CreateEntity(typeof(CAbilityBaseInfo), typeof(CGrantedByEffect));
                    granted[i] = ability;
                    manager.SetComponentData(ability, new CAbilityBaseInfo { Owner = target, Level = grant.Level });
                    manager.SetComponentData(ability, new CGrantedByEffect
                    {
                        SourceEffect = effect,
                        ActivationPolicy = grant.ActivationPolicy,
                        DeactivationPolicy = grant.DeactivationPolicy,
                        RemovePolicy = grant.RemovePolicy
                    });
                    foreach (var config in grant.AbilityConfig.ComponentConfigs)
                        config.LoadToGameplayAbilityEntity(manager, ability);
                    var info = manager.GetComponentData<CAbilityBaseInfo>(ability);
                    info.Owner = target;
                    info.Level = grant.Level;
                    manager.SetComponentData(ability, info);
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
