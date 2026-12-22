using System.Collections.Generic;
using NexusFramework.DataCarrier;
using Unity.Collections;
using NexusFramework.GAS.ECS;
using NexusFramework.Identity;
using NUnit.Framework;
using Unity.Entities;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.ECS.Tests
{
    public sealed class BattleRuntimeTests
    {
        private const string TypeKey = "core:battle-test/actor";
        private const float FixedStep = 0.125f;

        [Test]
        public void ManualBattleOwnsFixedStepsWithoutAnIdleCommandBuffer()
        {
            using var host = new Host();
            host.Start();
            var world = host.Entities.World;
            Assert.That(world.GetExistingSystemManaged<BeginSimulationEntityCommandBufferSystem>(), Is.Null);
            Assert.That(world.GetExistingSystemManaged<FixedStepSimulationSystemGroup>(), Is.Null);

            host.Advance(FixedStep * 2.5f);
            Assert.That(TimerFrame(host), Is.EqualTo(2));
            host.Advance(FixedStep * 0.5f);
            Assert.That(TimerFrame(host), Is.EqualTo(3));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WorldLoopPlaysCommandsBeforeFixedStepRegardlessOfEventForwarding(bool forwardEvents)
        {
            using var world = new World("BattleSystemSchedule");
            var manager = world.EntityManager;
            var timer = manager.CreateSingleton<GlobalTimer>();
            manager.CreateSingleton<SingletonGameplayTagMap>();
            BattleSystemSchedule.Install(world, FixedStep, forwardEvents);

            var begin = world.GetExistingSystemManaged<BeginSimulationEntityCommandBufferSystem>();
            Assert.That(begin, Is.Not.Null);
            var display = world.GetExistingSystemManaged<SysGrpDisplay>();
            using var systems = display.GetAllSystems();
            Assert.That(systems.AsArray().IndexOf(world.GetExistingSystem<SEventForwarder>()) >= 0,
                Is.EqualTo(forwardEvents));

            // 若命令在战斗逻辑之后回放，计时器会停在 41。若没有回放，它只会加到 1。
            begin.CreateCommandBuffer().SetComponent(timer, new GlobalTimer { Frame = 41 });
            world.Update();
            Assert.That(manager.GetComponentData<GlobalTimer>(timer).Frame, Is.EqualTo(42));
        }

        [Test]
        public void ApplyOrdersCueAndTagRemovalBeforeBothEffectsAndCleanupAfterThem()
        {
            using var host = new Host();
            var warnings = new List<string>();
            void Capture(string message, string stack, UnityEngine.LogType type)
            {
                if (type == UnityEngine.LogType.Warning && message.Contains("Unity.Entities.Update") &&
                    (message.Contains(nameof(SGInstantEffect)) || message.Contains(nameof(SGDurationalEffect))))
                    warnings.Add(message);
            }

            UnityEngine.Application.logMessageReceived += Capture;
            try
            {
                host.Start();
            }
            finally
            {
                UnityEngine.Application.logMessageReceived -= Capture;
            }

            var world = host.Entities.World;
            using var systems = world.GetExistingSystemManaged<SGApplyEffect>().GetAllSystems();
            var order = systems.AsArray();
            var cue = order.IndexOf(world.GetExistingSystem<SPlayCueOnApply>());
            var remove = order.IndexOf(world.GetExistingSystem<SRemoveEffectWithTags>());
            var instant = order.IndexOf(world.GetExistingSystem<SGInstantEffect>());
            var duration = order.IndexOf(world.GetExistingSystem<SGDurationalEffect>());
            var cleanup = order.IndexOf(world.GetExistingSystem<SApplyEnd>());

            Assert.That(cue, Is.GreaterThanOrEqualTo(0));
            Assert.That(remove, Is.GreaterThanOrEqualTo(0));
            foreach (var effect in new[] { instant, duration })
            {
                Assert.That(effect, Is.GreaterThan(cue));
                Assert.That(effect, Is.GreaterThan(remove));
                Assert.That(effect, Is.LessThan(cleanup));
            }
            // 事后重排能得到相同列表，但安装过程中不应出现找不到子组的约束。
            Assert.That(warnings, Is.Empty);
        }

        [Test]
        public void EnableReusesThePublishedCarrierRoot()
        {
            using var host = new Host();
            host.Start();
            var create = host.Submit(CarrierOperation.CreateCarrier(TypeKey));
            host.Advance();
            var id = Succeeded(create);
            var root = host.Root(id);
            var manager = host.Entities;
            Assert.That(manager.HasComponent<CAscBasicData>(root), Is.False);
            Assert.That(host.Battle.TryGetLevel(id, out _), Is.False);

            var enable = Queued(host.Battle.Enable(id, level: 4));
            host.Runtime.EndFrame();

            Assert.That(enable.IsCompleted, Is.False);
            Assert.That(host.Battle.TryGetLevel(id, out _), Is.False);
            Assert.That(manager.GetComponentData<CAscBasicData>(root).Level, Is.EqualTo(4));
            Assert.That(manager.HasBuffer<BAbility>(root), Is.True);
            Assert.That(manager.HasBuffer<BGameplayEffect>(root), Is.True);

            host.Begin();
            Assert.That(Succeeded(enable), Is.EqualTo(id));
            Assert.That(host.Root(id), Is.EqualTo(root));
            Assert.That(host.Carrier.TotalCarrierCount, Is.EqualTo(1));
            Assert.That(PublishedLevel(host, id), Is.EqualTo(4));
        }

        [Test]
        public void CreateAndEnablePublishTogetherInOneFrame()
        {
            using var host = new Host();
            host.Start();
            var create = Queued(host.Battle.Create(TypeKey, level: 7));
            host.Runtime.EndFrame();

            Assert.That(create.IsCompleted, Is.False);
            Assert.That(host.Carrier.TotalCarrierCount, Is.Zero);

            host.Begin();
            Assert.That(create.Results.Count, Is.EqualTo(2));
            var id = Succeeded(create);
            Assert.That(Succeeded(create, index: 1), Is.EqualTo(id));
            Assert.That(host.Carrier.TotalCarrierCount, Is.EqualTo(1));
            Assert.That(PublishedLevel(host, id), Is.EqualTo(7));
            Assert.That(host.Entities.GetComponentData<CAscBasicData>(host.Root(id)).Level, Is.EqualTo(7));
        }

        [Test]
        public void EnableBoundToAnOldGenerationCannotEnableAReusedCarrierId()
        {
            using var host = new Host();
            host.Start();
            var create = host.Submit(CarrierOperation.CreateCarrier(TypeKey));
            host.Advance();
            var id = Succeeded(create);
            var original = host.Root(id);

            var destroy = host.Submit(CarrierOperation.DestroyCarrier(id));
            host.Runtime.EndFrame();
            Assert.That(host.Carrier.IsCarrierValid(id), Is.True);
            Assert.That(host.Entities.Exists(original), Is.False);

            // 在销毁结果发布前提交，Enable 仍绑定到上一份快照里的实体代次。
            var stale = Queued(host.Battle.Enable(id, level: 9));
            var replacement = host.Submit(CarrierOperation.CreateCarrier(TypeKey));
            host.Begin();
            Assert.That(Succeeded(destroy), Is.EqualTo(id));
            Assert.That(host.Carrier.IsCarrierValid(id), Is.False);

            host.Advance();
            Assert.That(Succeeded(replacement), Is.EqualTo(id));
            Assert.That(stale.Results[0].Status, Is.EqualTo(Status.Conflict));
            var current = host.Root(id);
            Assert.That(current, Is.Not.EqualTo(original));
            Assert.That(host.Entities.HasComponent<CAscBasicData>(current), Is.False);
            Assert.That(host.Battle.TryGetLevel(id, out _), Is.False);
        }

        [Test]
        public void DestroyConflictsWithEnableEvenWhenEnableWasSubmittedFirst()
        {
            using var host = new Host();
            host.Start();
            var create = host.Submit(CarrierOperation.CreateCarrier(TypeKey));
            host.Advance();
            var id = Succeeded(create);
            var root = host.Root(id);

            var enable = Queued(host.Battle.Enable(id));
            var destroy = host.Submit(CarrierOperation.DestroyCarrier(id));
            host.Advance();

            Assert.That(enable.Results[0].Status, Is.EqualTo(Status.Conflict));
            Assert.That(Succeeded(destroy), Is.EqualTo(id));
            Assert.That(host.Carrier.IsCarrierValid(id), Is.False);
            Assert.That(host.Entities.Exists(root), Is.False);
            Assert.That(host.Battle.TryGetLevel(id, out _), Is.False);
        }

        [Test]
        public void TwoArchitecturesKeepBattleStateAndFixedStepClocksInSeparateWorlds()
        {
            using var first = new Host(instanceId: 1);
            using var second = new Host(instanceId: 2, fixedStep: FixedStep * 2);
            var defaultWorld = World.DefaultGameObjectInjectionWorld;
            first.Start();
            second.Start();
            Assert.That(first.GetService<BattleRuntime>(), Is.SameAs(first.GetService<IAbilityWorldService>()));
            Assert.That(second.GetService<BattleRuntime>(), Is.SameAs(second.GetService<IAbilityWorldService>()));
            var firstWorld = first.Entities.World;
            var secondWorld = second.Entities.World;
            Assert.That(firstWorld, Is.Not.SameAs(secondWorld));
            Assert.That(firstWorld, Is.Not.SameAs(defaultWorld));
            Assert.That(secondWorld, Is.Not.SameAs(defaultWorld));
            Assert.That(World.DefaultGameObjectInjectionWorld, Is.SameAs(defaultWorld));

            var firstCreate = Queued(first.Battle.Create(TypeKey, level: 3));
            var secondCreate = Queued(second.Battle.Create(TypeKey, level: 8));
            first.Advance(FixedStep);
            var id = Succeeded(firstCreate);
            Assert.That(secondCreate.IsCompleted, Is.False);
            Assert.That(second.Battle.TryGetLevel(id, out _), Is.False);
            Assert.That(TimerFrame(first), Is.EqualTo(1));
            Assert.That(TimerFrame(second), Is.Zero);

            second.Advance(FixedStep);
            Assert.That(Succeeded(secondCreate), Is.EqualTo(id));
            Assert.That(PublishedLevel(first, id), Is.EqualTo(3));
            Assert.That(PublishedLevel(second, id), Is.EqualTo(8));
            Assert.That(TimerFrame(second), Is.Zero);

            second.Advance(FixedStep);
            Assert.That(TimerFrame(second), Is.EqualTo(1));
            Assert.That(TimerFrame(first), Is.EqualTo(1));

            first.Shutdown();
            Assert.That(firstWorld.IsCreated, Is.False);
            Assert.That(secondWorld.IsCreated, Is.True);
            Assert.That(World.DefaultGameObjectInjectionWorld, Is.SameAs(defaultWorld));
            second.Advance(FixedStep * 2);
            Assert.That(TimerFrame(second), Is.EqualTo(2));
            Assert.That(PublishedLevel(second, id), Is.EqualTo(8));
            Assert.That(second.Entities.GetComponentData<CAscBasicData>(second.Root(id)).Level, Is.EqualTo(8));
        }

        [Test]
        public void DestroyingSourceReclaimsAppliedAndPendingEffectsOnSurvivingTarget()
        {
            using var host = new Host();
            host.Start();
            var sourceCreate = Queued(host.Battle.Create(TypeKey));
            var targetCreate = Queued(host.Battle.Create(TypeKey, level: 6));
            host.Advance();
            var sourceId = Succeeded(sourceCreate);
            var targetId = Succeeded(targetCreate);
            var source = host.Root(sourceId);
            var target = host.Root(targetId);
            var manager = host.Entities;
            var config = new GameplayEffectComponentConfig[] { new ConfDuration { duration = 50, timeUnit = TimeUnit.Frame } };

            var apply = Queued(host.Battle.ApplyEffect(targetId, config, sourceId));
            host.Advance(FixedStep * 3);
            Assert.That(Succeeded(apply), Is.EqualTo(targetId));
            Assert.That(manager.GetBuffer<BGameplayEffect>(target).Length, Is.EqualTo(1));
            var applied = manager.GetBuffer<BGameplayEffect>(target)[0].GameplayEffect;
            Assert.That(manager.GetComponentData<CDuration>(applied).active, Is.True);

            var enqueue = Queued(host.Battle.ApplyEffect(targetId, config, sourceId));
            host.Advance();
            Assert.That(Succeeded(enqueue), Is.EqualTo(targetId));
            using var pendingQuery = manager.CreateEntityQuery(ComponentType.ReadOnly<WipInstantiateEffect>());
            var pending = pendingQuery.GetSingletonEntity();
            var usage = manager.GetComponentData<CEffectInUsage>(pending);
            Assert.That(usage.Source, Is.EqualTo(source));
            Assert.That(usage.Target, Is.EqualTo(target));
            Assert.That(manager.GetBuffer<BGameplayEffect>(target).Length, Is.EqualTo(1));

            var blocked = Queued(host.Battle.ApplyEffect(targetId, config, sourceId));
            var destroy = host.Submit(CarrierOperation.DestroyCarrier(sourceId));
            host.Advance();

            Assert.That(Succeeded(destroy), Is.EqualTo(sourceId));
            Assert.That(blocked.Results[0].Status, Is.EqualTo(Status.Conflict));
            Assert.That(host.Battle.TryGetLevel(sourceId, out _), Is.False);
            Assert.That(manager.Exists(source), Is.False);
            Assert.That(manager.Exists(applied), Is.False);
            Assert.That(manager.Exists(pending), Is.False);
            Assert.That(pendingQuery.IsEmptyIgnoreFilter, Is.True);
            Assert.That(host.Root(targetId), Is.EqualTo(target));
            Assert.That(manager.GetBuffer<BGameplayEffect>(target).Length, Is.Zero);
            Assert.That(PublishedLevel(host, targetId), Is.EqualTo(6));

            var frame = TimerFrame(host);
            host.Advance(FixedStep);
            Assert.That(TimerFrame(host), Is.EqualTo(frame + 1));
            using var usageQuery = manager.CreateEntityQuery(ComponentType.ReadOnly<CEffectInUsage>());
            Assert.That(usageQuery.IsEmptyIgnoreFilter, Is.True);
            Assert.That(host.Root(targetId), Is.EqualTo(target));
            Assert.That(manager.GetBuffer<BGameplayEffect>(target).Length, Is.Zero);
        }

        private static CarrierBatchReceipt Queued(CarrierBatchResult result)
        {
            Assert.That(result.State, Is.EqualTo(CarrierBatchState.Queued));
            return result.Receipt;
        }

        private static int Succeeded(CarrierBatchReceipt receipt, int index = 0)
        {
            Assert.That(receipt.IsCompleted, Is.True);
            Assert.That(receipt.Results[index].Status, Is.EqualTo(Status.Succeeded));
            return receipt.Results[index].CarrierId;
        }

        private static int PublishedLevel(Host host, int id)
        {
            Assert.That(host.Battle.TryGetLevel(id, out var level), Is.True);
            return level;
        }

        private static int TimerFrame(Host host)
        {
            using var query = host.Entities.CreateEntityQuery(ComponentType.ReadOnly<GlobalTimer>());
            return query.GetSingleton<GlobalTimer>().Frame;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CuePlayback_UsesLiveHierarchicalTagsInProduction(bool blocked)
        {
            using var host = new Host(tagCodes: new Dictionary<int, string>
            {
                [1] = "test.cue.ready",
                [2] = "test.cue.ready.child",
                [3] = "test.cue.blocked"
            });
            host.Start();
            var created = Queued(host.Battle.Create(TypeKey, level: 1));
            host.Advance();
            var manager = host.Entities;
            var root = host.Root(Succeeded(created));
            Assert.That(BattleTags.AddFixed(manager, root, 2), Is.True);
            if (blocked) Assert.That(BattleTags.AddFixed(manager, root, 3), Is.True);

            using var required = new NativeArray<int>(new[] { 1 }, Allocator.Temp);
            using var forbidden = new NativeArray<int>(new[] { 3 }, Allocator.Temp);
            var cue = CreatePlaybackProbe(manager);
            try
            {
                manager.AddComponentData(cue, new CPlayRequiredTags
                {
                    requirement = new TagRequirementData { all = required }
                });
                manager.AddComponentData(cue, new CPlayImmunitedTags
                {
                    requirement = new TagRequirementData { none = forbidden }
                });
                CueHelper.TryPlayCueOnAsc(manager, root, cue, Entity.Null);
                Assert.That(manager.IsComponentEnabled<ECCuePlayable>(cue), Is.EqualTo(!blocked));
            }
            finally { manager.DestroyEntity(cue); }
        }

        [Test]
        public void CuePlayback_LegacyWorldUsesExactFixedTags()
        {
            using var world = new World("legacy-cue-test");
            var manager = world.EntityManager;
            var root = manager.CreateEntity();
            manager.AddBuffer<BFixedTag>(root);
            using var required = new NativeArray<int>(new[] { 1 }, Allocator.Temp);
            var cue = CreatePlaybackProbe(manager);
            manager.AddComponentData(cue, new CPlayRequiredTags
            {
                requirement = new TagRequirementData { all = required }
            });

            manager.GetBuffer<BFixedTag>(root).Add(new BFixedTag { tag = 2 });
            CueHelper.TryPlayCueOnAsc(manager, root, cue, Entity.Null);
            Assert.That(manager.IsComponentEnabled<ECCuePlayable>(cue), Is.False);
            manager.GetBuffer<BFixedTag>(root).Add(new BFixedTag { tag = 1 });
            CueHelper.TryPlayCueOnAsc(manager, root, cue, Entity.Null);
            Assert.That(manager.IsComponentEnabled<ECCuePlayable>(cue), Is.True);
            manager.DestroyEntity(cue);
        }

        private static Entity CreatePlaybackProbe(EntityManager manager)
        {
            var cue = manager.CreateEntity(typeof(ECCuePlayable), typeof(ECCuePlaying));
            manager.SetComponentEnabled<ECCuePlayable>(cue, false);
            manager.AddComponentObject(cue, new MCCue(new PlaybackProbe(manager)));
            return cue;
        }

        private sealed class PlaybackProbe : GameplayCueBase
        {
            internal PlaybackProbe(EntityManager manager) : base(manager) { }
            public override void InitParameters(XParam xParam) { }
        }

        private sealed class Host : Architecture
        {
            private readonly float _fixedStep;
            private readonly IReadOnlyDictionary<int, string> _tagCodes;
            internal readonly ECSRuntimeService Runtime = new();
            internal readonly ECSCarrierService Carrier;
            internal readonly BattleRuntime Battle;
            internal EntityManager Entities => GetService<IAbilityWorldService>().EntityManager;

            internal Host(byte instanceId = 0, float fixedStep = FixedStep,
                IReadOnlyDictionary<int, string> tagCodes = null) : base(instanceId)
            {
                _fixedStep = fixedStep;
                _tagCodes = tagCodes;
                Carrier = new ECSCarrierService(Runtime);
                Battle = new BattleRuntime(Runtime);
            }

            public override string ArchitectureType => "battle-runtime-test";

            protected override void RegisterComponents()
            {
                RegisterService(Runtime);
                RegisterService<ICarrierService>(Carrier);
                RegisterService<ITagService>(new ECSTagService(Runtime));
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
                RegisterService(Battle);
                RegisterService<IAbilityWorldService>(Battle);
            }

            protected override void OnInit()
            {
                Battle.Install(_fixedStep, configuration: null, tagCodes: _tagCodes);
                Assert.That(Carrier.RegisterType(TypeKey), Is.Positive);
            }

            internal void Start()
            {
                Initialize();
                Begin();
            }

            internal void Begin() => Assert.That(Runtime.TryBeginFrame(), Is.True);

            internal void Advance(float elapsedSeconds = 0f)
            {
                Runtime.EndFrame(elapsedSeconds);
                Begin();
            }

            internal CarrierBatchReceipt Submit(params CarrierOperation[] operations) => Queued(Carrier.Submit(operations));

            internal Entity Root(int id)
            {
                Assert.That(Carrier.TryGetStoredEntity(id, out var root), Is.True);
                return root;
            }
        }
    }
}
