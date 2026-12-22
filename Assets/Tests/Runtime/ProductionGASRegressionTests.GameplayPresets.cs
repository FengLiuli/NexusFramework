using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using Unity.Entities;

namespace NexusFramework.GAS.Tests.Runtime
{
    public sealed partial class ProductionGASRegressionTests
    {
        private const int Work = 71, Energy = 1, Efficiency = 2, Swing = 72, Boost = 73, Upgrade = 74;
        private const string Miner = "sample:miner", Tool = "sample:drill";

        [Serializable]
        public sealed class WorkStats : DataTrait
        {
            public double Energy;
            public double Efficiency;
        }

        private sealed class WorkCatalog : IGameplayPresetCatalog
        {
            public bool TryGet(string typeName, string row, out GameplayPreset preset)
            {
                preset = null;
                if (row != "ore" || typeName != Miner && typeName != Tool) return false;
                preset = new GameplayPreset(new[] { Swing }).With<WorkStats>(new Dictionary<string, double>
                {
                    ["energy"] = 40, ["efficiency"] = typeName == Miner ? 100 : 80
                });
                return true;
            }
        }

        private static ECSCarrierService InitializeMining(Host host)
        {
            host.Initialize();
            var carriers = (ECSCarrierService)host.GetService<ICarrierService>();
            Assert.That(carriers.RegisterType(Miner), Is.Positive);
            Assert.That(carriers.RegisterType(Tool), Is.Positive);
            Assert.IsTrue(host.RegisterGameplayTrait(Work, new[]
            {
                new BattleAttributeDefinition("energy", Energy, 20, min: 0),
                new BattleAttributeDefinition("efficiency", Efficiency, 90, min: 0)
            }, fields => new WorkStats { Energy = fields["energy"], Efficiency = fields["efficiency"] }));
            var model = host.GetModel<ConfigModel>();
            model.RegisterAbility(Swing, new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = Swing, Level = 1 },
                new MCConfAbilityLogic { AbilityLogicType = typeof(ImmediateCostLogic).FullName, Param = new XParamNone() },
                new ConfAbilityCost { CostComponentConfigs = new GameplayEffectComponentConfig[]
                    { WorkChange(Energy, GEOperation.Minus, 7) } }
            });
            model.RegisterEffect(Boost, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 6, timeUnit = TimeUnit.Frame },
                WorkChange(Efficiency, GEOperation.Add, 20)
            });
            model.RegisterEffect(Upgrade, new GameplayEffectComponentConfig[] { WorkChange(Efficiency, GEOperation.Add, 10) });
            Assert.IsTrue(host.TryBeginFrame());
            return carriers;
        }

        private static MCConfModifiers WorkChange(int code, GEOperation operation, float amount) => new()
        {
            modifierSettings = new[]
            {
                new ModifierSetting { AttrSetCode = Work, AttrCode = code, Operation = operation,
                    Magnitude = amount, MMC = new NexusFramework.GAS.ECS.MMCConfig() }
            }
        };

        [TestCase(false)]
        [TestCase(true)]
        public void MiningRunsWithoutAscOrControllerAndUpgradeSurvivesTimedBoost(bool throughCarrier)
        {
            using var host = new Host(40, useTimeline: false);
            var carriers = InitializeMining(host);
            var catalog = new WorkCatalog();
            Assert.That(host.RequestCreateFromPreset(catalog, Miner, "missing").State, Is.EqualTo(CarrierBatchState.Rejected));
            var first = RequireQueued(host.RequestCreateFromPreset(catalog, Miner, "ore"));
            var other = RequireQueued(host.RequestCreateFromPreset(catalog, Miner, "ore"));
            var drill = RequireQueued(host.RequestCreateFromPreset(catalog, Tool, "ore"));
            Advance(host);
            var id = first.Results[0].CarrierId;
            AssertSucceeded(first, id);
            AssertSucceeded(other, other.Results[0].CarrierId);
            AssertSucceeded(drill, drill.Results[0].CarrierId);
            Assert.AreEqual(3, carriers.TotalCarrierCount);
            Assert.IsTrue(carriers.TryGetStoredEntity(id, out var entity));
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            Assert.IsFalse(manager.HasComponent<CAscBasicData>(entity));
            Assert.IsFalse(host.TryGetGASLevel(id, out _));
            Assert.AreEqual(80, carriers.GetTrait<WorkStats>(drill.Results[0].CarrierId).Efficiency);
            Check(100);
            var copy = carriers.GetTrait<WorkStats>(id);
            copy.Efficiency = -100;
            Check(100);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(id, Swing), id);
            Assert.AreEqual(33, carriers.GetTrait<WorkStats>(id).Energy);
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(Boost, id), id);
            Check(120);
            var upgrade = throughCarrier
                ? carriers.Submit(new[]
                {
                    CarrierOperation.ModifyValue(id, typeof(WorkStats), "efficiency",
                        new[] { new CarrierModifier(CarrierModifierOperation.BaseAdd, 10) })
                })
                : host.RequestApplyEffect(Upgrade, id);
            AssertSucceededAfterAdvance(host, upgrade, id);
            Check(130);
            for (int i = 0; i < 9; i++) Advance(host);
            Check(110);

            void Check(double expected)
            {
                Assert.AreEqual(3, carriers.TotalCarrierCount);
                Assert.AreEqual(expected, carriers.GetTrait<WorkStats>(id).Efficiency);
                Assert.IsTrue(carriers.TryGetValue(id, typeof(WorkStats), "efficiency", out double value));
                Assert.AreEqual(expected, value);
                Assert.IsTrue(host.TryGetAttribute(id, Work, Efficiency, out float adapted));
                Assert.AreEqual(expected, adapted);
                Assert.AreEqual(100, carriers.GetTrait<WorkStats>(other.Results[0].CarrierId).Efficiency);
            }
        }

        [Test]
        public void TimedModifiersUseTheSameStagesAsNonCombatFields()
        {
            using var host = new Host(40, useTimeline: false);
            var carriers = InitializeMining(host);
            var created = RequireQueued(host.RequestCreateFromPreset(new WorkCatalog(), Miner, "ore"));
            Advance(host);
            int id = created.Results[0].CarrierId;
            AssertSucceeded(created, id);
            const int multiplier = 75;
            host.GetModel<ConfigModel>().RegisterEffect(multiplier, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 12, timeUnit = TimeUnit.Frame },
                WorkChange(Efficiency, GEOperation.Multiply, 2)
            });
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(multiplier, id), id);
            Assert.AreEqual(200, carriers.GetTrait<WorkStats>(id).Efficiency);
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(Boost, id), id);
            Assert.AreEqual(240, carriers.GetTrait<WorkStats>(id).Efficiency);
            for (int i = 0; i < 7; i++) Advance(host);
            Assert.AreEqual(200, carriers.GetTrait<WorkStats>(id).Efficiency);
            for (int i = 0; i < 6; i++) Advance(host);
            Assert.AreEqual(100, carriers.GetTrait<WorkStats>(id).Efficiency);
            Assert.AreEqual(1, carriers.TotalCarrierCount);
        }

        [Test]
        public void AttachGameplayPreservesExistingInstanceAndTrait()
        {
            using var host = new Host(40, useTimeline: false);
            var carriers = InitializeMining(host);
            var pending = new CarrierPendingReference();
            var created = RequireQueued(carriers.Submit(new[]
            {
                CarrierOperation.CreateCarrier(Miner, pending),
                CarrierOperation.AddTrait(pending, typeof(WorkStats))
            }));
            Advance(host);
            int id = created.Results[0].CarrierId;
            AssertSucceeded(created, id);
            Assert.IsTrue(carriers.TryGetStoredEntity(id, out var original));
            Assert.AreEqual(90, carriers.GetTrait<WorkStats>(id).Efficiency);
            var catalog = new WorkCatalog();
            AssertSucceededAfterAdvance(host, host.RequestAttachFromPreset(catalog, id, "ore"), id);
            Assert.IsTrue(carriers.TryGetStoredEntity(id, out var attached));
            Assert.AreEqual(original, attached);
            Assert.AreEqual(90, carriers.GetTrait<WorkStats>(id).Efficiency);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(id, Swing), id);
            Assert.AreEqual(13, carriers.GetTrait<WorkStats>(id).Energy);
            var again = RequireQueued(host.RequestAttachFromPreset(catalog, id, "ore"));
            Advance(host);
            Assert.AreEqual(CarrierOperationStatus.Conflict, again.Results[0].Status);
            Assert.AreEqual(1, carriers.TotalCarrierCount);
            Assert.AreEqual(13, carriers.GetTrait<WorkStats>(id).Energy);
        }
    }
}
