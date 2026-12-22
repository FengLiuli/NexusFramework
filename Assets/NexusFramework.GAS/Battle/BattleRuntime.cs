using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.GAS.Events;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.GAS.ECS
{
    /// <summary>把 GAS 请求交给 Carrier 所属 World 执行，并只从已发布快照提供查询。</summary>
    public sealed partial class BattleRuntime : AbstractService, IAbilityWorldService
    {
        private readonly ECSRuntimeService _runtime;
        private Execution _execution;

        public BattleRuntime(ECSRuntimeService runtime) => _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));

        EntityManager IAbilityWorldService.EntityManager => _runtime.Entities;

        /// <summary>兼容未提供类型目录的独立 ECS 宿主。</summary>
        public void Install(float fixedStep, IAbilityConfigProvider configuration, IReadOnlyDictionary<int, string> tagCodes = null) =>
            Install(fixedStep, configuration, tagCodes, null);

        /// <summary>安装本 World 的战斗系统与配对目录，不接管目录生命周期。</summary>
        public void Install(float fixedStep, IAbilityConfigProvider configuration, IReadOnlyDictionary<int, string> tagCodes,
            BattleTypeRegistry types)
        {
            if (_execution != null) throw new InvalidOperationException("Battle execution is already installed.");
            if (float.IsNaN(fixedStep) || float.IsInfinity(fixedStep) || fixedStep <= 0f)
                throw new ArgumentOutOfRangeException(nameof(fixedStep));
            var execution = new Execution(_runtime, Architecture, fixedStep, configuration, tagCodes, types);
            _runtime.AttachExtension(execution);
            _execution = execution;
        }

        public CarrierBatchResult Enable(CarrierTarget target, int level = 1) =>
            EnableConfigured(target, new BattleActorDefinition(level));

        public CarrierBatchResult Create(string typeKey, int level = 1) =>
            CreateConfigured(typeKey, new BattleActorDefinition(level));

        /// <summary>先复制并验证效果组件，再排队；无效定义不分配效果实体。</summary>
        public CarrierBatchResult ApplyEffect(CarrierTarget target, GameplayEffectComponentConfig[] configuration, CarrierTarget? source = null)
        {
            if (_execution == null || configuration == null || configuration.Length == 0) return CarrierBatchResult.Rejected;
            var command = new EffectCommand(target, source, configuration);
            return _execution.CanApply(command.Configuration) ? _runtime.SubmitExtension(command) : CarrierBatchResult.Rejected;
        }

        public bool TryGetLevel(int carrierId, out int level)
        {
            level = 0;
            if (!_runtime.Published.TryGet(carrierId, out var row) || row.Extension is not int published) return false;
            level = published;
            return true;
        }

        protected override void OnInit() { }

        protected override void OnDeinit() => _execution = null;

        private sealed class EnableCommand : CarrierExtensionCommand
        {
            internal readonly BattleActorDefinition Definition;
            internal readonly GameObject Presentation;
            internal EnableCommand(CarrierTarget target, BattleActorDefinition definition, GameObject presentation) : base(target) =>
                (Definition, Presentation) = (definition, presentation);
        }

        /// <summary>效果命令只持有本次请求的独立配方。</summary>
        private sealed class EffectCommand : CarrierExtensionCommand
        {
            internal readonly GameplayEffectComponentConfig[] Configuration;
            /// <summary>捕获效果、来源和目标，不共享嵌套的外部参数。</summary>
            internal EffectCommand(CarrierTarget target, CarrierTarget? source, GameplayEffectComponentConfig[] configuration)
                : base(target, source) => Configuration = BattleDefinitionCopy.Effect(configuration);
        }

        /// <summary>持有单个 World 的战斗资源，在 Carrier 执行阶段消费命令并收集发布事件。</summary>
        private sealed partial class Execution : ICarrierWorldExtension, ICarrierSnapshotExtension, ICarrierModifierSource
        {
            public void Collect(ECSCarrierService.BoundAttribute field, List<CarrierModifier> modifiers,
                out double? min, out double? max) =>
                BattleAttributes.CollectModifiers(_world.EntityManager, field, modifiers, out min, out max);

            public object Capture(Entity root)
            {
                var manager = _world.EntityManager;
                return manager.HasComponent<CAscBasicData>(root) ? manager.GetComponentData<CAscBasicData>(root).Level : null;
            }

            private readonly ECSRuntimeService _runtime;
            private readonly IArchitecture _architecture;
            private readonly float _fixedStep;
            private readonly IAbilityConfigProvider _configuration;
            private readonly IReadOnlyDictionary<int, string> _tagCodes;
            private readonly BattlePresentation _presentation = new();
            private readonly List<Action> _notifications = new();
            private World _world;
            private SGLogic _logic;
            private SysGrpDisplay _display;
            private Entity _timer;
            private Entity _tagMap;
            private double _remaining;
            private double _logicTime;
            private double _frameTime;

            private readonly BattleTypeRegistry _types;

            /// <summary>捕获 World 的启动参数；标签代码表不再受传入字典的后续改动影响。</summary>
            internal Execution(ECSRuntimeService runtime, IArchitecture architecture, float fixedStep, IAbilityConfigProvider configuration,
                IReadOnlyDictionary<int, string> tagCodes, BattleTypeRegistry types)
            {
                _types = types;
                (_runtime, _architecture, _fixedStep, _configuration) = (runtime, architecture, fixedStep, configuration);
                var codes = new Dictionary<int, string>();
                if (tagCodes != null)
                    foreach (var pair in tagCodes) codes.Add(pair.Key, pair.Value);
                _tagCodes = codes;
            }

            /// <summary>判断标签代码是否属于这个 World 的启动定义。</summary>
            internal bool HasTagCode(int code) => _tagCodes.ContainsKey(code);

            /// <summary>安装执行系统，让技能和标签解析共同绑定当前 World。</summary>
            public void Initialize(World world)
            {
                _world = world;
                var manager = world.EntityManager;
                AbilityLogicFactory.BindWorld(manager, _architecture, _configuration, _presentation, _types);
                BattleTags.Install(manager, (ECSTagService)_architecture.GetService<ITagService>(), _tagCodes);
                _timer = manager.CreateSingleton<GlobalTimer>();
                _tagMap = manager.CreateSingleton<SingletonGameplayTagMap>();
                manager.SetComponentData(_tagMap, new SingletonGameplayTagMap { Map = new NativeHashMap<int, ComGameplayTag>(1, Allocator.Persistent) });
                // Advance 自行推进逻辑与表现，不安装不会被更新的 Simulation 组和命令缓冲。
                (_logic, _display) = BattleSystemSchedule.CreateGroups(world, forwardEvents: false);
                GASInternalBridge.GetFor(manager).CaptureEvent = CaptureEvent;
            }

            public Status Execute(CarrierExtensionCommand command, Entity root, Entity related, HashSet<int> changed)
            {
                var manager = _world.EntityManager;
                switch (command)
                {
                    case EnableCommand enable:
                        return enable.Definition.Level > 0 ? EnableActor(manager, root, enable) : Status.ValidationFailed;
                    case AttributesCommand attributes:
                        return manager.HasBuffer<BGameplayEffect>(root) &&
                            BattleAttributes.Attach(manager, root, Carriers, _attributeSets, new[] { attributes.Set })
                            ? Status.Succeeded : Status.ValidationFailed;
                    case EffectCommand effect:
                        if (!manager.HasBuffer<BGameplayEffect>(root) || related != Entity.Null &&
                            !manager.HasBuffer<BGameplayEffect>(related)) return Status.ValidationFailed;
                        EffectExecution.Enqueue(manager, root, related, effect.Configuration);
                        return Status.Succeeded;
                    case AbilityCommand ability:
                        return ExecuteAbility(manager, root, ability);
                    default:
                        return Status.ValidationFailed;
                }
            }

            public void BeforeRootDestroyed(int carrierId, Entity root, HashSet<int> changed)
            {
                var manager = _world.EntityManager;
                if (manager.HasBuffer<BGameplayEffect>(root))
                    SDestroyEffects.ReclaimCarrier(manager, root, manager.GetComponentData<GlobalTimer>(_timer));
                _presentation.UnbindGameObject(root);
            }

            public void Advance(float elapsedSeconds, HashSet<int> changed)
            {
                _remaining += elapsedSeconds;
                _frameTime += elapsedSeconds;
                while (_remaining >= _fixedStep && !IsClosing)
                {
                    _remaining -= _fixedStep;
                    _logicTime += _fixedStep;
                    _world.SetTime(new Unity.Core.TimeData(_logicTime, _fixedStep));
                    _logic.Update();
                }
                if (IsClosing) return;
                _world.SetTime(new Unity.Core.TimeData(_frameTime, elapsedSeconds));
                _display.Update();
                var manager = _world.EntityManager;
                manager.CompleteAllTrackedJobs();
                BattleAttributes.CollectChanged(manager, changed);
                BattleTags.CollectChanged(manager, changed);
            }

            private bool IsClosing => _runtime.ClosingRequested;

            private void CaptureEvent(object evt)
            {
                var manager = _world.EntityManager;
                switch (evt)
                {
                    case AttributeChangedEvent attribute when TryGetCarrierId(manager, attribute.Target, out var target):
                        QueueNotification(new GASAttributeChangedEvent
                        {
                            CarrierId = target, AttrSetCode = attribute.AttrSetCode, AttrCode = attribute.AttrCode,
                            OldValue = attribute.OldValue, NewValue = attribute.NewValue
                        });
                        break;
                    case AbilityActivatedEvent ability when TryGetCarrierId(manager, ability.Owner, out var owner):
                        QueueNotification(new GASAbilityActivatedEvent
                        {
                            CarrierId = owner, AbilityCode = ability.AbilityCode, Success = true
                        });
                        break;
                }
            }

            private void QueueNotification<T>(T evt) where T : struct =>
                _notifications.Add(() => _runtime.PublishFrameEvent(evt));

            private static bool TryGetCarrierId(EntityManager manager, Entity entity, out int id)
            {
                id = 0;
                if (!manager.Exists(entity) || !manager.HasComponent<ECSCarrierService.CarrierRoot>(entity)) return false;
                id = manager.GetComponentData<ECSCarrierService.CarrierRoot>(entity).Id;
                return true;
            }

            public void Publish()
            {
                foreach (var notify in _notifications) notify();
                _notifications.Clear();
            }

            /// <summary>回收战斗实体与 World 所有的表现绑定；移除 Cue 时仍可解析原绑定。</summary>
            public void Shutdown()
            {
                try
                {
                    if (_world is not { IsCreated: true }) return;
                    var manager = _world.EntityManager;
                    try
                    {
                        var timer = manager.Exists(_timer) ? manager.GetComponentData<GlobalTimer>(_timer) : default;
                        using var rootsQuery = manager.CreateEntityQuery(ComponentType.ReadOnly<BGameplayEffect>(),
                            ComponentType.ReadOnly<ECSCarrierService.CarrierRoot>());
                        using var roots = rootsQuery.ToEntityArray(Allocator.Temp);
                        // 所有根共用这份绑定，回收一个根时不能提前解除其他 Cue 依赖的表现对象。
                        foreach (var root in roots) SDestroyEffects.ReclaimCarrier(manager, root, timer);
                    }
                    finally
                    {
                        if (manager.Exists(_tagMap))
                        {
                            var map = manager.GetComponentData<SingletonGameplayTagMap>(_tagMap).Map;
                            if (map.IsCreated) map.Dispose();
                            manager.DestroyEntity(_tagMap);
                        }
                    }
                }
                finally
                {
                    _presentation.Clear();
                }
            }
        }
    }

    internal static class EffectExecution
    {
        internal static void Enqueue(EntityManager manager, Entity target, Entity source, GameplayEffectComponentConfig[] configuration)
        {
            var effect = manager.CreateEntity();
            try
            {
                foreach (var entry in configuration) entry.LoadToGameplayEffectEntity(manager, effect);
                manager.AddComponentData(effect, new CEffectInUsage { Source = source, Target = target });
                manager.AddComponent<WipInstantiateEffect>(effect);
            }
            catch
            {
                SDestroyEffects.DisposePrototype(manager, effect);
                throw;
            }
        }
    }
}
