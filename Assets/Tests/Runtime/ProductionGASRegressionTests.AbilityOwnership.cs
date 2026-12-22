using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NexusFramework.GAS.Models;
using NUnit.Framework;

namespace NexusFramework.GAS.Tests.Runtime
{
    public sealed partial class ProductionGASRegressionTests
    {
        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void TimelineReplayPaysAndHitsOnceAtTaskFrame(bool cancel, bool explicitInput)
        {
            using var host = new Host(40, useTimeline: true);
            var actor = CreateActor(host);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, FirstAbility), actor);
            if (cancel)
                AssertSucceededAfterAdvance(host, host.RequestCancelAbility(actor, FirstAbility), actor);
            for (var i = 0; i < 16; i++) Advance(host);

            var mana = cancel ? 40 : 40 - Cost;
            var health = cancel ? InitialHealth : InitialHealth - Damage;
            Check(mana, health);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, FirstAbility,
                explicitInput ? new XParamALTimelineID(Timeline) : null), actor);
            for (int i = 0; i < TaskFrame; i++)
            {
                Check(mana, health);
                Advance(host);
            }
            Check(mana - Cost, health - Damage);
            for (var i = 0; i < 15; i++) Advance(host);
            Check(mana - Cost, health - Damage);

            void Check(float expectedMana, float expectedHealth)
            {
                Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(expectedMana));
                Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(expectedHealth));
            }
        }

        [TestCase(10f, 0)]
        [TestCase(14f, 1)]
        public void OneRecipeChecksTheCombinedCostBeforeAnyPayment(float initial, int activations)
        {
            using var host = new Host(initial, useTimeline: false);
            var actor = CreateActor(host);
            RegisterImmediateGrant(host, Mana, Mana);
            var events = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(events.Add);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, JsonAbility, out var grant), actor);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(grant), actor);
            Assert.That(events, Has.Count.EqualTo(activations));
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initial - activations * 2 * Cost));
        }

        [Test]
        public void CostsOnDifferentFieldsHaveSeparateBalances()
        {
            using var host = new Host(7, useTimeline: false);
            var actor = CreateActor(host);
            RegisterImmediateGrant(host, Mana, Health);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, JsonAbility, out var grant), actor);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(grant), actor);
            Assert.That(ReadAttribute(host, actor, Mana), Is.Zero);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth - Cost));
        }

        [TestCase(10f, 1)]
        [TestCase(14f, 2)]
        public void TwoGrantsOfTheSameCodeSeeTheAlreadyPaidCost(float initial, int expected)
        {
            using var host = new Host(initial, useTimeline: false);
            var actor = CreateActor(host);
            RegisterImmediateGrant(host, Mana);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, JsonAbility, out var a), actor);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, JsonAbility, out var b), actor);
            var events = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(events.Add);
            var ra = RequireQueued(host.RequestActivateAbility(a));
            var rb = RequireQueued(host.RequestActivateAbility(b));
            Assert.AreEqual(ra.ExecutionFrame, rb.ExecutionFrame);
            host.EndFrame(FixedStep);
            Assert.IsFalse(ra.IsCompleted || rb.IsCompleted);
            Assert.IsEmpty(events);
            Assert.AreEqual(initial, ReadAttribute(host, actor, Mana));
            Assert.IsTrue(host.TryBeginFrame());
            AssertSucceeded(ra, actor);
            AssertSucceeded(rb, actor);
            Assert.That(events.Select(e => e.AbilityCode), Is.EqualTo(Enumerable.Repeat(JsonAbility, expected)));
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initial - expected * Cost));
        }

        [Test]
        public void AmbiguousCodeAndRevokedOrForeignGrantCannotActOnASurvivor()
        {
            using var host = new Host(40, useTimeline: false);
            var actor = CreateActor(host);
            RegisterImmediateGrant(host, Mana);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, JsonAbility, out var a), actor);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, JsonAbility, out var b), actor);
            Assert.AreNotSame(a, b);
            Assert.AreEqual(actor, a.OwnerId);
            Assert.AreEqual(JsonAbility, b.Code);
            using (var other = new Host(40, useTimeline: false, instanceId: 2))
            {
                var otherActor = CreateActor(other);
                Assert.That(other.RequestActivateAbility(a).State, Is.EqualTo(CarrierBatchState.Rejected));
                Assert.AreEqual(40, ReadAttribute(other, otherActor, Mana));
            }
            Invalid(host.RequestActivateAbility(actor, JsonAbility));
            Invalid(host.RequestRemoveAbility(actor, JsonAbility));
            Assert.AreEqual(40, ReadAttribute(host, actor, Mana));
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(b), actor);
            AssertSucceededAfterAdvance(host, host.RequestCancelAbility(b), actor);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(a), actor);
            AssertSucceededAfterAdvance(host, host.RequestEndAbility(a), actor);
            AssertSucceededAfterAdvance(host, host.RequestRemoveAbility(a), actor);
            Invalid(host.RequestActivateAbility(a));
            Invalid(host.RequestRemoveAbility(a));
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(b), actor);
            Assert.AreEqual(40 - 3 * Cost, ReadAttribute(host, actor, Mana));
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, JsonAbility, out var c), actor);
            Invalid(host.RequestActivateAbility(a));
            AssertSucceededAfterAdvance(host, host.RequestRemoveAllAbilities(actor, JsonAbility), actor);
            Invalid(host.RequestActivateAbility(b));
            Invalid(host.RequestActivateAbility(c));
            Assert.AreEqual(40 - 3 * Cost, ReadAttribute(host, actor, Mana));

            void Invalid(CarrierBatchResult result)
            {
                var receipt = RequireQueued(result);
                Advance(host);
                Assert.That(receipt.Results.Single().Status, Is.EqualTo(CarrierOperationStatus.ValidationFailed));
            }
        }

        private static void RegisterImmediateGrant(Host host, params int[] charges)
        {
            var cost = new MCConfModifiers
            {
                modifierSettings = charges.Select(code => new ModifierSetting
                {
                    AttrSetCode = Stats, AttrCode = code, Operation = GEOperation.Minus,
                    Magnitude = Cost, MMC = new NexusFramework.GAS.ECS.MMCConfig()
                }).ToArray()
            };
            host.GetModel<ConfigModel>().RegisterAbility(JsonAbility, new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = JsonAbility, Level = 1 },
                new MCConfAbilityLogic { AbilityLogicType = typeof(ImmediateCostLogic).FullName, Param = new XParamNone() },
                new ConfAbilityCost { CostComponentConfigs = new GameplayEffectComponentConfig[] { cost } }
            });
        }
    }
}
