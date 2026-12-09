using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using Unity.Entities;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.GAS.ECS
{
    public sealed partial class BattleRuntime
    {
        public CarrierBatchResult GrantAbility(CarrierTarget target, int code, IReadOnlyList<AbilityComponentConfig> configuration)
        {
            if (configuration == null || configuration.Count == 0) return CarrierBatchResult.Rejected;

            // 与效果请求一致：只冻结外层顺序，配置对象及其嵌套参数由调用方保持只读。
            var frozen = new AbilityComponentConfig[configuration.Count];
            for (var i = 0; i < frozen.Length; i++)
            {
                frozen[i] = configuration[i];
                if (frozen[i] == null) return CarrierBatchResult.Rejected;
            }

            return _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.Grant, code, configuration: frozen));
        }

        public CarrierBatchResult ActivateAbility(CarrierTarget target, int code, XParam parameter = null) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.Activate, code, parameter: parameter));

        public CarrierBatchResult CancelAbility(CarrierTarget target, int code) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.Cancel, code));

        public CarrierBatchResult EndAbility(CarrierTarget target, int code) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.End, code));

        public CarrierBatchResult RemoveAbility(CarrierTarget target, int code) =>
            _runtime.SubmitExtension(new AbilityCommand(target, AbilityAction.Remove, code));

        private enum AbilityAction { Grant, Activate, Cancel, End, Remove }

        private sealed class AbilityCommand : CarrierExtensionCommand
        {
            internal readonly AbilityAction Action;
            internal readonly int Code;
            internal readonly AbilityComponentConfig[] Configuration;
            internal readonly XParam Parameter;

            internal AbilityCommand(CarrierTarget target, AbilityAction action, int code,
                AbilityComponentConfig[] configuration = null, XParam parameter = null) : base(target) =>
                (Action, Code, Configuration, Parameter) = (action, code, configuration, parameter);
        }

        private sealed partial class Execution
        {
            private Status ExecuteAbility(EntityManager manager, Entity root, AbilityCommand command)
            {
                if (!manager.HasComponent<CAscBasicData>(root) || !manager.HasBuffer<BAbility>(root))
                    return Status.ValidationFailed;
                if (command.Action == AbilityAction.Grant) return CreateAbility(manager, root, command);

                List<Entity> toRemove = null;
                var abilities = manager.GetBuffer<BAbility>(root, isReadOnly: true);
                foreach (var link in abilities)
                {
                    var ability = link.Ability;
                    if (!manager.Exists(ability) || !manager.HasComponent<CAbilityBaseInfo>(ability)) continue;
                    var info = manager.GetComponentData<CAbilityBaseInfo>(ability);
                    if (info.Owner != root || info.Code != command.Code) continue;

                    switch (command.Action)
                    {
                        case AbilityAction.Activate:
                            if (command.Parameter != null && !manager.HasComponent<CAbilityActive>(ability) &&
                                manager.HasComponent<MCAbilityLogic>(ability))
                                manager.GetComponentObject<MCAbilityLogic>(ability)?.logic?.SetParam(command.Parameter);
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

            private static Status CreateAbility(EntityManager manager, Entity root, AbilityCommand command)
            {
                // 逻辑构造时就可读取最终的 Owner/Code；表格可能以 Level=0 占位。
                var info = new CAbilityBaseInfo { Code = command.Code, Owner = root, Level = 1 };
                foreach (var entry in command.Configuration)
                    if (entry is ConfAbilityBaseInfo metadata) info.Level = metadata.Level > 0 ? metadata.Level : 1;

                var ability = manager.CreateEntity(typeof(CAbilityBaseInfo));
                try
                {
                    manager.SetComponentData(ability, info);
                    foreach (var entry in command.Configuration)
                        if (entry is not ConfAbilityBaseInfo) entry.LoadToGameplayAbilityEntity(manager, ability);
                    manager.GetBuffer<BAbility>(root).Add(new BAbility { Ability = ability });
                    return Status.Succeeded;
                }
                catch
                {
                    try { CleanupAbilityHelper.DisposeAllAbilityNativeArrays(manager, ability); }
                    finally { if (manager.Exists(ability)) manager.DestroyEntity(ability); }
                    throw;
                }
            }
        }
    }
}
