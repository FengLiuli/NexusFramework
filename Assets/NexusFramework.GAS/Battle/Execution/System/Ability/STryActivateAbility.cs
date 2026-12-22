using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    /// <summary>依次判定并处理本轮技能激活，使用所属 World 的标签语义。</summary>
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

        /// <summary>逐项消费本轮激活请求，并在下一项判定前应用已触发的战斗副作用。</summary>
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
            var tags = BattleTags.GetFor(manager);
            var cooldowns = tags != null ? new CooldownPass(manager, tags) : null;
            foreach (var ability in pending)
            {
                if (!manager.Exists(ability) || !manager.RemoveComponent<CAbilityInTryActivate>(ability)) continue;
                if (CanActivateAbility(manager, tagMap, ability, tags, cooldowns) != AbilityActivationResult.Success) continue;

                var info = manager.GetComponentData<CAbilityBaseInfo>(ability);
                if (manager.HasComponent<CAbilityActivationOwnedTags>(ability))
                {
                    var ownedTags = manager.GetComponentData<CAbilityActivationOwnedTags>(ability);
                    foreach (var tag in ownedTags.tags)
                        GasTagHelperManaged.AddTemporaryTagTo(manager, tagMap, info.Owner, ability, tag);
                }

                using var commands = new EntityCommandBuffer(Allocator.Temp);
                commands.AddComponent<CAbilityActive>(ability);
                CancelAbilitiesWithTags(manager, tagMap, commands, ability, tags);
                commands.Playback(manager);
                GASInternalBridge.GetFor(manager)?.Enqueue(new AbilityActivatedEvent { Owner = info.Owner, AbilityCode = info.Code });
                if (!manager.HasComponent<MCAbilityLogic>(ability)) continue;
                var logic = manager.GetComponentObject<MCAbilityLogic>(ability).logic;
                if (logic == null) continue;
                logic.CooldownPass = cooldowns;
                try { logic.ActivateAbility(timer); }
                finally { logic.CooldownPass = null; }
            }
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
        }

        /// <summary>检查逻辑完整性与激活资格；阻止损坏的托管组件产生成功事件或标签副作用。</summary>
        private static AbilityActivationResult CanActivateAbility(EntityManager entityManager, SingletonGameplayTagMap tagMap,
            Entity ability, BattleTags.Context tags, CooldownPass cooldowns)
        {
            // 无声明的纯数据技能不需要托管逻辑；已声明但失效的实例不能激活。
            if (entityManager.HasComponent<MCAbilityLogic>(ability) &&
                entityManager.GetComponentObject<MCAbilityLogic>(ability)?.logic == null)
                return AbilityActivationResult.FailOtherReason;

            if (entityManager.HasComponent<CAbilityActive>(ability))
                return AbilityActivationResult.FailHasActivated;

            if (!CheckGameplayTagsValidToActivate(entityManager, tagMap, ability, tags))
                return AbilityActivationResult.FailTagRequirement;

            if (!CheckCost(entityManager, ability))
                return AbilityActivationResult.FailCost;

            if (!CheckCooldownReady(entityManager, tagMap, ability, tags, cooldowns))
                return AbilityActivationResult.FailCooldown;

            return AbilityActivationResult.Success;
        }

        /// <summary>检查所有者的激活条件，以及其他活跃技能对当前技能的阻挡。</summary>
        private static bool CheckGameplayTagsValidToActivate(EntityManager entityManager, SingletonGameplayTagMap tagMap, Entity ability, BattleTags.Context tags)
        {
            var owner = entityManager.GetComponentData<CAbilityBaseInfo>(ability).Owner;

            var hasAllTags = true;
            if (entityManager.HasComponent<CAbilityActivationRequiredTags>(ability))
            {
                var requirement = entityManager.GetComponentData<CAbilityActivationRequiredTags>(ability).requirement;
                hasAllTags = BattleTags.EvaluateRequirement(entityManager, owner, requirement, tags, tagMap);
            }

            var notHasAnyTags = true;
            if (entityManager.HasComponent<CAbilityActivationBlockedTags>(ability))
            {
                var requirement = entityManager.GetComponentData<CAbilityActivationBlockedTags>(ability).requirement;
                notHasAnyTags = BattleTags.EvaluateRequirement(entityManager, owner, requirement, tags, tagMap);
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
                if (AbilityHasAnyTags(entityManager, tagMap, ability, blockTags.tags, tags))
                {
                    notBlockedByOtherAbility = false;
                    break;
                }
            }

            return hasAllTags && notHasAnyTags && notBlockedByOtherAbility;
        }

        /// <summary>判断候选技能的任一资产标签是否匹配查询标签；无资产标签时不匹配。</summary>
        private static bool AbilityHasAnyTags(EntityManager entityManager, SingletonGameplayTagMap tagMap, Entity ability,
            NativeArray<int> tags, BattleTags.Context context)
        {
            if (!entityManager.HasComponent<CAbilityAssetTags>(ability)) return false;

            var assetTags = entityManager.GetComponentData<CAbilityAssetTags>(ability);
            // 只有未安装生产标签上下文的旧 World 才读取旧标签表。
            foreach (var tag in tags)
                foreach (var assetTag in assetTags.tags)
                    if (context != null ? context.Matches(assetTag, tag) : GasTagHelper.HasTag(tagMap, assetTag, tag))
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
            // 同一配方可能分几次扣同一字段。试算只在本次检查内有效，真正的费用仍由任务提交。
            var balances = mcModifiers.Modifiers.Length > 1
                ? new System.Collections.Generic.Dictionary<(int Set, int Code), float>()
                : null;
            foreach (var modifier in mcModifiers.Modifiers)
            {
                var opt = modifier.Operation;
                if (opt != GEOperation.Add && opt != GEOperation.Minus) continue;
                if (!AttributeHelper.TryRead(entityManager, owner, modifier.AttrSetCode, modifier.AttrCode, out var attr))
                {
                    if (BattleAttributes.UsesUnifiedSlots(entityManager, owner)) return false;
                    continue;
                }

                var key = (modifier.AttrSetCode, modifier.AttrCode);
                if (balances == null || !balances.TryGetValue(key, out var current))
                    current = attr.Dirty
                        ? AttributeHelper.CalculateCurrentValue(entityManager, owner, modifier.AttrSetCode, attr)
                        : attr.CurrentValue;
                var resultValue = GasMmcHelper.Calculate(entityManager, costComponent.ProtoGameplayEffectCost, modifier, current, owner, owner);
                if (!BattleAttributes.IsFinite(resultValue) || resultValue < 0) return false;
                if (balances != null)
                    balances[key] = attr.IsClampMax ? Unity.Mathematics.math.min(attr.MaxValue, resultValue) : resultValue;
            }

            return true;
        }

        private static bool CheckCooldownReady(EntityManager entityManager, SingletonGameplayTagMap tagMap,
            Entity ability, BattleTags.Context tags, CooldownPass cooldowns)
        {
            if (!entityManager.HasComponent<CAbilityCooldown>(ability)) return true;

            var cooldown = entityManager.GetComponentData<CAbilityCooldown>(ability);
            if (!cooldown.CooldownTags.IsCreated || cooldown.CooldownTags.Length == 0) return true;

            var owner = entityManager.GetComponentData<CAbilityBaseInfo>(ability).Owner;
            if (tags == null) return !tagMap.AscHasAnyTags(entityManager, owner, cooldown.CooldownTags);

            foreach (var code in cooldown.CooldownTags)
                if (tags.Has(entityManager, owner, code) || cooldowns.Has(owner, code)) return false;
            return true;
        }

        // 只供本轮冷却资格判定读取；实际标签来源、Cue 与快照仍由 GE 管线维护。
        internal sealed class CooldownPass
        {
            private readonly EntityManager _manager;
            private readonly BattleTags.Context _tags;
            private readonly System.Collections.Generic.List<(Entity Owner, Entity Effect)> _admitted = new();

            internal CooldownPass(EntityManager manager, BattleTags.Context tags) => (_manager, _tags) = (manager, tags);

            internal void Resolve(Entity effect, Entity owner)
            {
                if (!SCheckApplicationRequiredTags.Allows(_manager, effect, owner, _tags, default) ||
                    SCheckImmunityTags.Rejects(_manager, effect, owner, _tags, default))
                {
                    _manager.RemoveComponent<WipInstantiateEffect>(effect);
                    _manager.AddComponent<CEffectDestroy>(effect);
                    return;
                }

                var timed = _manager.HasComponent<CDuration>(effect);
                var activates = timed && SCheckEffectActive.Allows(_manager, effect, owner, _tags, default);
                var stackTarget = timed && _manager.HasComponent<CStacking>(effect) ? FindStack(effect, owner) : Entity.Null;
                _manager.AddComponentData(effect, new CTriggeredCooldown
                {
                    Activates = activates,
                    StackTarget = stackTarget,
                    Order = _admitted.Count
                });
                _admitted.Add((owner, effect));
            }

            private Entity FindStack(Entity effect, Entity owner)
            {
                var stack = _manager.GetComponentData<CStacking>(effect);
                var existing = SCheckEffectStacking.FindStack(_manager, stack, owner, owner);
                if (existing != Entity.Null || stack.StackType is not (EffectStackType.AggregateBySource or EffectStackType.AggregateByTarget))
                    return existing;
                foreach (var (target, candidate) in _admitted)
                {
                    if (target != owner || !_manager.Exists(candidate) || _manager.HasComponent<CEffectDestroy>(candidate) ||
                        !_manager.HasComponent<CStacking>(candidate) || !_manager.HasComponent<CDuration>(candidate) ||
                        _manager.GetComponentData<CTriggeredCooldown>(candidate).StackTarget != Entity.Null) continue;
                    var previous = _manager.GetComponentData<CStacking>(candidate);
                    if (previous.StackType == stack.StackType && previous.StackingCode == stack.StackingCode) return candidate;
                }
                return Entity.Null;
            }

            internal bool Has(Entity owner, int code)
            {
                foreach (var (target, effect) in _admitted)
                {
                    if (target != owner || !_manager.Exists(effect) || _manager.HasComponent<CEffectDestroy>(effect) ||
                        !_manager.HasComponent<CEffectGrantedTags>(effect)) continue;
                    var decision = _manager.GetComponentData<CTriggeredCooldown>(effect);
                    if (!decision.Activates || decision.StackTarget != Entity.Null) continue;
                    foreach (var tag in _manager.GetComponentData<CEffectGrantedTags>(effect).tags)
                        if (_tags.Matches(tag, code)) return true;
                }
                return false;
            }
        }

        /// <summary>对同一所有者符合标签条件的其他活跃技能排入取消命令，不直接修改技能实例。</summary>
        private static void CancelAbilitiesWithTags(EntityManager entityManager, SingletonGameplayTagMap tagMap,
            EntityCommandBuffer ecb, Entity ability, BattleTags.Context context)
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

                if (AbilityHasAnyTags(entityManager, tagMap, otherAbility, cancelTags.tags, context))
                {
                    ecb.AddComponent<CAbilityInTryCancel>(otherAbility);
                }
            }
        }
    }

    // GE 激活检查消费此判定，避免本 tick 稍后的标签变化追溯到触发时。
    internal struct CTriggeredCooldown : IComponentData
    {
        internal bool Activates;
        internal Entity StackTarget;
        internal int Order;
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
