using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public static class BattleSystemSchedule
    {
        public static void Install(World world, float fixedStep, bool forwardEvents = true)
        {
            world.CreateSystemManaged<InitializationSystemGroup>();
            var sgSimulation = world.CreateSystemManaged<SimulationSystemGroup>();
            world.CreateSystemManaged<PresentationSystemGroup>();
            // FixedStep 必须在同一 Simulation 组的 BeginSimulation 命令缓冲回放后运行。
            sgSimulation.AddSystemToUpdateList(world.GetOrCreateSystemManaged<BeginSimulationEntityCommandBufferSystem>());
            var sgFixedStepSimulation = world.CreateSystemManaged<FixedStepSimulationSystemGroup>();
            sgFixedStepSimulation.RateManager = new RateUtils.FixedRateSimpleManager(fixedStep);
            sgSimulation.AddSystemToUpdateList(sgFixedStepSimulation);

            var (sgLogic, sgDisplay) = CreateGroups(world, forwardEvents);
            sgFixedStepSimulation.AddSystemToUpdateList(sgLogic);
            sgSimulation.AddSystemToUpdateList(sgDisplay);
            sgSimulation.SortSystems();
        }

        internal static (SGLogic Logic, SysGrpDisplay Display) CreateGroups(World world, bool forwardEvents)
        {
            var sgLogic = world.CreateSystemManaged<SGLogic>();
            var sgAbility = world.CreateSystemManaged<SGAbility>();
            var sgAttribute = world.CreateSystemManaged<SGAttribute>();
            var sgEffect = world.CreateSystemManaged<SGEffect>();
            sgLogic.AddSystemToUpdateList(world.CreateSystem<SGlobalTimer>());
            sgLogic.AddSystemToUpdateList(sgAbility);
            sgLogic.AddSystemToUpdateList(sgAttribute);
            sgLogic.AddSystemToUpdateList(sgEffect);
            sgLogic.SortSystems();

            sgAbility.AddSystemToUpdateList(world.CreateSystem<STryActivateAbility>());
            sgAbility.AddSystemToUpdateList(world.CreateSystem<STryCancelAbility>());
            sgAbility.AddSystemToUpdateList(world.CreateSystem<STryEndAbility>());
            sgAbility.AddSystemToUpdateList(world.CreateSystem<SAbilityTick>());
            sgAbility.SortSystems();

            sgAttribute.AddSystemToUpdateList(world.CreateSystem<SUpdateAttributeCurrentValue>());
            sgAttribute.SortSystems();

            var sgEffectCreate = world.CreateSystemManaged<SGEffectCreate>();
            var sgEffectOperation = world.CreateSystemManaged<SGEffectOperation>();
            var sgEffectDestroy = world.CreateSystemManaged<SGEffectDestroy>();
            var sgEffectTick = world.CreateSystemManaged<SGEffectTick>();
            sgEffect.AddSystemToUpdateList(sgEffectCreate);
            sgEffect.AddSystemToUpdateList(sgEffectOperation);
            sgEffect.AddSystemToUpdateList(sgEffectDestroy);
            sgEffect.AddSystemToUpdateList(sgEffectTick);
            sgEffect.SortSystems();

            var sgInstantiateEffect = world.CreateSystemManaged<SGInstantiateEffect>();
            sgInstantiateEffect.AddSystemToUpdateList(world.CreateSystem<SInstantiateEffect>());
            sgInstantiateEffect.SortSystems();
            sgEffectCreate.AddSystemToUpdateList(sgInstantiateEffect);
            sgEffectCreate.SortSystems();

            var sgCheckApplyEffect = world.CreateSystemManaged<SGCheckApplyEffect>();
            sgCheckApplyEffect.AddSystemToUpdateList(world.CreateSystem<SCheckApplicationRequiredTags>());
            sgCheckApplyEffect.AddSystemToUpdateList(world.CreateSystem<SCheckImmunityTags>());
            sgCheckApplyEffect.AddSystemToUpdateList(world.CreateSystem<SCheckApplyEnd>());
            sgCheckApplyEffect.SortSystems();

            var sgApplyEffect = world.CreateSystemManaged<SGApplyEffect>();
            sgApplyEffect.AddSystemToUpdateList(world.CreateSystem<SPlayCueOnApply>());
            sgApplyEffect.AddSystemToUpdateList(world.CreateSystem<SRemoveEffectWithTags>());
            sgApplyEffect.AddSystemToUpdateList(world.CreateSystem<SApplyEnd>());

            var sgCheckActivateEffect = world.CreateSystemManaged<SGCheckActivateEffect>();
            sgCheckActivateEffect.AddSystemToUpdateList(world.CreateSystem<SCheckEffectActive>());
            sgCheckActivateEffect.SortSystems();

            var sgActivateEffect = world.CreateSystemManaged<SGActivateEffect>();
            sgActivateEffect.AddSystemToUpdateList(world.CreateSystem<SActivateEnd>());
            sgActivateEffect.AddSystemToUpdateList(world.CreateSystem<SAddGrantedAbility>());
            sgActivateEffect.AddSystemToUpdateList(world.CreateSystem<SAddModifiers>());
            sgActivateEffect.AddSystemToUpdateList(world.CreateSystem<SEffectAddGrantedTags>());
            sgActivateEffect.AddSystemToUpdateList(world.CreateSystem<SPlayCueOnActivate>());
            sgActivateEffect.AddSystemToUpdateList(world.CreateSystem<SSetEffectActive>());
            sgActivateEffect.AddSystemToUpdateList(world.CreateSystem<SPlayCueOnTick>());
            sgActivateEffect.SortSystems();

            var sgDeactivateEffect = world.CreateSystemManaged<SGDeactivateEffect>();
            sgDeactivateEffect.AddSystemToUpdateList(world.CreateSystem<SDeactivateEnd>());
            sgDeactivateEffect.AddSystemToUpdateList(world.CreateSystem<SRemoveGrantedAbility>());
            sgDeactivateEffect.AddSystemToUpdateList(world.CreateSystem<SRemoveModifiers>());
            sgDeactivateEffect.AddSystemToUpdateList(world.CreateSystem<SEffectRemoveGrantedTags>());
            sgDeactivateEffect.AddSystemToUpdateList(world.CreateSystem<SPlayCueOnDeactivate>());
            sgDeactivateEffect.AddSystemToUpdateList(world.CreateSystem<SSetEffectDeactive>());
            sgDeactivateEffect.AddSystemToUpdateList(world.CreateSystem<SStopCueOnTick>());
            sgDeactivateEffect.SortSystems();

            var sgRemoveEffect = world.CreateSystemManaged<SGRemoveEffect>();
            sgRemoveEffect.AddSystemToUpdateList(world.CreateSystem<SEffectRemoveEnd>());
            sgRemoveEffect.AddSystemToUpdateList(world.CreateSystem<SPlayCueOnRemove>());
            sgRemoveEffect.AddSystemToUpdateList(world.CreateSystem<SRemoveEffectFromAscBuffList>());
            sgRemoveEffect.AddSystemToUpdateList(world.CreateSystem<SRemoveGrantedAbilityOnRemove>());
            sgRemoveEffect.SortSystems();

            sgEffectOperation.AddSystemToUpdateList(sgCheckApplyEffect);
            sgEffectOperation.AddSystemToUpdateList(sgApplyEffect);
            sgEffectOperation.AddSystemToUpdateList(sgCheckActivateEffect);
            sgEffectOperation.AddSystemToUpdateList(sgActivateEffect);
            sgEffectOperation.AddSystemToUpdateList(sgDeactivateEffect);
            sgEffectOperation.AddSystemToUpdateList(sgRemoveEffect);

            sgEffectDestroy.AddSystemToUpdateList(world.CreateSystem<SDestroyEffects>());
            sgEffectDestroy.SortSystems();

            var sgRunningEffect = world.CreateSystemManaged<SGRunningEffect>();
            sgRunningEffect.AddSystemToUpdateList(world.CreateSystem<SEffectDurationTick>());
            sgRunningEffect.AddSystemToUpdateList(world.CreateSystem<SEffectPeriodTick>());
            sgRunningEffect.AddSystemToUpdateList(world.CreateSystem<SEffectStackingTick>());
            sgRunningEffect.SortSystems();
            sgEffectTick.AddSystemToUpdateList(sgRunningEffect);
            sgEffectTick.SortSystems();

            var sgInstantEffectApply = world.CreateSystemManaged<SGInstantEffect>();
            sgInstantEffectApply.AddSystemToUpdateList(world.CreateSystem<SExecuteInstantEffectModifiers>());
            sgInstantEffectApply.AddSystemToUpdateList(world.CreateSystem<SExecuteInstantEffectEnd>());
            sgInstantEffectApply.SortSystems();

            var sgDurationalEffectApply = world.CreateSystemManaged<SGDurationalEffect>();
            sgDurationalEffectApply.AddSystemToUpdateList(world.CreateSystem<SAddEffectToAscBuffList>());
            sgDurationalEffectApply.AddSystemToUpdateList(world.CreateSystem<SCheckEffectStacking>());
            sgDurationalEffectApply.AddSystemToUpdateList(world.CreateSystem<SPlayCueOnAdd>());
            sgDurationalEffectApply.SortSystems();

            sgApplyEffect.AddSystemToUpdateList(sgInstantEffectApply);
            sgApplyEffect.AddSystemToUpdateList(sgDurationalEffectApply);
            // 父组会递归排序。等两类效果都加入 Apply 后再解析 Cue、标签移除和清理的顺序约束。
            sgEffectOperation.SortSystems();

            var sgDisplay = world.CreateSystemManaged<SysGrpDisplay>();
            sgDisplay.AddSystemToUpdateList(world.CreateSystem<SCueStart>());
            sgDisplay.AddSystemToUpdateList(world.CreateSystem<SCueTick>());
            sgDisplay.AddSystemToUpdateList(world.CreateSystem<SCueEnd>());
            sgDisplay.AddSystemToUpdateList(world.CreateSystem<SCueDestroy>());
            // 即使由宿主主动排空队列，也要创建转发器以初始化当前 World 的事件队列。
            var eventForwarder = world.CreateSystem<SEventForwarder>();
            if (forwardEvents)
            {
                sgDisplay.AddSystemToUpdateList(eventForwarder);
            }
            sgDisplay.SortSystems();

            return (sgLogic, sgDisplay);
        }
    }
}
