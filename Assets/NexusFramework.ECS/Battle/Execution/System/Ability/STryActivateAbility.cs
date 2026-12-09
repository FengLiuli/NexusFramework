using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGAbility))]
    [DisableAutoCreation]
    public partial struct STryActivateAbility : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CAbilityInTryActivate>();
            state.RequireForUpdate<SingletonGameplayTagMap>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var tagMap = SystemAPI.GetSingleton<SingletonGameplayTagMap>();
            var timer = SystemAPI.GetSingleton<GlobalTimer>();
            using var pending = new NativeList<Entity>(Allocator.Temp);
            foreach (var (_, _, ability) in SystemAPI
                         .Query<RefRO<CAbilityInTryActivate>, RefRO<CAbilityBaseInfo>>().WithEntityAccess())
                pending.Add(ability);

            // 退出查询后逐项执行，让下一个判定能看到已经生效的副作用。
            foreach (var ability in pending)
            {
                if (!manager.Exists(ability) || !manager.RemoveComponent<CAbilityInTryActivate>(ability)) continue;
                if (CanActivateAbility(manager, tagMap, ability) != AbilityActivationResult.Success) continue;

                var info = manager.GetComponentData<CAbilityBaseInfo>(ability);
                if (manager.HasComponent<CAbilityActivationOwnedTags>(ability))
                {
                    var ownedTags = manager.GetComponentData<CAbilityActivationOwnedTags>(ability);
                    foreach (var tag in ownedTags.tags)
                        GasTagHelperManaged.AddTemporaryTagTo(manager, tagMap, info.Owner, ability, tag);
                }

                using var commands = new EntityCommandBuffer(Allocator.Temp);
                commands.AddComponent<CAbilityActive>(ability);
                CancelAbilitiesWithTags(manager, tagMap, commands, ability);
                commands.Playback(manager);
                GASInternalBridge.GetFor(manager)?.Enqueue(new AbilityActivatedEvent { Owner = info.Owner, AbilityCode = info.Code });
                if (manager.HasComponent<MCAbilityLogic>(ability))
                    manager.GetComponentObject<MCAbilityLogic>(ability).logic?.ActivateAbility(timer);
            }
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }

        private static AbilityActivationResult CanActivateAbility(EntityManager entityManager, SingletonGameplayTagMap tagMap, Entity ability)
        {
            if (entityManager.HasComponent<CAbilityActive>(ability))
                return AbilityActivationResult.FailHasActivated;

            if (!CheckGameplayTagsValidToActivate(entityManager, tagMap, ability))
                return AbilityActivationResult.FailTagRequirement;

            if (!CheckCost(entityManager, ability))
                return AbilityActivationResult.FailCost;

            if (!CheckCooldownReady(entityManager, tagMap, ability))
                return AbilityActivationResult.FailCooldown;

            return AbilityActivationResult.Success;
        }

        private static bool CheckGameplayTagsValidToActivate(EntityManager entityManager, SingletonGameplayTagMap tagMap, Entity ability)
        {
            var owner = entityManager.GetComponentData<CAbilityBaseInfo>(ability).Owner;

            var hasAllTags = true;
            if (entityManager.HasComponent<CAbilityActivationRequiredTags>(ability))
            {
                var requirement = entityManager.GetComponentData<CAbilityActivationRequiredTags>(ability).requirement;
                hasAllTags = tagMap.AscEvaluateTagRequirement(entityManager, owner, requirement);
            }

            var notHasAnyTags = true;
            if (entityManager.HasComponent<CAbilityActivationBlockedTags>(ability))
            {
                var requirement = entityManager.GetComponentData<CAbilityActivationBlockedTags>(ability).requirement;
                notHasAnyTags = tagMap.AscEvaluateTagRequirement(entityManager, owner, requirement);
            }

            var notBlockedByOtherAbility = true;
            var ownerAbilities = entityManager.GetBuffer<BAbility>(owner);
            foreach (var ownerAbility in ownerAbilities)
            {
                var otherAbility = ownerAbility.Ability;
                if (otherAbility == ability) continue;
                if (!entityManager.HasComponent<CAbilityActive>(otherAbility)) continue;
                if (!entityManager.HasComponent<CBlockAbilityWithTags>(otherAbility)) continue;

                var blockTags = entityManager.GetComponentData<CBlockAbilityWithTags>(otherAbility);
                if (AbilityHasAnyTags(entityManager, tagMap, ability, blockTags.tags))
                {
                    notBlockedByOtherAbility = false;
                    break;
                }
            }

            return hasAllTags && notHasAnyTags && notBlockedByOtherAbility;
        }

        private static bool AbilityHasAnyTags(EntityManager entityManager, SingletonGameplayTagMap tagMap, Entity ability, NativeArray<int> tags)
        {
            if (!entityManager.HasComponent<CAbilityAssetTags>(ability)) return false;

            var assetTags = entityManager.GetComponentData<CAbilityAssetTags>(ability);
            foreach (var tag in tags)
                foreach (var assetTag in assetTags.tags)
                    if (GasTagHelper.HasTag(tagMap, assetTag, tag))
                        return true;
            return false;
        }

        private static bool CheckCost(EntityManager entityManager, Entity ability)
        {
            if (!entityManager.HasComponent<CAbilityCost>(ability)) return true;

            var costComponent = entityManager.GetComponentData<CAbilityCost>(ability);
            bool isInstantEffect = !entityManager.HasComponent<CDuration>(costComponent.ProtoGameplayEffectCost);
            if (!isInstantEffect) return true;

            var mcModifiers = entityManager.GetComponentData<MCModifiers>(costComponent.ProtoGameplayEffectCost);
            var owner = entityManager.GetComponentData<CAbilityBaseInfo>(ability).Owner;
            foreach (var modifier in mcModifiers.Modifiers)
            {
                var opt = modifier.Operation;
                if (opt != GEOperation.Add && opt != GEOperation.Minus) continue;
                if (!AttributeHelper.TryRead(entityManager, owner, modifier.AttrSetCode, modifier.AttrCode, out var attr))
                {
                    if (BattleAttributes.UsesUnifiedSlots(entityManager, owner)) return false;
                    continue;
                }

                var current = attr.Dirty
                    ? AttributeHelper.CalculateCurrentValue(entityManager, owner, modifier.AttrSetCode, attr)
                    : attr.CurrentValue;
                var resultValue = GasMmcHelper.Calculate(entityManager, costComponent.ProtoGameplayEffectCost, modifier, current, owner, owner);
                if (resultValue < 0) return false;
            }

            return true;
        }

        private static bool CheckCooldownReady(EntityManager entityManager, SingletonGameplayTagMap tagMap, Entity ability)
        {
            if (!entityManager.HasComponent<CAbilityCooldown>(ability)) return true;

            var cooldown = entityManager.GetComponentData<CAbilityCooldown>(ability);
            if (!cooldown.CooldownTags.IsCreated || cooldown.CooldownTags.Length == 0) return true;

            var owner = entityManager.GetComponentData<CAbilityBaseInfo>(ability).Owner;
            var tags = BattleTags.GetFor(entityManager);
            if (tags == null) return !tagMap.AscHasAnyTags(entityManager, owner, cooldown.CooldownTags);

            foreach (var code in cooldown.CooldownTags)
                if (tags.Has(entityManager, owner, code)) return false;
            return true;
        }

        private static void CancelAbilitiesWithTags(EntityManager entityManager, SingletonGameplayTagMap tagMap, EntityCommandBuffer ecb, Entity ability)
        {
            if (!entityManager.HasComponent<CCancelAbilityWithTags>(ability)) return;

            var cancelTags = entityManager.GetComponentData<CCancelAbilityWithTags>(ability);
            var owner = entityManager.GetComponentData<CAbilityBaseInfo>(ability).Owner;
            var ownerAbilities = entityManager.GetBuffer<BAbility>(owner);

            foreach (var ownerAbility in ownerAbilities)
            {
                var otherAbility = ownerAbility.Ability;
                if (otherAbility == ability) continue;

                if (!entityManager.HasComponent<CAbilityActive>(otherAbility)) continue;
                if (entityManager.HasComponent<CAbilityInTryCancel>(otherAbility)) continue;

                if (AbilityHasAnyTags(entityManager, tagMap, otherAbility, cancelTags.tags))
                {
                    ecb.AddComponent<CAbilityInTryCancel>(otherAbility);
                }
            }
        }
    }

    public enum AbilityActivationResult
    {
        Success,
        FailHasActivated,
        FailTagRequirement,
        FailCost,
        FailCooldown,
        FailOtherReason
    }
}
