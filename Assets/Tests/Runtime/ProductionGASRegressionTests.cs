using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.Tests.Runtime
{
    public sealed class ProductionGASRegressionTests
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
        public void MissingCostSlotBlocksActivation()
        {
            using var host = new Host(10f, useTimeline: false);
            _ = CreateActor(host);
            var actor = SpawnActor(host, ascId: 999);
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
            public override void ActivateAbility(GlobalTimer timer) => new TaskDoCost(this).Begin(0);
            public override void CancelAbility(GlobalTimer timer) { }
            public override void EndAbility(GlobalTimer timer) { }
            public override void AbilityTick(GlobalTimer timer) { }
        }

        private sealed class Host : GASArchitecture
        {
            private readonly float _initialMana;
            private readonly bool _useTimeline;
            private readonly bool _useCooldown;

            internal Host(float initialMana, bool useTimeline, bool useCooldown = false) =>
                (_initialMana, _useTimeline, _useCooldown) = (initialMana, useTimeline, useCooldown);

            protected override float BattleFixedStep => FixedStep;

            protected override void OnInit()
            {
                base.OnInit();
                var model = GetModel<ConfigModel>();
                var logic = _useTimeline ? typeof(ALTimeline) : typeof(ImmediateCostLogic);
                AbilityLogicFactory.Register(logic.FullName, logic);
                if (_useTimeline) RegisterTimeline(model);
                model.RegisterAbility(FirstAbility, AbilityConfig(logic.FullName));
                model.RegisterAbility(SecondAbility, AbilityConfig(logic.FullName));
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
                    Level = ActorLevel, AttrSetIds = new[] { Stats, ResourcesConfigId, 999 }, AbilityIds = new[] { FirstAbility, SecondAbility }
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

            private AbilityComponentConfig[] AbilityConfig(string logic)
            {
                var configs = new List<AbilityComponentConfig>
                {
                    new MCConfAbilityLogic
                    {
                        AbilityLogicType = logic, Param = _useTimeline ? new XParamALTimelineID(Timeline) : new XParamNone()
                    },
                    new ConfAbilityCost { CostComponentConfigs = Subtract(Mana, Cost) }
                };
                if (_useCooldown)
                    configs.Add(new ConfAbilityCooldown
                    {
                        Cooldown = CooldownFrames,
                        CooldownComponentConfigs = new GameplayEffectComponentConfig[]
                        {
                            new ConfDuration { duration = CooldownFrames, timeUnit = TimeUnit.Frame },
                            new ConfEffectGrantedTags { tags = new[] { CooldownTagCode } }
                        }
                    });
                return configs.ToArray();
            }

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
