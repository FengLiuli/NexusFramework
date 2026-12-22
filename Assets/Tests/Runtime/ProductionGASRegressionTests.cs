using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.GAS.Binding;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.Tests.Runtime
{
    /// <summary>用生产宿主回归技能、效果、属性、标签及表现绑定的逐帧发布。</summary>
    public sealed partial class ProductionGASRegressionTests
    {
        private const string ActorType = "test:gas-regression/actor";
        private const string CooldownTag = "test.gas.regression.cooldown";
        private const int ActorConfig = 1;
        private const int ActorLevel = 4;
        private const int Stats = 1;
        private const int Resources = 2;
        private const int ResourcesConfigId = 102;
        private const int Mana = 1;
        private const int Health = 2;
        private const int FirstAbility = 11;
        private const int SecondAbility = 12;
        private const int DamageEffect = 21;
        private const int Timeline = 31;
        private const int CooldownTagCode = 41;
        private const int MarkParent = 42, MarkChild = 43, Element = 44, Protected = 45, Shared = 46, Removed = 47;
        private const int ProtectedChild = 48;
        private const string SharedTag = "test.gas.dispel.shared", RemovedTag = "test.gas.dispel.removed";
        private const int TaskFrame = 2;
        private const int CooldownFrames = 20;
        private const float FixedStep = 0.125f;
        private const float Cost = 7f;
        private const float InitialHealth = 40f;
        private const float Damage = 9f;

        public sealed class DurationCueProbe : GameplayCueBase
        {
            public readonly List<UnityEngine.GameObject> Started = new();
            public readonly List<UnityEngine.GameObject> Stopped = new();
            public override void InitParameters(XParam xParam) { }
            public override void OnActivate(float time) => Started.Add(GetTargetAscGameObject());
            public override void OnDeactivate(float time) => Stopped.Add(GetTargetAscGameObject());
            public readonly List<UnityEngine.GameObject> Detached = new();
            public int DestroyCount;
            public override void OnRemove(float time) => Detached.Add(GetTargetAscGameObject());
            public override void OnDestroy(float time) => DestroyCount++;
        }

        public enum CueTermination { Dispel, DestroySource, DestroyTarget, DisposeHost }

        [TestCase(CueTermination.Dispel)]
        [TestCase(CueTermination.DestroySource)]
        [TestCase(CueTermination.DestroyTarget)]
        [TestCase(CueTermination.DisposeHost)]
        public void DurationCueTerminatesOnceOnBoundActor(CueTermination termination)
        {
            var presentation = new UnityEngine.GameObject("Forced Cue Target");
            try
            {
                DurationCueProbe cue;
                using (var host = new Host(30f, useTimeline: false))
                {
                    var source = CreateActor(host);
                    var created = RequireQueued(host.RequestCreateGASCarrier(ActorType, ActorConfig, presentation));
                    Advance(host);
                    var target = created.Results[0].CarrierId;
                    var model = host.GetModel<ConfigModel>();
                    var config = new NexusFramework.GAS.ECS.GameplayCueConfig(typeof(DurationCueProbe), new XParamNone());
                    model.RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
                    {
                        new ConfDuration { duration = -1, timeUnit = TimeUnit.Frame },
                        new ConfAssetTags { tags = new[] { MarkChild } },
                        new ConfCueOnTick { cues = new[] { config } }
                    });
                    AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, target, source), target);
                    var manager = host.GetService<IAbilityWorldService>().EntityManager;
                    using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<MCCue>());
                    var entity = query.GetSingletonEntity();
                    cue = (DurationCueProbe)manager.GetComponentObject<MCCue>(entity).cue;
                    var effect = cue.GetEffectEntity();
                    Assert.That(manager.Exists(effect), Is.True);
                    Assert.That(cue.Started, Is.EqualTo(new[] { presentation }));
                    Assert.That(cue.Stopped, Is.Empty);

                    if (termination == CueTermination.Dispel)
                    {
                        const int dispel = 22;
                        RegisterDispel(model, dispel, new ConfRemoveEffectWithTags { all = new[] { MarkParent } });
                        AssertSucceededAfterAdvance(host, host.RequestApplyEffect(dispel, target, source), target);
                        Advance(host);
                    }
                    else if (termination != CueTermination.DisposeHost)
                    {
                        var actor = termination == CueTermination.DestroySource ? source : target;
                        AssertSucceededAfterAdvance(host, host.RequestDestroyGASCarrier(actor), actor);
                    }

                    // 不允许宿主退出时补偿此前遗漏的回收。
                    if (termination != CueTermination.DisposeHost)
                    {
                        Assert.That(manager.Exists(effect), Is.False);
                        Assert.That(cue.Stopped, Is.EqualTo(new[] { presentation }));
                        Assert.That(manager.Exists(entity), Is.False, "The duration cue outlived its effect.");
                        Advance(host);
                    }
                }
                Assert.That(cue.Started, Is.EqualTo(new[] { presentation }));
                Assert.That(cue.Stopped, Is.EqualTo(new[] { presentation }));
                Assert.That(cue.Detached, Is.EqualTo(new[] { presentation }));
                Assert.That(cue.DestroyCount, Is.EqualTo(1));
            }
            finally { UnityEngine.Object.DestroyImmediate(presentation); }
        }

        [Test]
        public void DurationCueStartsAndStopsOnceOnBoundActor()
        {
            using var host = new Host(30f, useTimeline: false);
            var presentation = new UnityEngine.GameObject("Duration Cue Target");
            try
            {
                var source = CreateActor(host);
                var created = RequireQueued(host.RequestCreateGASCarrier(ActorType, ActorConfig, presentation));
                Advance(host);
                var target = created.Results[0].CarrierId;
                var config = new NexusFramework.GAS.ECS.GameplayCueConfig(typeof(DurationCueProbe), new XParamNone());
                host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
                {
                    new ConfDuration { duration = 4, timeUnit = TimeUnit.Frame },
                    new ConfCueOnTick { cues = new[] { config } }
                });
                RequireQueued(host.RequestApplyEffect(DamageEffect, target, source));
                Advance(host);
                var manager = host.GetService<IAbilityWorldService>().EntityManager;
                using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<MCCue>());
                var entity = query.GetSingletonEntity();
                var cue = (DurationCueProbe)manager.GetComponentObject<MCCue>(entity).cue;
                Assert.That(cue.Started, Is.EqualTo(new[] { presentation }));
                Assert.That(cue.Stopped, Is.Empty);
                Advance(host);
                Assert.That(cue.Stopped, Is.Empty);
                for (var i = 0; i < 5; i++) Advance(host);
                Assert.That(cue.Started, Has.Count.EqualTo(1));
                Assert.That(cue.Stopped, Is.EqualTo(new[] { presentation }));
                Assert.That(cue.Detached, Is.EqualTo(new[] { presentation }));
                Assert.That(cue.DestroyCount, Is.EqualTo(1));
                Assert.That(manager.Exists(entity), Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(presentation); }
        }

        [Test]
        public void AttributeBindingReadsPublishedValueAndTracksOnlyCurrentHost()
        {
            using var first = new Host(30f, useTimeline: false);
            using var second = new Host(50f, useTimeline: false, instanceId: 1);
            var actor = CreateActor(first);
            Assert.That(CreateActor(second), Is.EqualTo(actor));
            var binding = new GASAttributeBindable(actor, Stats, Mana, -1f);
            var observed = new List<float>();
            binding.Register(observed.Add);
            binding.Bind(first);
            Assert.That(binding.Value, Is.EqualTo(30f));
            binding.Bind(second);
            RequireQueued(first.RequestActivateAbility(actor, FirstAbility));
            Advance(first);
            Assert.That(ReadAttribute(first, actor, Mana), Is.EqualTo(23f));
            Assert.That(binding.Value, Is.EqualTo(50f));
            RequireQueued(second.RequestActivateAbility(actor, FirstAbility));
            second.EndFrame(FixedStep);
            Assert.That(binding.Value, Is.EqualTo(50f));
            Assert.That(second.TryBeginFrame(), Is.True);
            Assert.That(observed, Is.EqualTo(new[] { 30f, 50f, 43f }));
            binding.Unbind();
        }

        [Test]
        public void AttributeBindingRepeatedBindAndUnbindLeaveNoSubscription()
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            var binding = new GASAttributeBindable(actor, Stats, Mana);
            binding.Bind(host);
            binding.Bind(host);
            binding.Unbind();
            binding.Unbind();
            var last = binding.Value;
            RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
            Advance(host);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(23f));
            Assert.That(binding.Value, Is.EqualTo(last));
        }

        [Test]
        public void EnablingExistingCarrierKeepsItsRootAndDestroyingItReclaimsBattleState()
        {
            using var host = new Host(30f, useTimeline: true);
            using var other = new Host(50f, useTimeline: false, instanceId: 1);
            var presentation = new UnityEngine.GameObject("GAS Regression Actor");
            try
            {
                host.Initialize();
                var carriers = host.GetService<ICarrierService>();
                var tags = host.GetService<ITagService>();
                var type = carriers.RegisterType(ActorType);
                Assert.That(host.TryBeginFrame(), Is.True);
                var manager = host.GetService<IAbilityWorldService>().EntityManager;
                var create = RequireQueued(carriers.Submit(new[] { CarrierOperation.CreateCarrier(ActorType) }));
                Advance(host);
                var actor = create.Results.Single().CarrierId;
                AssertSucceeded(create, actor);
                var ecsCarriers = (ECSCarrierService)carriers;
                Assert.That(ecsCarriers.TryGetStoredEntity(actor, out var root), Is.True);
                Assert.That(host.TryGetGASLevel(actor, out _), Is.False);
                Assert.That(manager.HasComponent<CAscBasicData>(root), Is.False);

                AssertSucceededAfterAdvance(host, host.RequestEnableGASCarrier(actor, ActorConfig, presentation), actor);
                var reference = presentation.GetComponent<GASEntityRef>();
                Assert.That(reference, Is.Not.Null);
                var resolver = reference.Resolver;
                Assert.That(ecsCarriers.TryGetStoredEntity(actor, out var enabledRoot), Is.True);
                Assert.That(enabledRoot, Is.EqualTo(root));
                Assert.That(resolver.GetEntity(presentation), Is.EqualTo(root));
                Assert.That(resolver.GetGameObject(root), Is.SameAs(presentation));
                Assert.That(carriers.GetCarriersByType(type), Is.EqualTo(new[] { actor }));
                Assert.That(carriers.TotalCarrierCount, Is.EqualTo(1));
                using var roots = manager.CreateEntityQuery(ComponentType.ReadOnly<CAscBasicData>());
                using (var enabledRoots = roots.ToEntityArray(Allocator.Temp))
                    Assert.That(enabledRoots.ToArray(), Is.EqualTo(new[] { root }));
                Assert.That(host.TryGetGASLevel(actor, out var level), Is.True);
                Assert.That(level, Is.EqualTo(ActorLevel));
                Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(30f));
                Assert.That(ReadRegisteredAttribute(host, actor, Mana), Is.EqualTo(30d));

                var survivor = SpawnActor(host);
                var otherActor = CreateActor(other);
                Assert.That(otherActor, Is.EqualTo(actor));
                Assert.That(other.GetService<IAbilityWorldService>().EntityManager.World, Is.Not.SameAs(manager.World));
                var activated = new List<GASAbilityActivatedEvent>();
                var otherActivated = new List<GASAbilityActivatedEvent>();
                host.RegisterEvent<GASAbilityActivatedEvent>(activated.Add);
                other.RegisterEvent<GASAbilityActivatedEvent>(otherActivated.Add);

                const int sourcedBuff = 22;
                const int independentBuff = 23;
                var config = host.GetModel<ConfigModel>();
                RegisterBuff(config, sourcedBuff, 5f, new[] { MarkChild }, Shared);
                RegisterBuff(config, independentBuff, 3f, new[] { Element }, Removed);
                var activeEffect = RequireQueued(host.RequestApplyEffect(sourcedBuff, survivor, source: actor));
                var unaffectedEffect = RequireQueued(host.RequestApplyEffect(independentBuff, survivor, source: survivor));
                var activeAbility = RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
                Advance(host);
                AssertSucceeded(activeEffect, survivor);
                AssertSucceeded(unaffectedEffect, survivor);
                AssertSucceeded(activeAbility, actor);
                Assert.That(activated.Select(evt => (evt.CarrierId, evt.AbilityCode, evt.Success)),
                    Is.EqualTo(new[] { (actor, FirstAbility, true) }));
                Assert.That(otherActivated, Is.Empty);
                Assert.That(ReadAttribute(host, survivor, Health), Is.EqualTo(InitialHealth + 8f));
                Assert.That(tags.FindCarriersWithTag(SharedTag), Is.EqualTo(new[] { survivor }));
                Assert.That(tags.FindCarriersWithTag(RemovedTag), Is.EqualTo(new[] { survivor }));

                using var abilities = manager.GetBuffer<BAbility>(root).ToNativeArray(Allocator.Temp);
                Assert.That(abilities.Length, Is.EqualTo(2));
                Assert.That(abilities.Count(entry => manager.HasComponent<CAbilityActive>(entry.Ability)), Is.EqualTo(1));
                var costPrototypes = abilities.Select(entry =>
                    manager.GetComponentData<CAbilityCost>(entry.Ability).ProtoGameplayEffectCost).ToArray();
                Assert.That(costPrototypes.All(manager.Exists), Is.True);
                using var effects = manager.CreateEntityQuery(ComponentType.ReadOnly<CEffectInUsage>());
                using var applied = effects.ToEntityArray(Allocator.Temp);
                var effect = applied.Single(entity => manager.GetComponentData<CEffectInUsage>(entity).Source == root);
                var retained = applied.Single(entity => entity != effect);
                var survivorRoot = manager.GetComponentData<CEffectInUsage>(effect).Target;
                Assert.That(manager.GetComponentData<CEffectInUsage>(retained).Source, Is.EqualTo(survivorRoot));
                Assert.That(manager.GetComponentData<CDuration>(effect).active, Is.True);
                Assert.That(manager.GetComponentData<CDuration>(retained).active, Is.True);
                Assert.That(manager.GetBuffer<BGameplayEffect>(survivorRoot).Length, Is.EqualTo(2));

                // 不推进逻辑时钟：让效果命令先完成受理，但其 ECS 请求仍未被效果系统消费。
                var pendingEffect = RequireQueued(host.RequestApplyEffect(sourcedBuff, survivor, source: actor));
                host.EndFrame(0f);
                Assert.That(host.TryBeginFrame(), Is.True);
                AssertSucceeded(pendingEffect, survivor);
                using var pendingEffects = effects.ToEntityArray(Allocator.Temp);
                var pending = pendingEffects.Single(entity => entity != effect && entity != retained);
                Assert.That(manager.HasComponent<WipInstantiateEffect>(pending), Is.True);

                var blockedAbility = RequireQueued(host.RequestActivateAbility(actor, SecondAbility));
                var destroy = RequireQueued(host.RequestDestroyGASCarrier(actor));
                Assert.That(blockedAbility.ExecutionFrame, Is.EqualTo(destroy.ExecutionFrame));
                host.EndFrame(FixedStep);
                Assert.That(destroy.IsCompleted, Is.False);
                Assert.That(carriers.IsCarrierValid(actor), Is.True);
                Assert.That(host.TryBeginFrame(), Is.True);
                AssertSucceeded(destroy, actor);
                Assert.That(blockedAbility.IsCompleted, Is.True);
                Assert.That(blockedAbility.Results.Single().Status, Is.EqualTo(CarrierOperationStatus.Conflict));
                Assert.That(carriers.IsCarrierValid(actor), Is.False);
                Assert.That(carriers.GetCarriersByType(type), Is.EqualTo(new[] { survivor }));
                Assert.That(host.TryGetGASLevel(actor, out _), Is.False);
                Assert.That(host.TryGetAttribute(actor, Stats, Mana, out _), Is.False);
                Assert.That(ReadKeyed(host, actor, Stats, Mana, out _), Is.False);
                Assert.That(manager.Exists(root), Is.False);
                Assert.That(ecsCarriers.TryGetStoredEntity(actor, out _), Is.False);
                Assert.That(abilities.All(entry => !manager.Exists(entry.Ability)), Is.True);
                Assert.That(costPrototypes.All(prototype => !manager.Exists(prototype)), Is.True);
                Assert.That(manager.Exists(effect), Is.False);
                Assert.That(manager.Exists(pending), Is.False);
                Assert.That(manager.Exists(retained), Is.True);
                Assert.That(effects.CalculateEntityCount(), Is.EqualTo(1));
                using (var remaining = manager.GetBuffer<BGameplayEffect>(survivorRoot).ToNativeArray(Allocator.Temp))
                    Assert.That(remaining.Select(entry => entry.GameplayEffect), Is.EqualTo(new[] { retained }));
                Assert.That(ReadAttribute(host, survivor, Health), Is.EqualTo(InitialHealth + 3f));
                Assert.That(tags.FindCarriersWithTag(SharedTag), Is.Empty);
                Assert.That(tags.FindCarriersWithTag(RemovedTag), Is.EqualTo(new[] { survivor }));
                Assert.That(reference.Entity, Is.EqualTo(Entity.Null));
                Assert.That(resolver.GetGameObject(root), Is.Null);
                Assert.That(resolver.GetEntity(presentation), Is.EqualTo(Entity.Null));

                for (var frame = 0; frame <= TaskFrame + 1; frame++) Advance(host);
                Assert.That(activated, Has.Count.EqualTo(1));
                Assert.That(effects.CalculateEntityCount(), Is.EqualTo(1));
                Assert.That(ReadAttribute(host, survivor, Health), Is.EqualTo(InitialHealth + 3f));
                Assert.That(ReadAttribute(other, otherActor, Mana), Is.EqualTo(50f));
                AssertSucceededAfterAdvance(other, other.RequestActivateAbility(otherActor, SecondAbility), otherActor);
                Assert.That(otherActivated.Select(evt => (evt.CarrierId, evt.AbilityCode, evt.Success)),
                    Is.EqualTo(new[] { (otherActor, SecondAbility, true) }));
                Assert.That(ReadAttribute(other, otherActor, Mana), Is.EqualTo(50f - Cost));
                Assert.That(activated, Has.Count.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(presentation);
            }
        }

        public enum ImmediateCooldownCase { LaterTag, Immune, Inactive, NonShared, StackingOverflow, MissingCondition }

        [TestCase(ImmediateCooldownCase.LaterTag)]
        [TestCase(ImmediateCooldownCase.Immune)]
        [TestCase(ImmediateCooldownCase.Inactive)]
        [TestCase(ImmediateCooldownCase.NonShared)]
        [TestCase(ImmediateCooldownCase.StackingOverflow)]
        public void SameTickImmediateCooldownOnlyBlocksForItsOwnSuccessfulApplication(ImmediateCooldownCase scenario)
        {
            const float initialMana = 30f;
            using var host = new Host(initialMana, useTimeline: false, useCooldown: true, cooldownCase: scenario);
            var actor = CreateActor(host);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var tags = host.GetService<ITagService>();
            if (scenario == ImmediateCooldownCase.StackingOverflow)
            {
                host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
                {
                    new ConfDuration { duration = CooldownFrames, timeUnit = TimeUnit.Frame }, Host.CooldownStack()
                });
                AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, actor, source: actor), actor);
            }
            var activations = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activations.Add);
            using var timer = manager.CreateEntityQuery(ComponentType.ReadOnly<GlobalTimer>());
            var before = timer.GetSingleton<GlobalTimer>().Frame;
            var first = RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
            var second = RequireQueued(host.RequestActivateAbility(actor, SecondAbility));
            Assert.That(first.ExecutionFrame, Is.EqualTo(second.ExecutionFrame));
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);
            host.EndFrame(FixedStep);
            Assert.That(timer.GetSingleton<GlobalTimer>().Frame, Is.EqualTo(before + 1));
            Assert.That(first.IsCompleted || second.IsCompleted, Is.False);
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);
            Assert.That(activations, Is.Empty);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana));
            Assert.That(host.TryBeginFrame(), Is.True);
            AssertSucceeded(first, actor);
            AssertSucceeded(second, actor);
            Assert.That(activations.Select(evt => (evt.CarrierId, evt.AbilityCode, evt.Success)),
                Is.EquivalentTo(new[] { (actor, FirstAbility, true), (actor, SecondAbility, true) }));
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana - 2 * Cost));

            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<CEffectInUsage>(), ComponentType.ReadOnly<CDuration>());
            using var effects = query.ToEntityArray(Allocator.Temp);
            var active = effects.Count(effect => manager.GetComponentData<CDuration>(effect).active);
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.EqualTo(scenario is ImmediateCooldownCase.LaterTag or ImmediateCooldownCase.NonShared));
            switch (scenario)
            {
                case ImmediateCooldownCase.LaterTag:
                    Assert.That(activations.Select(evt => evt.AbilityCode), Is.EqualTo(new[] { FirstAbility, SecondAbility }));
                    Assert.That(tags.HasExactTag(actor, "test.gas.dispel.mark.poison"), Is.True);
                    Assert.That((effects.Length, active), Is.EqualTo((1, 1)));
                    var source = manager.GetComponentData<CCreatedByAbility>(effects[0]).sourceAbility;
                    Assert.That(manager.GetComponentData<CAbilityBaseInfo>(source).Code, Is.EqualTo(SecondAbility));
                    break;
                case ImmediateCooldownCase.Immune:
                    Assert.That((effects.Length, active), Is.EqualTo((0, 0)));
                    break;
                case ImmediateCooldownCase.Inactive:
                    Assert.That((effects.Length, active), Is.EqualTo((2, 0)));
                    break;
                case ImmediateCooldownCase.NonShared:
                    Assert.That(tags.HasExactTag(actor, RemovedTag), Is.True);
                    Assert.That((effects.Length, active), Is.EqualTo((2, 2)));
                    break;
                case ImmediateCooldownCase.StackingOverflow:
                    Assert.That((effects.Length, active), Is.EqualTo((1, 1)));
                    Assert.That(manager.GetComponentData<CStacking>(effects[0]).StackCount, Is.EqualTo(1));
                    Assert.That(manager.HasComponent<CCreatedByAbility>(effects[0]), Is.False);
                    break;
            }
        }

        [TestCase(false, TestName = "SameTickSharedCooldownBlocksAfterImmediateCooldownTask")]
        [TestCase(true, TestName = "SameTickSharedCooldownAllowsBothBeforeTimelineCooldownTask")]
        public void SameTickSharedCooldownUsesItsConfiguredTrigger(bool useTimeline)
        {
            const float initialMana = 30f;
            using var host = new Host(initialMana, useTimeline, useCooldown: true);
            var actor = CreateActor(host);
            var tags = host.GetService<ITagService>();
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            using var timer = manager.CreateEntityQuery(ComponentType.ReadOnly<GlobalTimer>());
            var frame = timer.GetSingleton<GlobalTimer>().Frame;
            var activated = new List<GASAbilityActivatedEvent>();
            var changes = new List<GASAttributeChangedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activated.Add);
            host.RegisterEvent<GASAttributeChangedEvent>(changes.Add);

            var first = RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
            var second = RequireQueued(host.RequestActivateAbility(actor, SecondAbility));
            Assert.That(first.ExecutionFrame, Is.EqualTo(second.ExecutionFrame));
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);
            host.EndFrame(FixedStep);
            Assert.That(timer.GetSingleton<GlobalTimer>().Frame, Is.EqualTo(frame + 1));
            Assert.That(first.IsCompleted || second.IsCompleted, Is.False);
            Assert.That(activated, Is.Empty);
            Assert.That(changes, Is.Empty);
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana));
            Assert.That(host.TryBeginFrame(), Is.True);
            AssertSucceeded(first, actor);
            AssertSucceeded(second, actor);

            var codes = activated.Select(evt => evt.AbilityCode).ToArray();
            using var active = manager.CreateEntityQuery(ComponentType.ReadOnly<CAbilityActive>());
            Assert.That(activated.All(evt => evt.CarrierId == actor && evt.Success), Is.True);
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.EqualTo(!useTimeline));
            var observed = (Activations: codes.Length, ActiveAbilities: active.CalculateEntityCount(), Mana: ReadAttribute(host, actor, Mana));
            if (!useTimeline)
            {
                Assert.That(observed, Is.EqualTo((1, 1, initialMana - Cost)),
                    "The second activation must observe the shared cooldown.");
                Assert.That(codes[0], Is.EqualTo(FirstAbility).Or.EqualTo(SecondAbility));
                return;
            }
            Assert.That(observed, Is.EqualTo((2, 2, initialMana)));
            Assert.That(codes, Is.EquivalentTo(new[] { FirstAbility, SecondAbility }));
            if (!useTimeline) return;

            // 时间轴任务尚未到点时，两次判定都不应凭空获得冷却；到点后才发布已配置的效果。
            for (var relativeFrame = 0; relativeFrame < TaskFrame; relativeFrame++)
            {
                Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);
                Assert.That(changes, Is.Empty);
                Advance(host);
            }
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.True);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana - 2 * Cost));
            Assert.That(activated, Has.Count.EqualTo(2));
        }

        [TestCase(10f, 1, TestName = "SameTickActivationBlocksAfterManaIsSpent")]
        [TestCase(20f, 2, TestName = "SameTickActivationAllowsBothWhenManaCoversBothCosts")]
        public void SameTickActivationUsesRemainingMana(float initialMana, int expectedActivations)
        {
            using var host = new Host(initialMana, useTimeline: false);
            var actor = CreateActor(host);
            var first = RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
            var second = RequireQueued(host.RequestActivateAbility(actor, SecondAbility));
            Assert.That(first.ExecutionFrame, Is.EqualTo(second.ExecutionFrame));

            var activated = new List<(GASAbilityActivatedEvent Event, bool ReceiptsCompleted)>();
            var receiptReads = new List<(bool Found, float Value)>();
            Assert.That(first.TryRegisterCompletion(ReadPublishedMana), Is.True);
            Assert.That(second.TryRegisterCompletion(ReadPublishedMana), Is.True);
            host.RegisterEvent<GASAbilityActivatedEvent>(evt =>
                activated.Add((evt, first.IsCompleted && second.IsCompleted)));

            host.EndFrame(FixedStep);
            Assert.That(first.IsCompleted, Is.False);
            Assert.That(second.IsCompleted, Is.False);
            Assert.That(receiptReads, Is.Empty);
            Assert.That(activated, Is.Empty);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana));
            Assert.That(ReadRegisteredAttribute(host, actor, Mana), Is.EqualTo(initialMana));

            Assert.That(host.TryBeginFrame(), Is.True);
            AssertSucceeded(first, actor);
            AssertSucceeded(second, actor);
            var remainingMana = initialMana - expectedActivations * Cost;
            var actualMana = ReadAttribute(host, actor, Mana);
            Assert.That((activated.Count, actualMana), Is.EqualTo((expectedActivations, remainingMana)));
            Assert.That(ReadRegisteredAttribute(host, actor, Mana), Is.EqualTo(remainingMana));
            Assert.That(activated.All(item => item.ReceiptsCompleted && item.Event.CarrierId == actor && item.Event.Success), Is.True);
            var codes = activated.Select(item => item.Event.AbilityCode).ToArray();
            if (expectedActivations == 2)
                Assert.That(codes, Is.EquivalentTo(new[] { FirstAbility, SecondAbility }));
            else
                Assert.That(codes[0], Is.EqualTo(FirstAbility).Or.EqualTo(SecondAbility));
            Assert.That(receiptReads, Is.EqualTo(new[] { (true, remainingMana), (true, remainingMana) }));

            void ReadPublishedMana(CarrierBatchReceipt _)
            {
                var found = host.TryGetAttribute(actor, Stats, Mana, out var value);
                receiptReads.Add((found, value));
            }
        }

        [Test]
        public void ConfiguredSetsAndSparseAttachmentsShareTheKeyedSnapshot()
        {
            using var host = new Host(10f, useTimeline: false);
            var actor = CreateActor(host);
            var other = SpawnActor(host, ascId: 0);
            var carriers = (ECSCarrierService)host.GetService<ICarrierService>();
            var key = BattleAttributes.GetSetKey(Resources);
            var mana = BattleAttributes.GetFieldKey(Mana);
            var health = BattleAttributes.GetFieldKey(Health);
            Assert.That(carriers.TryGetAttributeValue(actor, key, mana, out var initial), Is.True);
            Assert.That(initial, Is.EqualTo(25d));
            Assert.That(carriers.TryGetAttributeValue(other, key, health, out _), Is.False);

            var attach = RequireQueued(host.RequestAttributeSet(other, Resources,
                new[] { new BattleAttributeDefinition(Health, 17f) }));
            var duplicate = RequireQueued(host.RequestAttributeSet(other, Resources,
                new[] { new BattleAttributeDefinition(Mana, 99f) }));
            Assert.That(host.RequestAttributeSet(other, Resources,
                new[] { new BattleAttributeDefinition(999, 6f) }).State, Is.EqualTo(CarrierBatchState.Rejected));
            Assert.That(host.RequestAttributeSet(other, 999,
                new[] { new BattleAttributeDefinition(Health, 6f) }).State, Is.EqualTo(CarrierBatchState.Rejected));
            var activation = RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
            host.EndFrame(FixedStep);
            Assert.That(carriers.TryGetAttributeValue(other, key, health, out _), Is.False);
            Assert.That(host.TryBeginFrame(), Is.True);

            AssertSucceeded(attach, other);
            AssertSucceeded(activation, actor);
            Assert.That(duplicate.Results.Single().Status, Is.EqualTo(CarrierOperationStatus.ValidationFailed));
            Assert.That(ReadRegisteredAttribute(host, actor, Mana), Is.EqualTo(3d));
            Assert.That(carriers.TryGetAttributeValue(actor, key, mana, out var otherSetValue), Is.True);
            Assert.That(otherSetValue, Is.EqualTo(25d));
            Assert.That(host.TryGetAttribute(other, Resources, Mana, out _), Is.False);
            Assert.That(host.TryGetAttribute(other, Resources, Health, out var attached), Is.True);
            Assert.That(attached, Is.EqualTo(17f));
            Assert.That(carriers.TryGetAttributeValue(other, key, health, out var projected), Is.True);
            Assert.That(projected, Is.EqualTo(17d));
            Assert.That(carriers.GetTraitTypes(actor), Is.Empty);

            AssertSucceededAfterAdvance(host, host.RequestDestroyGASCarrier(other), other);
            Assert.That(carriers.TryGetAttributeValue(other, key, health, out _), Is.False);
        }

        [Test]
        public void InvalidSetGroupDoesNotCreateOrEnableAnActor()
        {
            using var host = new Host(10f, useTimeline: false);
            _ = CreateActor(host);
            var carriers = host.GetService<ICarrierService>();
            var request = RequireQueued(carriers.Submit(new[] { CarrierOperation.CreateCarrier(ActorType) }));
            Advance(host);
            var id = request.Results.Single().CarrierId;
            var battle = host.GetService<BattleRuntime>();
            var valid = new BattleAttributeSet(Stats, new[] { new BattleAttributeDefinition(Mana, 10f) });
            var invalid = new BattleAttributeSet(Resources, new[] { new BattleAttributeDefinition(999, 20f) });
            foreach (var sets in new[] { new[] { valid, invalid }, new[] { valid, valid } })
            {
                var definition = new BattleActorDefinition(4, sets);
                Assert.That(battle.EnableConfigured(id, definition).State, Is.EqualTo(CarrierBatchState.Rejected));
                Assert.That(battle.CreateConfigured(ActorType, definition).State, Is.EqualTo(CarrierBatchState.Rejected));
            }
            Advance(host);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(2));
            Assert.That(host.TryGetGASLevel(id, out _), Is.False);
            Assert.That(ReadKeyed(host, id, Stats, Mana, out _), Is.False);
            AssertSucceededAfterAdvance(host, host.RequestEnableGASCarrier(id, ActorConfig), id);
            Assert.That(ReadRegisteredAttribute(host, id, Mana), Is.EqualTo(10d));
        }

        [Test]
        public void EffectGrantedAbilityChargesTargetOnceAndExpiresWithoutRemovingOriginalAbilities()
        {
            const int grantedCode = 13;
            const int duration = 8;
            const float initialMana = 30f;
            using var host = new Host(initialMana, useTimeline: false);
            var source = CreateActor(host);
            var target = SpawnActor(host);
            var carriers = (ECSCarrierService)host.GetService<ICarrierService>();
            Assert.That(carriers.TryGetStoredEntity(target, out var root), Is.True);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var originals = TargetAbilities();
            Assert.That(originals.Select(AbilityCode), Is.EquivalentTo(new[] { FirstAbility, SecondAbility }));

            var config = new NexusFramework.GAS.ECS.AbilityConfig(new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = grantedCode, Level = 1 },
                new MCConfAbilityLogic { AbilityLogicType = typeof(ImmediateCostLogic).FullName, Param = new XParamNone() },
                new ConfAbilityCost { CostComponentConfigs = Subtract(Mana, Cost) }
            });
            host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = duration, timeUnit = TimeUnit.Frame },
                new MCConfGrantedAbility
                {
                    GrantedAbilities = new[]
                    {
                        new GrantedAbility
                        {
                            AbilityConfig = config, Level = 2,
                            ActivationPolicy = GrantedAbilityActivationPolicy.WhenAdded,
                            RemovePolicy = GrantedAbilityRemovePolicy.SyncWithEffect
                        }
                    }
                }
            });
            var activated = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activated.Add);
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, target, source), target);
            // 授予与尝试激活可能分属不同战斗步，不要求在申请回执完成时已扣费。
            Advance(host);
            Advance(host);
            var granted = TargetAbilities().Single(entity => AbilityCode(entity) == grantedCode);
            var effect = manager.GetComponentData<CGrantedByEffect>(granted).SourceEffect;
            Assert.That(manager.Exists(effect), Is.True);
            Assert.That(ReadAttribute(host, target, Mana), Is.EqualTo(initialMana - Cost));
            Assert.That(ReadAttribute(host, source, Mana), Is.EqualTo(initialMana));

            for (var i = 0; i < duration; i++) Advance(host);
            Assert.That(manager.Exists(effect), Is.False);
            Assert.That(manager.Exists(granted), Is.False);
            var remaining = TargetAbilities();
            Assert.That(remaining, Is.EquivalentTo(originals));
            Assert.That(remaining.Select(AbilityCode), Is.EquivalentTo(new[] { FirstAbility, SecondAbility }));
            Assert.That(activated.Select(evt => (evt.CarrierId, evt.AbilityCode, evt.Success)),
                Is.EqualTo(new[] { (target, grantedCode, true) }));
            Assert.That(ReadAttribute(host, target, Mana), Is.EqualTo(initialMana - Cost));
            Assert.That(ReadAttribute(host, source, Mana), Is.EqualTo(initialMana));

            int AbilityCode(Entity entity) => manager.GetComponentData<CAbilityBaseInfo>(entity).Code;

            Entity[] TargetAbilities()
            {
                using var entries = manager.GetBuffer<BAbility>(root).ToNativeArray(Allocator.Temp);
                return entries.Select(entry => entry.Ability).ToArray();
            }
        }

        /// <summary>无配置的一级角色仅附加生命槽，不能激活需要法力槽的技能。</summary>
        [Test]
        public void MissingCostSlotBlocksActivation()
        {
            using var host = new Host(10f, useTimeline: false);
            _ = CreateActor(host);
            var actor = SpawnActor(host, ascId: 0);
            AssertSucceededAfterAdvance(host, host.RequestAttributeSet(actor, Stats,
                new[] { new BattleAttributeDefinition(Health, 17f) }), actor);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, FirstAbility), actor);
            var activated = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activated.Add);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, FirstAbility), actor);
            Assert.That(activated, Is.Empty);
            Assert.That(host.TryGetAttribute(actor, Stats, Mana, out _), Is.False);
        }

        [Test]
        public void SparseAttachmentIncludesAlreadyActiveModifiersBeforeTheNextTick()
        {
            using var host = new Host(10f, useTimeline: false);
            _ = CreateActor(host);
            var actor = SpawnActor(host, ascId: 0);
            RegisterBuff(host.GetModel<ConfigModel>(), 22, 5f, System.Array.Empty<int>(), Removed);
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(22, actor), actor);
            Advance(host);
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, RemovedTag), Is.True);
            Assert.That(host.TryGetAttribute(actor, Stats, Health, out _), Is.False);

            var attach = RequireQueued(host.RequestAttributeSet(actor, Stats,
                new[] { new BattleAttributeDefinition(Health, 17f) }));
            host.EndFrame(0f);
            Assert.That(host.TryGetAttribute(actor, Stats, Health, out _), Is.False);
            Assert.That(host.TryBeginFrame(), Is.True);
            AssertSucceeded(attach, actor);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(22f));
        }

        [TestCase(false, TestName = "TimelinePublishesDamageAndCostThenBlocksOnInsufficientMana")]
        [TestCase(true, TestName = "TimelinePublishesDamageAndCooldownThenBlocksDespiteEnoughMana")]
        public void TimelineEffectsPublishAtTheirConfiguredTickAndBlockAnotherAbility(bool useCooldown)
        {
            var initialMana = useCooldown ? 30f : 10f;
            using var host = new Host(initialMana, useTimeline: true, useCooldown: useCooldown);
            var actor = CreateActor(host);
            var tags = host.GetService<ITagService>();
            var activated = new List<GASAbilityActivatedEvent>();
            var changes = new List<(GASAttributeChangedEvent Event, bool Found, float Published)>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activated.Add);
            host.RegisterEvent<GASAttributeChangedEvent>(evt =>
            {
                var found = host.TryGetAttribute(evt.CarrierId, evt.AttrSetCode, evt.AttrCode, out var value);
                changes.Add((evt, found, value));
            });

            var first = RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
            Advance(host);
            AssertSucceeded(first, actor);
            Assert.That(activated.Select(evt => (evt.CarrierId, evt.AbilityCode, evt.Success)),
                Is.EqualTo(new[] { (actor, FirstAbility, true) }));

            host.EndFrame(0f);
            Assert.That(host.TryBeginFrame(), Is.True);
            for (var relativeFrame = 0; relativeFrame < TaskFrame; relativeFrame++)
            {
                Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana));
                Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth));
                Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);
                Assert.That(changes, Is.Empty);
                if (relativeFrame + 1 < TaskFrame) Advance(host);
            }

            host.EndFrame(FixedStep);
            Assert.That(changes, Is.Empty);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana));
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth));
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);

            Assert.That(host.TryBeginFrame(), Is.True);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana - Cost));
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth - Damage));
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.EqualTo(useCooldown));
            Assert.That(changes.Select(change => (change.Event.CarrierId, change.Event.AttrSetCode,
                    change.Event.AttrCode, change.Event.OldValue, change.Event.NewValue, change.Found, change.Published)),
                Is.EquivalentTo(new[]
                {
                    (actor, Stats, Mana, initialMana, initialMana - Cost, true, initialMana - Cost),
                    (actor, Stats, Health, InitialHealth, InitialHealth - Damage, true, InitialHealth - Damage)
                }));

            var blocked = RequireQueued(host.RequestActivateAbility(actor, SecondAbility));
            Advance(host);
            AssertSucceeded(blocked, actor);
            Assert.That(activated, Has.Count.EqualTo(1));
            for (var frame = 0; frame < TaskFrame; frame++) Advance(host);
            Assert.That(activated, Has.Count.EqualTo(1));
            Assert.That(changes, Has.Count.EqualTo(2));
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana - Cost));
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth - Damage));

            if (!useCooldown) return;

            for (var frame = 0; frame <= CooldownFrames && tags.HasExactTag(actor, CooldownTag); frame++)
                Advance(host);
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);

            var retry = RequireQueued(host.RequestActivateAbility(actor, SecondAbility));
            Advance(host);
            AssertSucceeded(retry, actor);
            Assert.That(activated.Select(evt => evt.AbilityCode), Is.EqualTo(new[] { FirstAbility, SecondAbility }));
        }

        [Test]
        public void DeactivatingAnEffectRemovesOnlyItsOwnCooldownTagSource()
        {
            using var host = new Host(initialMana: 30f, useTimeline: false, useCooldown: true);
            var actor = CreateActor(host);
            var tags = host.GetService<ITagService>();
            host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = -1, timeUnit = TimeUnit.Frame },
                new ConfEffectGrantedTags { tags = new[] { CooldownTagCode } }
            });
            var first = RequireQueued(host.RequestApplyEffect(DamageEffect, actor));
            var second = RequireQueued(host.RequestApplyEffect(DamageEffect, actor));
            Advance(host);
            AssertSucceeded(first, actor);
            AssertSucceeded(second, actor);
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.True);

            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<CEffectInstance>(),
                ComponentType.ReadOnly<CEffectGrantedTags>());
            using var effects = query.ToEntityArray(Allocator.Temp);
            Assert.That(effects.Length, Is.EqualTo(2));
            foreach (var effect in effects)
                Assert.That(manager.GetComponentData<CDuration>(effect).active, Is.True);

            // 只触发失活，不进入销毁兜底；失活来源不应影响另一份挂载。
            manager.AddComponent<WipDeactivateEffect>(effects[0]);
            Advance(host);
            Assert.That(manager.GetComponentData<CDuration>(effects[0]).active, Is.False);
            Assert.That(manager.GetComponentData<CDuration>(effects[1]).active, Is.True);
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.True);

            manager.AddComponent<WipDeactivateEffect>(effects[1]);
            Advance(host);
            Assert.That(manager.GetComponentData<CDuration>(effects[1]).active, Is.False);
            Assert.That(tags.HasExactTag(actor, CooldownTag), Is.False);
        }

        [Test]
        public void DispelPublishesOnlyMatchingEffectsAndPreservesOtherTagSources()
        {
            using var host = new Host(initialMana: 30f, useTimeline: false);
            var actor = CreateActor(host);
            var other = SpawnActor(host);
            var carriers = host.GetService<ICarrierService>();
            var tags = host.GetService<ITagService>();
            var config = host.GetModel<ConfigModel>();
            const int first = 22, keepProtected = 23, last = 24, keepWithoutElement = 25, keepWithoutShared = 26, dispel = 27;
            RegisterBuff(config, first, 2f, new[] { MarkChild }, Element, Shared, Removed);
            RegisterBuff(config, keepProtected, 4f, new[] { MarkChild }, Element, Shared, ProtectedChild);
            RegisterBuff(config, last, 8f, new[] { MarkChild, Element }, Shared, Removed);
            RegisterBuff(config, keepWithoutElement, 16f, new[] { MarkChild }, Shared);
            RegisterBuff(config, keepWithoutShared, 32f, new[] { MarkChild, Element });
            RegisterDispel(config, dispel, new ConfRemoveEffectWithTags
            {
                all = new[] { MarkParent, Shared }, any = new[] { Element, CooldownTagCode }, none = new[] { Protected }
            });

            RequireQueued(carriers.Submit(new[] { CarrierOperation.AddTag(actor, SharedTag) }));
            foreach (var effect in new[] { first, keepProtected, last, keepWithoutElement, keepWithoutShared })
                RequireQueued(host.RequestApplyEffect(effect, actor, actor));
            RequireQueued(host.RequestApplyEffect(first, other, other));
            Advance(host);
            Advance(host);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth + 62f));
            Assert.That(ReadAttribute(host, other, Health), Is.EqualTo(InitialHealth + 2f));
            Assert.That(tags.HasExactTag(actor, RemovedTag), Is.True);
            Assert.That(tags.HasExactTag(actor, SharedTag), Is.True);

            var removedKeys = new List<(int Carrier, string Tag)>();
            host.RegisterEvent<CarrierTagRemovedEvent>(evt => removedKeys.Add((evt.Carrier, evt.Key)));
            var request = RequireQueued(host.RequestApplyEffect(dispel, actor, actor));
            var duplicate = RequireQueued(host.RequestApplyEffect(dispel, actor, actor));
            host.EndFrame(FixedStep);
            Assert.That(request.IsCompleted || duplicate.IsCompleted, Is.False);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth + 62f));
            Assert.That(tags.HasExactTag(actor, RemovedTag), Is.True);
            Assert.That(removedKeys, Is.Empty);

            Assert.That(host.TryBeginFrame(), Is.True);
            AssertSucceeded(request, actor);
            AssertSucceeded(duplicate, actor);
            Advance(host);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth + 52f));
            Assert.That(ReadAttribute(host, other, Health), Is.EqualTo(InitialHealth + 2f));
            Assert.That(tags.HasExactTag(actor, RemovedTag), Is.False);
            Assert.That(tags.HasExactTag(other, RemovedTag), Is.True);
            Assert.That(tags.HasExactTag(actor, SharedTag), Is.True);
            Assert.That(removedKeys, Is.EqualTo(new[] { (actor, RemovedTag) }));

            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            using var ascQuery = manager.CreateEntityQuery(ComponentType.ReadOnly<BGameplayEffect>());
            using var roots = ascQuery.ToEntityArray(Allocator.Temp);
            var counts = new List<int>();
            foreach (var root in roots)
            {
                var effects = manager.GetBuffer<BGameplayEffect>(root);
                counts.Add(effects.Length);
                foreach (var effect in effects) Assert.That(manager.Exists(effect.GameplayEffect), Is.True);
            }
            Assert.That(counts, Is.EquivalentTo(new[] { 1, 3 }));

            // 固定来源先撤掉，剩余效果授予的同名 Tag 仍应存在。
            var removeFixed = RequireQueued(carriers.Submit(new[] { CarrierOperation.RemoveTag(actor, SharedTag) }));
            Advance(host);
            AssertSucceeded(removeFixed, actor);
            Assert.That(tags.HasExactTag(actor, SharedTag), Is.True);
            Assert.That(removedKeys, Is.EqualTo(new[] { (actor, RemovedTag) }));
        }

        [TestCase(EffectStackType.AggregateByTarget)]
        [TestCase(EffectStackType.AggregateBySource)]
        public void DispelDoesNotConsumeANewStackAppliedInTheSameStep(EffectStackType stackType)
        {
            using var host = new Host(initialMana: 30f, useTimeline: false);
            var actor = CreateActor(host);
            var tags = host.GetService<ITagService>();
            var config = host.GetModel<ConfigModel>();
            const int oldBuff = 22, newBuff = 23, dispel = 24;
            RegisterStack(oldBuff, 5f, new[] { MarkChild }, Removed);
            RegisterStack(newBuff, 11f, new[] { MarkChild, Protected }, Shared);
            RegisterDispel(config, dispel,
                new ConfRemoveEffectWithTags { all = new[] { MarkParent }, none = new[] { Protected } });
            RequireQueued(host.RequestApplyEffect(oldBuff, actor, actor));
            Advance(host);
            Advance(host);
            Assert.That(tags.HasExactTag(actor, RemovedTag), Is.True);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth + 5f));

            var remove = RequireQueued(host.RequestApplyEffect(dispel, actor, actor));
            var apply = RequireQueued(host.RequestApplyEffect(newBuff, actor, actor));
            Advance(host);
            AssertSucceeded(remove, actor);
            AssertSucceeded(apply, actor);
            Advance(host);
            Assert.That(tags.HasExactTag(actor, RemovedTag), Is.False);
            Assert.That(tags.HasExactTag(actor, SharedTag), Is.True);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth + 11f));

            void RegisterStack(int code, float magnitude, int[] assetTags, int grantedTag)
            {
                RegisterBuff(config, code, magnitude, assetTags, grantedTag);
                config.RegisterEffect(code, config.GetGameplayEffectConfig(code).Append(new ConfStacking
                {
                    StackingCode = oldBuff, StackType = stackType, LimitCount = 2,
                    overflowEffects = System.Array.Empty<GameplayEffectComponentConfig[]>()
                }).ToArray());
            }
        }

        [TestCase(false, TestName = "DispelWithUnknownPositiveTagLeavesEffectInPlace")]
        [TestCase(true, TestName = "DispelWithEmptyRequirementPreservesMatchAllSemantics")]
        public void DispelHandlesEmptyAndNonMatchingFilters(bool matchAll)
        {
            using var host = new Host(initialMana: 30f, useTimeline: false);
            var actor = CreateActor(host);
            var config = host.GetModel<ConfigModel>();
            const int buff = 22, dispel = 23;
            RegisterBuff(config, buff, 5f, System.Array.Empty<int>(), Removed);
            RegisterDispel(config, dispel, new ConfRemoveEffectWithTags { tags = matchAll ? null : new[] { 999 } });
            RequireQueued(host.RequestApplyEffect(buff, actor));
            Advance(host);
            Advance(host);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth + 5f));

            var request = RequireQueued(host.RequestApplyEffect(dispel, actor));
            Advance(host);
            AssertSucceeded(request, actor);
            Advance(host);
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, RemovedTag), Is.EqualTo(!matchAll));
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth + (matchAll ? 0f : 5f)));
        }

        public enum EffectTagCondition
        {
            Application,
            Immunity,
            Ongoing
        }

        [Test, Combinatorial]
        public void EffectTagConditionUsesTargetTags(
            [Values] EffectTagCondition condition,
            [Values("Matches", "MissingAll", "MissingAny", "HitsNone", "MatchesInSameFrame")] string scenario)
        {
            using var host = new Host(initialMana: 30f, useTimeline: false);
            var actor = CreateActor(host);
            var source = SpawnActor(host);
            const string mark = "test.gas.dispel.mark.poison", element = "test.gas.dispel.element";
            var operations = new List<CarrierOperation>();
            var sameFrame = scenario == "MatchesInSameFrame";
            var matches = sameFrame || scenario == "Matches";
            // 施法者持有相反的条件结果，避免误把 Source 当成 Target 也能通过。
            if (matches)
                operations.Add(CarrierOperation.AddTag(source, "test.gas.dispel.protected.boss"));
            else
            {
                operations.Add(CarrierOperation.AddTag(source, mark));
                operations.Add(CarrierOperation.AddTag(source, element));
            }
            if (scenario != "MissingAll") operations.Add(CarrierOperation.AddTag(actor, mark));
            if (scenario != "MissingAny") operations.Add(CarrierOperation.AddTag(actor, element));
            if (scenario == "HitsNone")
                operations.Add(CarrierOperation.AddTag(actor, "test.gas.dispel.protected.boss"));
            var setup = RequireQueued(host.GetService<ICarrierService>().Submit(operations.ToArray()));
            if (sameFrame)
                Assert.That(host.GetService<ITagService>().HasExactTag(actor, mark), Is.False);
            else
                Advance(host);

            var config = host.GetModel<ConfigModel>();
            var all = new[] { MarkParent };
            var any = new[] { CooldownTagCode, Element };
            var none = new[] { Protected };
            GameplayEffectComponentConfig filter = condition switch
            {
                EffectTagCondition.Application => new ConfApplicationRequiredTags { all = all, any = any, none = none },
                EffectTagCondition.Immunity => new ConfEffectImmunityTags { all = all, any = any, none = none },
                _ => new ConfOngoingRequiredTags { all = all, any = any, none = none }
            };
            RegisterBuff(config, DamageEffect, Damage, new int[0], Removed);
            config.RegisterEffect(DamageEffect, config.GetGameplayEffectConfig(DamageEffect).Append(filter).ToArray());

            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, actor, source), actor);
            Assert.That(setup.IsCompleted, Is.True);
            Assert.That(setup.Results.Select(result => result.Status), Is.All.EqualTo(CarrierOperationStatus.Succeeded));
            Advance(host);

            var active = condition == EffectTagCondition.Immunity ? !matches : matches;
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            using var effects = manager.CreateEntityQuery(ComponentType.ReadOnly<CEffectInstance>(),
                ComponentType.ReadOnly<CDuration>());
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth + (active ? Damage : 0f)));
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, RemovedTag), Is.EqualTo(active));
            // 持续条件不满足时，效果应保留为未激活，而非在施加阶段被拒绝。
            Assert.That(effects.CalculateEntityCount(), Is.EqualTo(active || condition == EffectTagCondition.Ongoing ? 1 : 0));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplicationConditionChecksRemainingSources(bool removeLastSource)
        {
            using var host = new Host(initialMana: 30f, useTimeline: false);
            var actor = CreateActor(host);
            var config = host.GetModel<ConfigModel>();
            var carriers = host.GetService<ICarrierService>();
            var tags = host.GetService<ITagService>();
            const string mark = "test.gas.dispel.mark.poison";
            const int grant = 22;
            config.RegisterEffect(grant, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = -1, timeUnit = TimeUnit.Frame },
                new ConfEffectGrantedTags { tags = new[] { MarkChild } }
            });
            config.RegisterEffect(DamageEffect, Subtract(Health, Damage)
                .Append(new ConfApplicationRequiredTags { all = new[] { MarkParent } }).ToArray());

            AssertSucceededAfterAdvance(host, carriers.Submit(new[] { CarrierOperation.AddTag(actor, mark) }), actor);
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(grant, actor), actor);
            AssertSucceededAfterAdvance(host, carriers.Submit(new[] { CarrierOperation.RemoveTag(actor, mark) }), actor);
            Assert.That(tags.HasExactTag(actor, mark), Is.True);

            if (removeLastSource)
            {
                var manager = host.GetService<IAbilityWorldService>().EntityManager;
                using var effects = manager.CreateEntityQuery(ComponentType.ReadOnly<CEffectInstance>(),
                    ComponentType.ReadOnly<CEffectGrantedTags>());
                manager.AddComponent<WipDeactivateEffect>(effects.GetSingletonEntity());
                Advance(host);
                Assert.That(tags.HasExactTag(actor, mark), Is.False);
            }

            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, actor), actor);
            Advance(host);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth - (removeLastSource ? 0f : Damage)));
        }

        private static void RegisterBuff(ConfigModel config, int code, float magnitude, int[] assetTags, params int[] grantedTags) =>
            config.RegisterEffect(code, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 100, timeUnit = TimeUnit.Frame },
                new ConfAssetTags { tags = assetTags },
                new ConfEffectGrantedTags { tags = grantedTags },
                new MCConfModifiers
                {
                    modifierSettings = new[] { new ModifierSetting
                    {
                        AttrSetCode = Stats, AttrCode = Health, Operation = GEOperation.Add, Magnitude = magnitude,
                        MMC = new NexusFramework.GAS.ECS.MMCConfig()
                    } }
                }
            });

        private static void RegisterDispel(ConfigModel config, int code, ConfRemoveEffectWithTags filter) =>
            config.RegisterEffect(code, new GameplayEffectComponentConfig[] { filter });

        // 复用生产时间轴配置。建宿主、创建角色与结果断言不计入战斗耗时。
        public static double MeasureTimelineWave(System.Action interleave,
            System.Action<double, double> recordFrame = null)
        {
            using var host = new Host(30f, useTimeline: true, useCooldown: true);
            var actors = new int[32];
            actors[0] = CreateActor(host);
            for (var i = 1; i < actors.Length; i++) actors[i] = SpawnActor(host);
            var activated = 0;
            host.RegisterEvent<GASAbilityActivatedEvent>(e => { if (e.Success) activated++; });
            var requests = new CarrierBatchResult[actors.Length];
            var timer = System.Diagnostics.Stopwatch.StartNew();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var i = 0; i < actors.Length; i++) requests[i] = host.RequestActivateAbility(actors[i], FirstAbility);
            for (var frame = 0; frame <= TaskFrame; frame++)
            {
                host.EndFrame(FixedStep);
                if (!host.TryBeginFrame()) Assert.Fail("Battle frame rejected.");
                timer.Stop();
                long endLogic = System.Diagnostics.Stopwatch.GetTimestamp();
                interleave?.Invoke();
                long endFrame = System.Diagnostics.Stopwatch.GetTimestamp();
                const double milliseconds = 1000.0;
                recordFrame?.Invoke((endLogic - start) * milliseconds / System.Diagnostics.Stopwatch.Frequency,
                    (endFrame - start) * milliseconds / System.Diagnostics.Stopwatch.Frequency);
                start = System.Diagnostics.Stopwatch.GetTimestamp();
                timer.Start();
            }
            timer.Stop();
            Assert.That(activated, Is.EqualTo(actors.Length));
            for (var i = 0; i < actors.Length; i++)
            {
                var actor = actors[i];
                AssertSucceeded(RequireQueued(requests[i]), actor);
                Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(30f - Cost));
                Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth - Damage));
                Assert.That(host.GetService<ITagService>().HasExactTag(actor, CooldownTag), Is.True);
            }
            return timer.Elapsed.TotalMilliseconds;
        }

        private static int CreateActor(Host host)
        {
            host.Initialize();
            Assert.That(host.GetService<ICarrierService>().RegisterType(ActorType), Is.Positive);
            Assert.That(host.TryBeginFrame(), Is.True);
            return SpawnActor(host);
        }

        private static int SpawnActor(Host host, int ascId = ActorConfig)
        {
            var carriers = host.GetService<ICarrierService>();
            var previousCount = carriers.TotalCarrierCount;
            var request = RequireQueued(host.RequestCreateGASCarrier(ActorType, ascId));
            host.EndFrame(0f);
            Assert.That(request.IsCompleted, Is.False);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(previousCount));
            Assert.That(host.TryBeginFrame(), Is.True);
            Assert.That(request.IsCompleted, Is.True);
            Assert.That(request.Results, Has.Count.EqualTo(2));
            var actor = request.Results[0].CarrierId;
            Assert.That(actor, Is.Positive);
            AssertSucceeded(request, actor);
            Assert.That(host.TryGetGASLevel(actor, out var level), Is.True);
            Assert.That(level, Is.EqualTo(ascId == ActorConfig ? ActorLevel : 1));
            return actor;
        }

        private static void Advance(Host host)
        {
            host.EndFrame(FixedStep);
            Assert.That(host.TryBeginFrame(), Is.True);
        }

        private static CarrierBatchReceipt RequireQueued(CarrierBatchResult result)
        {
            Assert.That(result.State, Is.EqualTo(CarrierBatchState.Queued));
            return result.Receipt;
        }

        private static void AssertSucceeded(CarrierBatchReceipt receipt, int actor)
        {
            Assert.That(receipt.IsCompleted, Is.True);
            Assert.That(receipt.Results, Is.Not.Empty);
            foreach (var item in receipt.Results)
            {
                Assert.That(item.Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
                Assert.That(item.CarrierId, Is.EqualTo(actor));
            }
        }

        private static void AssertSucceededAfterAdvance(Host host, CarrierBatchResult result, int actor)
        {
            var receipt = RequireQueued(result);
            Advance(host);
            AssertSucceeded(receipt, actor);
        }

        private static bool ReadKeyed(Host host, int actor, int set, int code, out double value) =>
            ((ECSCarrierService)host.GetService<ICarrierService>()).TryGetAttributeValue(actor,
                BattleAttributes.GetSetKey(set), BattleAttributes.GetFieldKey(code), out value);

        private static double ReadRegisteredAttribute(Host host, int actor, int code)
        {
            Assert.That(ReadKeyed(host, actor, Stats, code, out var value), Is.True);
            return value;
        }

        private static float ReadAttribute(Host host, int actor, int code)
        {
            Assert.That(host.TryGetAttribute(actor, Stats, code, out var value), Is.True);
            return value;
        }

        public sealed class ImmediateCostLogic : AbilityLogicBase<XParamNone>
        {
            public ImmediateCostLogic(Entity ability, IArchitecture architecture) : base(ability, architecture) { }
            public override void ActivateAbility(GlobalTimer timer)
            {
                new TaskDoCost(this).Begin(0);
                new TaskDoCooldown(this).Begin(0);
            }
            public override void CancelAbility(GlobalTimer timer) { }
            public override void EndAbility(GlobalTimer timer) { }
            public override void AbilityTick(GlobalTimer timer) { }
        }

        /// <summary>生产回归宿主，启动时安装完整的角色、技能和属性集依赖。</summary>
        private sealed class Host : GASArchitecture
        {
            internal string TaskObservation;
            private readonly float _initialMana;
            private readonly bool _useTimeline;
            private readonly bool _useCooldown;

            private readonly ImmediateCooldownCase? _cooldownCase;

            internal Host(float initialMana, bool useTimeline, bool useCooldown = false, byte instanceId = 0,
                ImmediateCooldownCase? cooldownCase = null)
                : base(instanceId) => (_initialMana, _useTimeline, _useCooldown, _cooldownCase) =
                    (initialMana, useTimeline, useCooldown, cooldownCase);

            protected override float BattleFixedStep => FixedStep;

            /// <summary>注册存在的属性集与技能，缺引用情况由独立负例构造。</summary>
            protected override void OnInit()
            {
                base.OnInit();
                var model = GetModel<ConfigModel>();
                var logic = _useTimeline ? typeof(ALTimeline) : typeof(ImmediateCostLogic);
                AbilityLogicFactory.Register(logic.FullName, logic);
                if (_useTimeline) RegisterTimeline(model);
                model.RegisterAbility(FirstAbility, AbilityConfig(logic.FullName, FirstAbility));
                model.RegisterAbility(SecondAbility, AbilityConfig(logic.FullName, SecondAbility));
                model.RegisterAttrSetDef(Stats, new AttrSetDef
                {
                    AttrSetCode = Stats,
                    Attributes = new[]
                    {
                        new AttrInitDef { Code = Mana, InitValue = _initialMana, UseMinValue = true },
                        new AttrInitDef { Code = Health, InitValue = InitialHealth, UseMinValue = true }
                    }
                });
                model.RegisterAttrSetDef(ResourcesConfigId, new AttrSetDef
                {
                    AttrSetCode = Resources,
                    Attributes = new[]
                    {
                        new AttrInitDef { Code = Mana, InitValue = 25f },
                        new AttrInitDef { Code = Health, InitValue = 30f }
                    }
                });
                model.RegisterAscConfig(ActorConfig, new AscConfigData
                {
                    Level = ActorLevel, AttrSetIds = new[] { Stats, ResourcesConfigId }, AbilityIds = new[] { FirstAbility, SecondAbility },
                    Tags = _cooldownCase == ImmediateCooldownCase.Immune ? new[] { MarkChild } : null
                });
                model.RegisterTagHierarchy(new TagHierarchyData
                {
                    Tags = new[]
                    {
                        new TagNode { Code = CooldownTagCode, Name = CooldownTag },
                        new TagNode { Code = MarkParent, Name = "test.gas.dispel.mark" },
                        new TagNode { Code = MarkChild, Name = "test.gas.dispel.mark.poison" },
                        new TagNode { Code = Element, Name = "test.gas.dispel.element" },
                        new TagNode { Code = Protected, Name = "test.gas.dispel.protected" },
                        new TagNode { Code = ProtectedChild, Name = "test.gas.dispel.protected.boss" },
                        new TagNode { Code = Shared, Name = SharedTag },
                        new TagNode { Code = Removed, Name = RemovedTag }
                    }
                });
            }

            private AbilityComponentConfig[] AbilityConfig(string logic, int ability)
            {
                var configs = new List<AbilityComponentConfig>
                {
                    new MCConfAbilityLogic
                    {
                        AbilityLogicType = logic, Param = _useTimeline ? new XParamALTimelineID(Timeline) : new XParamNone()
                    },
                    new ConfAbilityCost { CostComponentConfigs = Subtract(Mana, Cost) }
                };
                if (_cooldownCase == ImmediateCooldownCase.LaterTag)
                    configs.Add(new ConfAbilityActivationOwnedTags { tags = ability == SecondAbility ? new[] { MarkChild } : System.Array.Empty<int>() });
                if (_useCooldown)
                {
                    var tagCode = _cooldownCase == ImmediateCooldownCase.NonShared && ability == SecondAbility ? Removed : CooldownTagCode;
                    var effect = new List<GameplayEffectComponentConfig>
                    {
                        new ConfDuration { duration = CooldownFrames, timeUnit = TimeUnit.Frame },
                        new ConfEffectGrantedTags { tags = new[] { tagCode } }
                    };
                    switch (_cooldownCase)
                    {
                        case ImmediateCooldownCase.MissingCondition:
                            if (ability == FirstAbility)
                                effect.Add(new ConfApplicationCondition { tags = new[] { MarkParent } });
                            break;
                        case ImmediateCooldownCase.LaterTag:
                            effect.Add(new ConfApplicationRequiredTags { all = new[] { MarkParent } });
                            break;
                        case ImmediateCooldownCase.Immune:
                            effect.Add(new ConfEffectImmunityTags { all = new[] { MarkParent } });
                            break;
                        case ImmediateCooldownCase.Inactive:
                            effect.Add(new ConfOngoingRequiredTags { all = new[] { MarkParent } });
                            break;
                        case ImmediateCooldownCase.StackingOverflow:
                            effect.Add(CooldownStack());
                            break;
                    }
                    configs.Add(new ConfAbilityCooldown { Cooldown = CooldownFrames, CooldownComponentConfigs = effect.ToArray() });
                }
                return configs.ToArray();
            }

            internal static ConfStacking CooldownStack() => new()
            {
                StackType = EffectStackType.AggregateByTarget, StackingCode = CooldownTagCode,
                LimitCount = 1, denyOverflowApplication = true, overflowEffects = System.Array.Empty<GameplayEffectComponentConfig[]>()
            };

            private void RegisterTimeline(ConfigModel model)
            {
                var track = new Track { Name = "Cast" };
                AddClip<TaskDoCost>(new XParamNone());
                if (_useCooldown) AddClip<TaskDoCooldown>(new XParamNone());
                TargetCatcherHelper.RegisterTargetCatcher(typeof(CatchSelf).FullName, typeof(CatchSelf), typeof(XParamNone));
                var damage = new XParamApplyEffects(new[] { DamageEffect });
                damage.SetCatcherType(typeof(CatchSelf).FullName);
                AddClip<TaskApplyEffects>(damage);

                model.RegisterEffect(DamageEffect, Subtract(Health, Damage));
                model.RegisterTimelineAbility(Timeline,
                    new XParamTimeline(Timeline, "Cast", 12, false, new List<Track> { track }));

                void AddClip<T>(XParam parameter) where T : AbilityTaskBase
                {
                    var type = typeof(T);
                    AbilityLogicFactory.RegisterAbilityTask(type.FullName, type);
                    track.TaskClips.Add(new TaskClipData
                    {
                        Name = type.Name, TaskType = type.FullName, StartTime = TaskFrame, EndTime = TaskFrame,
                        Parameter = parameter
                    });
                }
            }
        }

        private static GameplayEffectComponentConfig[] Subtract(int code, float amount) =>
            new GameplayEffectComponentConfig[]
            {
                new MCConfModifiers
                {
                    modifierSettings = new[]
                    {
                        new ModifierSetting
                        {
                            AttrSetCode = Stats, AttrCode = code, Operation = GEOperation.Minus, Magnitude = amount,
                            MMC = new NexusFramework.GAS.ECS.MMCConfig()
                        }
                    }
                }
            };
    }
}
