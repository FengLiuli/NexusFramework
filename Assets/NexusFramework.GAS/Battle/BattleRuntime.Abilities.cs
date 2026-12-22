using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using Unity.Entities;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.GAS.ECS
{
    /// <summary>某次授予的运行时身份。只在原宿主和原对象上有效，不作为存档键。</summary>
    public sealed class AbilityGrant
    {
        internal readonly object Scope;
        internal Entity Instance;
        public int OwnerId { get; }
        public int Code { get; }

        internal AbilityGrant(object scope, int ownerId, int code)
        {
            Scope = scope;
            OwnerId = ownerId;
            Code = code;
        }
    }

    public sealed partial class BattleRuntime
    {
        private readonly object _grantScope = new();

        /// <summary>校验授予配置，只有完整的定义才提交到执行队列。</summary>
        public CarrierBatchResult GrantAbility(CarrierTarget target, int code, IReadOnlyList<AbilityComponentConfig> configuration) =>
            QueueGrant(target, code, configuration, null);

        public CarrierBatchResult GrantAbility(int ownerId, int code, IReadOnlyList<AbilityComponentConfig> configuration,
            out AbilityGrant grant)
        {
            var token = new AbilityGrant(_grantScope, ownerId, code);
            var result = QueueGrant(ownerId, code, configuration, token);
            grant = result.State == CarrierBatchState.Queued ? token : null;
            return result;
        }

        private CarrierBatchResult QueueGrant(CarrierTarget target, int code, IReadOnlyList<AbilityComponentConfig> configuration,
            AbilityGrant grant)
        {
            var frozen = BattleDefinitionCopy.Ability(configuration);
            if (_execution == null || !_execution.CanGrant(frozen)) return CarrierBatchResult.Rejected;
            return _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.Grant, code, configuration: frozen, grant: grant));
        }

        /// <summary>冻结本次激活输入，不允许调用者在入队后改写技能参数。</summary>
        public CarrierBatchResult ActivateAbility(CarrierTarget target, int code, XParam parameter = null) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.Activate, code, parameter: BattleDefinitionCopy.Parameter(parameter)));

        public CarrierBatchResult CancelAbility(CarrierTarget target, int code) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.Cancel, code));

        public CarrierBatchResult EndAbility(CarrierTarget target, int code) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.End, code));

        public CarrierBatchResult RemoveAbility(CarrierTarget target, int code) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.Remove, code));

        public CarrierBatchResult RemoveAllAbilities(CarrierTarget target, int code) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.RemoveAll, code));

        public CarrierBatchResult ActivateAbility(AbilityGrant grant, XParam parameter = null) =>
            ForGrant(grant, AbilityAction.Activate, parameter);
        public CarrierBatchResult CancelAbility(AbilityGrant grant) => ForGrant(grant, AbilityAction.Cancel);
        public CarrierBatchResult EndAbility(AbilityGrant grant) => ForGrant(grant, AbilityAction.End);
        public CarrierBatchResult RemoveAbility(AbilityGrant grant) => ForGrant(grant, AbilityAction.Remove);

        private CarrierBatchResult ForGrant(AbilityGrant grant, AbilityAction action, XParam parameter = null)
        {
            if (grant == null || !ReferenceEquals(_grantScope, grant.Scope)) return CarrierBatchResult.Rejected;
            return _runtime.SubmitExtension(new AbilityCommand(grant.OwnerId, action, grant.Code,
                parameter: BattleDefinitionCopy.Parameter(parameter), grant: grant));
        }

        private enum AbilityAction { Grant, Activate, Cancel, End, Remove, RemoveAll }

        private sealed class AbilityCommand : CarrierExtensionCommand
        {
            internal readonly AbilityAction Action;
            internal readonly int Code;
            internal readonly AbilityComponentConfig[] Configuration;
            internal readonly XParam Parameter;
            internal readonly AbilityGrant Grant;

            internal AbilityCommand(CarrierTarget target, AbilityAction action, int code,
                AbilityComponentConfig[] configuration = null, XParam parameter = null, AbilityGrant grant = null) : base(target) =>
                (Action, Code, Configuration, Parameter, Grant) = (action, code, configuration, parameter, grant);
        }

        private sealed partial class Execution
        {
            /// <summary>执行单条技能命令；只有完成装配的实体才能加入拥有者的技能缓冲。</summary>
            private Status ExecuteAbility(EntityManager manager, Entity root, AbilityCommand command)
            {
                if (!manager.HasBuffer<BAbility>(root))
                    return Status.ValidationFailed;
                if (command.Action == AbilityAction.Grant)
                {
                    if (!TryBuildAbility(manager, root, command.Configuration, out var created, command.Code))
                        return Status.ValidationFailed;
                    manager.GetBuffer<BAbility>(root).Add(new BAbility { Ability = created });
                    if (command.Grant != null) command.Grant.Instance = created;
                    return Status.Succeeded;
                }

                List<Entity> toRemove = null;
                var abilities = manager.GetBuffer<BAbility>(root, isReadOnly: true);
                // 按码调用只接受唯一匹配，避免来源次序决定扣费或误删其他授予。
                var selected = Entity.Null;
                foreach (var link in abilities)
                {
                    var ability = link.Ability;
                    if (command.Grant != null && command.Grant.Instance != ability) continue;
                    if (!manager.Exists(ability) || !manager.HasComponent<CAbilityBaseInfo>(ability)) continue;
                    var info = manager.GetComponentData<CAbilityBaseInfo>(ability);
                    if (info.Owner != root || info.Code != command.Code) continue;
                    if (command.Action == AbilityAction.RemoveAll)
                    {
                        (toRemove ??= new List<Entity>()).Add(ability);
                        continue;
                    }
                    if (selected != Entity.Null) return Status.ValidationFailed;
                    selected = ability;
                }

                if (selected != Entity.Null)
                {
                    var ability = selected;
                    switch (command.Action)
                    {
                        case AbilityAction.Activate:
                            if (command.Parameter != null && !manager.HasComponent<CAbilityActive>(ability) &&
                                manager.HasComponent<MCAbilityLogic>(ability))
                            {
                                var logic = manager.GetComponentObject<MCAbilityLogic>(ability)?.logic;
                                if (logic == null || !MCConfAbilityLogic.Accepts(logic.GetType(), command.Parameter, logic.ConfigProvider))
                                    return Status.ValidationFailed;
                                try { logic.SetParam(command.Parameter); }
                                catch (System.Exception exception)
                                {
                                    // 自定义参数回调失败时不投递本次激活标记。
                                    UnityEngine.Debug.LogWarning($"[NF.GAS] Ability input failed: {exception.GetBaseException().Message}");
                                    return Status.ValidationFailed;
                                }
                            }
                            manager.AddComponent<CAbilityInTryActivate>(ability);
                            return Status.Succeeded;
                        case AbilityAction.Cancel:
                            manager.AddComponent<CAbilityInTryCancel>(ability);
                            return Status.Succeeded;
                        case AbilityAction.End:
                            manager.AddComponent<CAbilityInTryEnd>(ability);
                            return Status.Succeeded;
                        case AbilityAction.Remove:
                            (toRemove ??= new List<Entity>()).Add(ability);
                            break;
                    }
                }

                if (toRemove == null) return Status.ValidationFailed;
                // 回收会改动所有权缓冲和实体结构，先结束缓冲遍历再逐一销毁。
                var timer = manager.GetComponentData<GlobalTimer>(_timer);
                foreach (var ability in toRemove) CleanupAbilityHelper.DestroyAbility(manager, ability, timer);
                return Status.Succeeded;
            }

        }

        /// <summary>装配未链接的技能实体；返回成功后由调用者负责链接或销毁。</summary>
        internal static bool TryBuildAbility(EntityManager manager, Entity root, AbilityComponentConfig[] entries,
            out Entity ability, int? code = null, int? level = null)
        {
            ability = Entity.Null;
            if (entries == null || entries.Length == 0) return false;
            var info = new CAbilityBaseInfo { Owner = root, Level = 1 };
            foreach (var entry in entries)
            {
                if (entry == null) return false;
                if (entry is not ConfAbilityBaseInfo metadata) continue;
                info.Code = metadata.Code;
                info.Level = metadata.Level > 0 ? metadata.Level : 1;
            }
            // 直接授予使用请求代码；效果授予沿用效果指定的等级。
            info.Code = code ?? info.Code;
            info.Level = level ?? info.Level;
            var candidate = manager.CreateEntity(typeof(CAbilityBaseInfo));
            try
            {
                manager.SetComponentData(candidate, info);
                foreach (var entry in entries)
                {
                    if (entry is ConfAbilityBaseInfo) continue;
                    if (entry is MCConfAbilityLogic logic)
                    {
                        if (!logic.TryLoad(manager, candidate)) return false;
                    }
                    else entry.LoadToGameplayAbilityEntity(manager, candidate);
                }
                if (manager.HasComponent<CAbilityCost>(candidate))
                {
                    // 允许项目组件装配费用，但没有修饰器的原型不能进入激活流程。
                    var cost = manager.GetComponentData<CAbilityCost>(candidate).ProtoGameplayEffectCost;
                    if (!manager.HasComponent<MCModifiers>(cost)) return false;
                }
                ability = candidate;
                return true;
            }
            finally
            {
                if (ability == Entity.Null) DiscardAbility(manager, candidate);
            }
        }

        /// <summary>回收未交给根的技能及其原型；没有激活过，不能触发取消回调。</summary>
        private static void DiscardAbility(EntityManager manager, Entity ability)
        {
            try { CleanupAbilityHelper.DisposeAllAbilityNativeArrays(manager, ability); }
            finally { if (manager.Exists(ability)) manager.DestroyEntity(ability); }
        }
    }
}
