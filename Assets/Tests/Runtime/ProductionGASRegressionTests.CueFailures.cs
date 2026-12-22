using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.TestTools;

namespace NexusFramework.GAS.Tests.Runtime
{
    public sealed partial class ProductionGASRegressionTests
    {
        public sealed class BrokenStartCue : GameplayCueBase
        {
            public int Started, Stopped, Destroyed;
            public override void InitParameters(XParam parameter) { }
            public override void OnActivate(float time)
            {
                Started++;
                throw new InvalidOperationException("injected cue start failure");
            }
            public override void OnDeactivate(float time) => Stopped++;
            public override void OnDestroy(float time) => Destroyed++;
        }

        public sealed class BrokenInitCue : GameplayCueBase
        {
            public override void InitParameters(XParam parameter) =>
                throw new InvalidOperationException("injected cue setup failure");
        }

        [Test]
        public void InstantApplyStartsOneCueBeforeTheInstanceMarkerIsRemoved()
        {
            using var host = new Host(40, useTimeline: false);
            var actor = CreateActor(host);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
            {
                Subtract(Health, Damage).Single(),
                new ConfCueOnApply
                {
                    cues = new[] { new GameplayCueConfig(typeof(DurationCueProbe), new XParamNone()) }
                }
            });
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, actor, actor), actor);
            Assert.AreEqual(InitialHealth - Damage, ReadAttribute(host, actor, Health));
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<MCCue>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            Assert.AreEqual(1, entities.Length);
            var probe = (DurationCueProbe)manager.GetComponentObject<MCCue>(entities[0]).cue;
            Assert.AreEqual(1, probe.Started.Count);
            Advance(host);
            Assert.AreEqual(1, probe.Started.Count);
            Assert.AreEqual(InitialHealth - Damage, ReadAttribute(host, actor, Health));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AThrowingCueLeavesGameplayAndSiblingPresentationRunning(bool failDuringSetup)
        {
            using var host = new Host(40, useTimeline: false);
            var actor = CreateActor(host);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var carriers = host.GetService<ICarrierService>();
            int count = carriers.TotalCarrierCount;
            var changes = new List<GASAttributeChangedEvent>();
            host.RegisterEvent<GASAttributeChangedEvent>(changes.Add);
            var badType = failDuringSetup ? typeof(BrokenInitCue) : typeof(BrokenStartCue);
            host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 6, timeUnit = TimeUnit.Frame },
                Subtract(Health, Damage).Single(),
                new ConfCueOnTick
                {
                    cues = new[] { new GameplayCueConfig(badType, new XParamNone()),
                                   new GameplayCueConfig(typeof(DurationCueProbe), new XParamNone()) }
                }
            });
            var diagnostic = failDuringSetup ? "initialization failed: injected cue setup failure"
                                             : "OnActivate failed: injected cue start failure";
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape("[NF.GAS] Cue " + badType.FullName) +
                ".*" + Regex.Escape(diagnostic)));
            var receipt = RequireQueued(host.RequestApplyEffect(DamageEffect, actor, actor));
            host.EndFrame(FixedStep);
            Assert.IsFalse(receipt.IsCompleted);
            Assert.AreEqual(InitialHealth, ReadAttribute(host, actor, Health));
            Assert.IsEmpty(changes);
            Assert.IsTrue(host.TryBeginFrame());
            AssertSucceeded(receipt, actor);
            Assert.AreEqual(InitialHealth - Damage, ReadAttribute(host, actor, Health));
            Assert.AreEqual(count, carriers.TotalCarrierCount);
            Assert.That(changes.Count(e => e.AttrCode == Health), Is.EqualTo(1));

            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<MCCue>());
            var cues = new List<GameplayCueBase>();
            using (var entities = query.ToEntityArray(Allocator.Temp))
                foreach (var e in entities) cues.Add(manager.GetComponentObject<MCCue>(e).cue);
            Assert.AreEqual(failDuringSetup ? 1 : 2, cues.Count);
            var sibling = cues.OfType<DurationCueProbe>().Single();
            Assert.AreEqual(1, sibling.Started.Count);
            var broken = cues.OfType<BrokenStartCue>().SingleOrDefault();
            if (!failDuringSetup)
            {
                Assert.NotNull(broken);
                Assert.AreEqual(1, broken.Started);
                Assert.AreEqual(1, broken.Stopped);
            }
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, FirstAbility), actor);
            Assert.AreEqual(40 - Cost, ReadAttribute(host, actor, Mana));
            for (int i = 0; i < 9; i++) Advance(host);
            Assert.AreEqual(InitialHealth, ReadAttribute(host, actor, Health));
            Assert.AreEqual(2, changes.Count(e => e.AttrCode == Health));
            Assert.AreEqual(1, sibling.Stopped.Count);
            Assert.AreEqual(1, sibling.DestroyCount);
            Assert.AreEqual(0, query.CalculateEntityCount());
            Assert.AreEqual(count, carriers.TotalCarrierCount);
            if (broken != null)
            {
                Assert.AreEqual(1, broken.Started);
                Assert.AreEqual(1, broken.Stopped);
                Assert.AreEqual(1, broken.Destroyed);
            }
        }
    }
}
