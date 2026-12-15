using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace NexusFramework.GAS.Tests.Runtime
{
    /// <summary>通过生产宿主验证激活条件、取消清理和表现绑定的回归。</summary>
    public sealed partial class ProductionGASRegressionTests
    {
        private const string ParentMarkName = "test.gas.dispel.mark";
        private const string ChildMarkName = "test.gas.dispel.mark.poison";
        private const int JsonAbility = 13;

        /// <summary>由 JSON 提供阻挡标签；无标签和移除标签后均实际施法，命中时不激活、不扣费。</summary>
        [TestCase(ParentMarkName, "42")]
        [TestCase(ChildMarkName, "42")]
        [TestCase(ChildMarkName, "44,42")]
        public void JsonActivationBlockedTagsRejectOnlyWhileMatchingTagIsHeld(string blocker, string blockedCodes)
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            var logicKey = typeof(ImmediateCostLogic).FullName;
            var loader = host.GetUtility<IConfigLoader>();
            var json = $@"{{""Code"":{JsonAbility},""Type"":""{logicKey}"",""ActivationBlockedTags"":[{blockedCodes}],
                ""Cost"":{{""Modifiers"":[{{""AttrSetCode"":{Stats},""AttrCode"":{Mana},""Operation"":""Minus"",""Magnitude"":7}}]}}}}";
            var configuration = loader.ParseAbility(json);
            Assert.That(configuration, Is.Not.Null);
            host.GetModel<ConfigModel>().RegisterAbility(JsonAbility, configuration);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, JsonAbility), actor);
            var entity = FindGrantedAbility(host, actor, JsonAbility);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var activations = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activations.Add);
            var carrierService = host.GetService<ICarrierService>();
            var tagService = host.GetService<ITagService>();

            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, JsonAbility), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(entity), Is.True);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(23f));
            Assert.That(activations.Select(x => (x.CarrierId, x.AbilityCode, x.Success)),
                Is.EqualTo(new[] { (actor, JsonAbility, true) }));
            AssertSucceededAfterAdvance(host, host.RequestCancelAbility(actor, JsonAbility), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(entity), Is.False);

            AssertSucceededAfterAdvance(host, carrierService.Submit(new[] { CarrierOperation.AddTag(actor, blocker) }), actor);
            Assert.That(tagService.HasExactTag(actor, blocker), Is.True);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, JsonAbility), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(entity), Is.False);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(23f));
            Assert.That(activations, Has.Count.EqualTo(1));

            AssertSucceededAfterAdvance(host, carrierService.Submit(new[] { CarrierOperation.RemoveTag(actor, blocker) }), actor);
            Assert.That(tagService.HasExactTag(actor, blocker), Is.False);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, JsonAbility), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(entity), Is.True);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(16f));
            Assert.That(activations.Select(x => (x.CarrierId, x.AbilityCode, x.Success)),
                Is.EqualTo(new[] { (actor, JsonAbility, true), (actor, JsonAbility, true) }));
        }

        /// <summary>活跃技能只阻挡匹配的资产标签，并在自身结束后让出激活资格。</summary>
        [TestCase(MarkParent, MarkParent, true)]
        [TestCase(MarkParent, MarkChild, true)]
        [TestCase(MarkChild, MarkParent, false)]
        [TestCase(MarkParent, Element, false)]
        [TestCase(MarkParent, 0, false)]
        public void ActiveAbilityBlocksMatchingAssetTagsUntilItEnds(int blockedTag, int assetTag, bool matches)
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            const int blocker = 13;
            const int candidate = 14;
            GrantTagProbeAbility(host, actor, blocker,
                new ConfBlockAbilityWithTags { tags = new[] { blockedTag } },
                new ConfAbilityActivationOwnedTags { tags = new[] { Shared } });
            if (assetTag != 0)
                GrantTagProbeAbility(host, actor, candidate, new ConfAbilityAssetTags { tags = new[] { assetTag } });
            else
                GrantTagProbeAbility(host, actor, candidate);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var blockerEntity = FindGrantedAbility(host, actor, blocker);
            var candidateEntity = FindGrantedAbility(host, actor, candidate);
            var tagService = host.GetService<ITagService>();

            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, blocker), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(blockerEntity), Is.True);
            Assert.That(tagService.HasExactTag(actor, SharedTag), Is.True);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, candidate), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(candidateEntity), Is.EqualTo(!matches));
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(matches ? 23f : 16f));

            AssertSucceededAfterAdvance(host, host.RequestEndAbility(actor, blocker), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(blockerEntity), Is.False);
            Assert.That(tagService.HasExactTag(actor, SharedTag), Is.False);
            if (!matches) return;
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, candidate), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(candidateEntity), Is.True);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(16f));
        }

        /// <summary>打断只移除匹配技能的临时标签来源，不移除未命中技能或调用方提供的同名标签。</summary>
        [TestCase(MarkParent, MarkParent, true)]
        [TestCase(MarkParent, MarkChild, true)]
        [TestCase(MarkChild, MarkParent, false)]
        [TestCase(MarkParent, Element, false)]
        [TestCase(MarkParent, 0, false)]
        public void AbilityCancellationReclaimsOnlyMatchingAbilityTagSources(int cancelTag, int assetTag, bool matches)
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            const int candidate = 13;
            const int interrupt = 14;
            var ownTags = new ConfAbilityActivationOwnedTags { tags = new[] { Removed, Shared } };
            if (assetTag != 0)
                GrantTagProbeAbility(host, actor, candidate, ownTags, new ConfAbilityAssetTags { tags = new[] { assetTag } });
            else
                GrantTagProbeAbility(host, actor, candidate, ownTags);
            GrantTagProbeAbility(host, actor, interrupt, new ConfCancelAbilityWithTags { tags = new[] { cancelTag } });
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var candidateEntity = FindGrantedAbility(host, actor, candidate);
            var interruptEntity = FindGrantedAbility(host, actor, interrupt);
            var carrierService = host.GetService<ICarrierService>();
            var tagService = host.GetService<ITagService>();

            AssertSucceededAfterAdvance(host, carrierService.Submit(new[] { CarrierOperation.AddTag(actor, SharedTag) }), actor);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, candidate), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(candidateEntity), Is.True);
            Assert.That(tagService.HasExactTag(actor, RemovedTag), Is.True);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, interrupt), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(interruptEntity), Is.True);
            Assert.That(manager.HasComponent<CAbilityActive>(candidateEntity), Is.EqualTo(!matches));
            Assert.That(tagService.HasExactTag(actor, RemovedTag), Is.EqualTo(!matches));
            Assert.That(tagService.HasExactTag(actor, SharedTag), Is.True);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(16f));
            AssertSucceededAfterAdvance(host, carrierService.Submit(new[] { CarrierOperation.RemoveTag(actor, SharedTag) }), actor);
            Assert.That(tagService.HasExactTag(actor, SharedTag), Is.EqualTo(!matches));
        }

        /// <summary>关闭时终止 Cue，随后双向解绑，第二个生产宿主可实际绑定并在同一存活对象上播放。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ShutdownUnbindsLivePresentationAfterCueAndAllowsAnotherHostToReuseIt(bool throwDuringRemoval)
        {
            var presentation = new GameObject("Reusable GAS Presentation");
            var first = new Host(30f, useTimeline: false);
            try
            {
                var firstCue = StartBoundCue(first, presentation, throwDuringRemoval);
                var binding = presentation.GetComponent<GASEntityRef>();
                var firstResolver = binding.Resolver;
                var firstRoot = binding.Entity;
                Assert.That(firstResolver.GetEntity(presentation), Is.EqualTo(firstRoot));

                if (throwDuringRemoval)
                {
                    var error = Assert.Throws<AggregateException>(first.Dispose);
                    Assert.That(error.ToString(), Does.Contain(ShutdownCueProbe.FailureMessage));
                }
                else
                {
                    Assert.DoesNotThrow(first.Dispose);
                    Assert.DoesNotThrow(first.Dispose);
                }
                CollectionAssert.AreEqual(new[] { "activate", "deactivate", "remove", "destroy" }, firstCue.Callbacks);
                Assert.That(firstCue.RemovalObject, Is.SameAs(presentation));
                Assert.That(firstCue.RemovalResolver, Is.SameAs(firstResolver));
                Assert.That(firstCue.RemovalEntity, Is.EqualTo(firstRoot));
                Assert.That(binding.Resolver, Is.Null);
                Assert.That(binding.Entity, Is.EqualTo(Entity.Null));
                Assert.That(firstResolver.GetEntity(presentation), Is.EqualTo(Entity.Null));
                Assert.That(firstResolver.GetGameObject(firstRoot), Is.Null);
                Assert.That(presentation != null, Is.True);

                using var second = new Host(30f, useTimeline: false, instanceId: 1);
                var secondCue = StartBoundCue(second, presentation, throwDuringRemoval: false);
                Assert.That(presentation.GetComponent<GASEntityRef>(), Is.SameAs(binding));
                Assert.That(binding.Resolver, Is.Not.SameAs(firstResolver));
                Assert.That(binding.Resolver.GetGameObject(binding.Entity), Is.SameAs(presentation));
                second.Dispose();
                CollectionAssert.AreEqual(new[] { "activate", "deactivate", "remove", "destroy" }, secondCue.Callbacks);
                Assert.That(secondCue.RemovalObject, Is.SameAs(presentation));
                Assert.That(binding.Resolver, Is.Null);
                Assert.That(firstCue.Callbacks, Has.Count.EqualTo(4));
            }
            finally
            {
                try { if (first.State != ArchitectureState.ShutdownFailed) first.Dispose(); }
                finally { UnityEngine.Object.DestroyImmediate(presentation); }
            }
        }

        /// <summary>真实控制链：持续效果施加控制，技能受阻，驱散后允许施法，免疫时不再获得控制。</summary>
        [Test]
        public void ControlEffectBlocksCastingUntilDispelAndRespectsImmunity()
        {
            using var host = new Host(30f, useTimeline: false);
            var source = CreateActor(host);
            var target = SpawnActor(host);
            var model = host.GetModel<ConfigModel>();
            var tags = host.GetService<ITagService>();
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            const int dispel = 22;
            GrantTagProbeAbility(host, target, JsonAbility, new ConfAbilityActivationBlockedTags { none = new[] { MarkParent } });
            var skill = FindGrantedAbility(host, target, JsonAbility);
            model.RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 50, timeUnit = TimeUnit.Frame },
                new ConfEffectImmunityTags { any = new[] { Protected } },
                new ConfAssetTags { tags = new[] { MarkChild } },
                new ConfEffectGrantedTags { tags = new[] { MarkChild } }
            });
            RegisterDispel(model, dispel, new ConfRemoveEffectWithTags { all = new[] { MarkParent } });
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, target, source), target);
            Assert.That(tags.HasExactTag(target, ChildMarkName), Is.True);
            Assert.That(tags.HasExactTag(source, ChildMarkName), Is.False);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(target, JsonAbility), target);
            Assert.That(manager.HasComponent<CAbilityActive>(skill), Is.False);
            Assert.That(ReadAttribute(host, target, Mana), Is.EqualTo(30f));
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(dispel, target, source), target);
            Advance(host);
            Assert.That(tags.HasExactTag(target, ChildMarkName), Is.False);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(target, JsonAbility), target);
            Assert.That(manager.HasComponent<CAbilityActive>(skill), Is.True);
            Assert.That(ReadAttribute(host, target, Mana), Is.EqualTo(23f));
            AssertSucceededAfterAdvance(host, host.RequestEndAbility(target, JsonAbility), target);
            AssertSucceededAfterAdvance(host, host.GetService<ICarrierService>().Submit(new[]
                { CarrierOperation.AddTag(target, "test.gas.dispel.protected.boss") }), target);
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, target, source), target);
            Assert.That(tags.HasExactTag(target, ChildMarkName), Is.False);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(target, JsonAbility), target);
            Assert.That(ReadAttribute(host, target, Mana), Is.EqualTo(16f));
        }

        /// <summary>透过宿主提交技能，同时保留即时扣费供激活断言使用。</summary>
        private static void GrantTagProbeAbility(Host host, int actor, int code, params AbilityComponentConfig[] tags)
        {
            var components = new AbilityComponentConfig[]
            {
                new MCConfAbilityLogic { AbilityLogicType = typeof(ImmediateCostLogic).FullName, Param = new XParamNone() },
                new ConfAbilityCost { CostComponentConfigs = Subtract(Mana, Cost) }
            };
            host.GetModel<ConfigModel>().RegisterAbility(code, components.Concat(tags).ToArray());
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, code), actor);
        }

        /// <summary>从真正的 Carrier 根实体取得已授予的技能实体，用于核对激活状态。</summary>
        private static Entity FindGrantedAbility(Host host, int actor, int abilityCode)
        {
            var carriers = (ECSCarrierService)host.GetService<ICarrierService>();
            Assert.That(carriers.TryGetStoredEntity(actor, out var root), Is.True);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            foreach (var link in manager.GetBuffer<BAbility>(root, isReadOnly: true))
                if (manager.GetComponentData<CAbilityBaseInfo>(link.Ability).Code == abilityCode) return link.Ability;
            Assert.Fail($"Ability {abilityCode} was not granted to carrier {actor}.");
            return Entity.Null;
        }

        /// <summary>在真实生产 World 中为指定对象启动持续 Cue，并返回运行中的实例。</summary>
        private static ShutdownCueProbe StartBoundCue(Host host, GameObject presentation, bool throwDuringRemoval)
        {
            var source = CreateActor(host);
            var targetReceipt = RequireQueued(host.RequestCreateGASCarrier(ActorType, ActorConfig, presentation));
            Advance(host);
            var target = targetReceipt.Results[0].CarrierId;
            AssertSucceeded(targetReceipt, target);
            var cue = new NexusFramework.GAS.ECS.GameplayCueConfig(typeof(ShutdownCueProbe),
                new XParamFloat(throwDuringRemoval ? 1f : 0f));
            host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = -1, timeUnit = TimeUnit.Frame },
                new ConfCueOnTick { cues = new[] { cue } }
            });
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, target, source), target);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<MCCue>());
            var runningCue = (ShutdownCueProbe)manager.GetComponentObject<MCCue>(query.GetSingletonEntity()).cue;
            Assert.That(runningCue.Callbacks, Is.EqualTo(new[] { "activate" }));
            Assert.That(runningCue.ActivationObject, Is.SameAs(presentation));
            return runningCue;
        }

        /// <summary>记录真实 Cue 的生命周期顺序，并可在读取移除回调绑定后故意抛错。</summary>
        public sealed class ShutdownCueProbe : GameplayCueBase<XParamFloat>
        {
            internal const string FailureMessage = "Intentional shutdown cue removal failure.";
            internal readonly List<string> Callbacks = new();
            internal GameObject ActivationObject;
            internal GameObject RemovalObject;
            internal IGASEntityResolver RemovalResolver;
            internal Entity RemovalEntity;

            /// <summary>记录首次播放时解析到的对象。</summary>
            public override void OnActivate(float time)
            {
                Callbacks.Add("activate");
                ActivationObject = GetTargetAscGameObject();
            }

            /// <summary>记录持续播放的停止回调。</summary>
            public override void OnDeactivate(float time) => Callbacks.Add("deactivate");

            /// <summary>记录移除时仍可使用的旧绑定，并在指定场景引发清理异常。</summary>
            public override void OnRemove(float time)
            {
                Callbacks.Add("remove");
                RemovalObject = GetTargetAscGameObject();
                var reference = RemovalObject != null ? RemovalObject.GetComponent<GASEntityRef>() : null;
                RemovalResolver = reference?.Resolver;
                RemovalEntity = reference?.Entity ?? Entity.Null;
                if (Parameter.Value != 0f) throw new InvalidOperationException(FailureMessage);
            }

            /// <summary>记录最终销毁回调，供恰好一次断言使用。</summary>
            public override void OnDestroy(float time) => Callbacks.Add("destroy");
        }
    }
}
