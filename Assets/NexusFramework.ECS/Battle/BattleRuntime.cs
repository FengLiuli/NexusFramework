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
    public sealed partial class BattleRuntime : AbstractService, IAbilityWorldService
    {
        private readonly ECSRuntimeService _runtime;
        private Execution _execution;

        public BattleRuntime(ECSRuntimeService runtime) => _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));

        EntityManager IAbilityWorldService.EntityManager => _runtime.Entities;

        public void Install(float fixedStep, IAbilityConfigProvider configuration, IReadOnlyDictionary<int, string> tagCodes = null)
        {
            if (_execution != null) throw new InvalidOperationException("Battle execution is already installed.");
            if (float.IsNaN(fixedStep) || float.IsInfinity(fixedStep) || fixedStep <= 0f)
                throw new ArgumentOutOfRangeException(nameof(fixedStep));
            var execution = new Execution(Architecture, fixedStep, configuration, tagCodes);
            _runtime.AttachExtension(execution);
            _execution = execution;
        }

        public CarrierBatchResult Enable(CarrierTarget target, int level = 1) =>
            EnableConfigured(target, new BattleActorDefinition(level));

        public CarrierBatchResult Create(string typeKey, int level = 1) =>
            CreateConfigured(typeKey, new BattleActorDefinition(level));

        public CarrierBatchResult ApplyEffect(CarrierTarget target, GameplayEffectComponentConfig[] configuration, CarrierTarget? source = null) =>
            configuration == null || configuration.Length == 0
                ? CarrierBatchResult.Rejected
                : _runtime.SubmitExtension(new EffectCommand(target, source, configuration));

        public bool TryGetLevel(int carrierId, out int level)
        {
            level = 0;
            if (!_runtime.Published.TryGet(carrierId, out var row) || !row.BattleLevel.HasValue) return false;
            level = row.BattleLevel.Value;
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

        private sealed class EffectCommand : CarrierExtensionCommand
        {
            internal readonly GameplayEffectComponentConfig[] Configuration;
            internal EffectCommand(CarrierTarget target, CarrierTarget? source, GameplayEffectComponentConfig[] configuration)
                : base(target, source) => Configuration = (GameplayEffectComponentConfig[])configuration.Clone();
        }

        private sealed partial class Execution : ICarrierWorldExtension
        {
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

            internal Execution(IArchitecture architecture, float fixedStep, IAbilityConfigProvider configuration,
                IReadOnlyDictionary<int, string> tagCodes) =>
                (_architecture, _fixedStep, _configuration, _tagCodes) =
                    (architecture, fixedStep, configuration, tagCodes ?? new Dictionary<int, string>());

            public void Initialize(World world)
            {
                _world = world;
                var manager = world.EntityManager;
                AbilityLogicFactory.BindWorld(manager, _architecture, _configuration, _presentation);
                BattleTags.Install(manager, (ECSTagService)_architecture.GetService<ITagService>(), _tagCodes);
                _timer = manager.CreateSingleton<GlobalTimer>();
                _tagMap = manager.CreateSingleton<SingletonGameplayTagMap>();
                manager.SetComponentData(_tagMap, new SingletonGameplayTagMap { Map = new NativeHashMap<int, ComGameplayTag>(1, Allocator.Persistent) });
                BattleSystemSchedule.Install(world, _fixedStep, forwardEvents: false);
                GASInternalBridge.GetFor(manager).CaptureEvent = CaptureEvent;
                _logic = world.GetExistingSystemManaged<SGLogic>();
                _display = world.GetExistingSystemManaged<SysGrpDisplay>();
            }

            public Status Execute(CarrierExtensionCommand command, Entity root, Entity related, HashSet<int> changed)
            {
                var manager = _world.EntityManager;
                switch (command)
                {
                    case EnableCommand enable:
                        return enable.Definition.Level > 0 ? EnableActor(manager, root, enable) : Status.ValidationFailed;
                    case AttributesCommand attributes:
                        return manager.HasComponent<CAscBasicData>(root) &&
                            BattleAttributes.Attach(manager, root, Carriers, _attributeSets, new[] { attributes.Set })
                            ? Status.Succeeded : Status.ValidationFailed;
                    case EffectCommand effect:
                        if (!manager.HasComponent<CAscBasicData>(root) || related != Entity.Null &&
                            !manager.HasComponent<CAscBasicData>(related)) return Status.ValidationFailed;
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
                if (manager.HasComponent<CAscBasicData>(root))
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

            private IArchitectureLifecycleCoordinator Lifecycle => (IArchitectureLifecycleCoordinator)_architecture;
            private bool IsClosing => Lifecycle.IsClosing;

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
                _notifications.Add(() => Lifecycle.SendProtectedEvent(evt));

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

            public void Shutdown()
            {
                if (_world is not { IsCreated: true }) return;
                var manager = _world.EntityManager;
                var timer = manager.Exists(_timer) ? manager.GetComponentData<GlobalTimer>(_timer) : default;
                using var rootsQuery = manager.CreateEntityQuery(ComponentType.ReadOnly<CAscBasicData>());
                using var roots = rootsQuery.ToEntityArray(Allocator.Temp);
                try
                {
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
