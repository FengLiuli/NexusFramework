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
using Unity.Entities;

namespace NexusFramework.GAS.Tests.Runtime
{
    public sealed partial class ProductionGASRegressionTests
    {
        [TestCase(false, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        public void AdditionalConditionRequiresAllTargetTags(bool addShared, bool requireMissingTag, bool applies)
        {
            using var host = new Host(initialMana: 30f, useTimeline: false);
            var actor = CreateActor(host);
            var carriers = host.GetService<ICarrierService>();
            AssertSucceededAfterAdvance(host, carriers.Submit(new[]
            {
                CarrierOperation.AddTag(actor, "test.gas.dispel.mark.poison")
            }), actor);
            if (addShared)
                AssertSucceededAfterAdvance(host, carriers.Submit(new[] { CarrierOperation.AddTag(actor, SharedTag) }), actor);

            var effect = Subtract(Health, Damage).ToList();
            effect.Add(new ConfApplicationCondition { tags = new[] { MarkParent, Shared } });
            if (requireMissingTag)
                effect.Add(new ConfApplicationRequiredTags { all = new[] { Removed } });
            host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, effect.ToArray());
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, actor), actor);
            Advance(host);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth - (applies ? Damage : 0f)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EmptyAdditionalConditionDoesNotBlock(bool useNull)
        {
            using var host = new Host(initialMana: 30f, useTimeline: false);
            var actor = CreateActor(host);
            host.GetModel<ConfigModel>().RegisterEffect(DamageEffect, Subtract(Health, Damage)
                .Append(new ConfApplicationCondition { tags = useNull ? null : System.Array.Empty<int>() }).ToArray());
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, actor), actor);
            Advance(host);
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth - Damage));
        }

        [Test]
        public void RejectedConditionLeavesSharedCooldownForSecondAbility()
        {
            const float initialMana = 30f;
            using var host = new Host(initialMana, useTimeline: false, useCooldown: true,
                cooldownCase: ImmediateCooldownCase.MissingCondition);
            var actor = CreateActor(host);
            var activations = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activations.Add);
            var first = RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
            var second = RequireQueued(host.RequestActivateAbility(actor, SecondAbility));
            Assert.That(first.ExecutionFrame, Is.EqualTo(second.ExecutionFrame));
            Advance(host);
            AssertSucceeded(first, actor);
            AssertSucceeded(second, actor);
            Assert.That(activations.Select(evt => (evt.AbilityCode, evt.Success)),
                Is.EqualTo(new[] { (FirstAbility, true), (SecondAbility, true) }));
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(initialMana - 2 * Cost));
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, CooldownTag), Is.True);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            using var effects = manager.CreateEntityQuery(ComponentType.ReadOnly<CEffectInUsage>(), ComponentType.ReadOnly<CDuration>());
            var source = manager.GetComponentData<CCreatedByAbility>(effects.GetSingletonEntity()).sourceAbility;
            Assert.That(manager.GetComponentData<CAbilityBaseInfo>(source).Code, Is.EqualTo(SecondAbility));
        }
    }
}
