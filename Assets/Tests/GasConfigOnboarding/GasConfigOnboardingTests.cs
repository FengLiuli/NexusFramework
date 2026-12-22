using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using gasconfigprobe;
using NexusFramework.Config;
using NexusFramework.DataCarrier;
using NexusFramework.GAS;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ConfigOnboarding;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using UnityEngine;

namespace NexusFramework.GasConfigOnboarding.Tests
{
    /// <summary>验证数据包向生产宿主交付角色与属性集时的启动边界。</summary>
    public sealed class GasConfigOnboardingTests
    {
#if NF_CONFIG_PRESETS
        [Serializable]
        public sealed class Capacity : DataTrait
        {
            public double Units;
        }

        [Test]
        public void SameRowInDistinctTablesDeliversIndependentTypedGameplayObjects()
        {
            using var configs = new ConfigHost();
            configs.Initialize();
            var builder = new PresetBuilder();
            const string row = "core:sample.basic";
            builder.Set(new PresetKey("miners", row), new Capacity { Units = 40 });
            builder.Set(new PresetKey("tools", row), new Capacity { Units = 80 });
            using var presets = builder.Build(configs.GetService<ICarrierService>(), MissingPresetPolicy.RejectCatalog);
            var catalog = new GameplayCatalog(presets);
            GameplayPreset Project(Capacity value) => new GameplayPreset().With<Capacity>(
                new Dictionary<string, double> { ["units"] = value.Units });
            catalog.Map<Capacity>("sample:miner", "miners", Project);
            catalog.Map<Capacity>("sample:tool", "tools", Project);
            Assert.IsFalse(catalog.TryGet("sample:unknown", row, out _));
            Assert.IsFalse(catalog.TryGet("sample:miner", "basic", out _));
            Assert.IsFalse(catalog.TryGet("sample:miner", "core:sample.missing", out _));
            using var gas = new GasHost();
            gas.Initialize();
            var carriers = gas.GetService<ICarrierService>();
            Assert.Positive(carriers.RegisterType("sample:miner"));
            Assert.Positive(carriers.RegisterType("sample:tool"));
            Assert.IsTrue(gas.RegisterGameplayTrait(75, new[] { new BattleAttributeDefinition("units", 1, 0) },
                fields => new Capacity { Units = fields["units"] }));
            Assert.IsTrue(gas.TryBeginFrame());
            var miner = gas.RequestCreateFromPreset(catalog, "sample:miner", row);
            var tool = gas.RequestCreateFromPreset(catalog, "sample:tool", row);
            Assert.AreEqual(CarrierBatchState.Queued, miner.State);
            Assert.AreEqual(CarrierBatchState.Queued, tool.State);
            presets.Dispose();
            Assert.IsFalse(catalog.TryGet("sample:miner", row, out _));
            gas.EndFrame(0f);
            Assert.IsTrue(gas.TryBeginFrame());
            Assert.AreEqual(2, carriers.TotalCarrierCount);
            Assert.AreEqual(40, carriers.GetTrait<Capacity>(miner.Receipt.Results[0].CarrierId).Units);
            Assert.AreEqual(80, carriers.GetTrait<Capacity>(tool.Receipt.Results[0].CarrierId).Units);
        }
#else
        [Test]
        public void LegacyConfigExposesTableBridgeWithoutGameplayCatalog()
        {
            var bridge = typeof(GasTableConfiguration).Assembly;
            Assert.IsNull(bridge.GetType("NexusFramework.GAS.ConfigOnboarding.GameplayCatalog"));
        }
#endif

        private const string AscTable = "tbgasonboardingascs";
        private const string SetTable = "tbgasonboardingattrsets";
        private const string SetColumn = "attribute_set_id";
        private const string ScoutKey = "core:gas.asc.scout";
        private const string BrokenKey = "com.nexus.gasprobe:gas.asc.broken";
        private const string ActorType = "GasConfigProbeActor";
        private const int RuntimeAscId = 1;
        private const int RuntimeSetId = 1;
        private const int VitalsCode = 21;
        private const int HealthCode = 31;

        [TestCase(false, 3, 125)]
        [TestCase(true, 7, 240)]
        public void ExcelPacksDrivePublishedCharacter(bool overlay, int expectedLevel, int expectedHealth)
        {
            using var configs = new ConfigHost();
            configs.Initialize();
            var setup = ReadActor(RegisterTables(configs.GetModel<TableModel>(), overlay), ScoutKey);
            using var gas = new GasHost(setup);
            gas.Initialize();

            var actor = SpawnAndPublish(gas);

            Assert.That(gas.TryGetGASLevel(actor, out var level), Is.True);
            Assert.That(level, Is.EqualTo(expectedLevel));
            Assert.That(gas.TryGetAttribute(actor, VitalsCode, HealthCode, out var health), Is.True);
            Assert.That(health, Is.EqualTo(expectedHealth));
        }

        [Test]
        public void MissingSetInMergedTablesIdentifiesReferringRowAndTarget()
        {
            using var configs = new ConfigHost();
            configs.Initialize();
            var tables = RegisterTables(configs.GetModel<TableModel>(), overlay: true);

            var error = Assert.Throws<InvalidOperationException>(() => ReadActor(tables, BrokenKey));

            Assert.That(error.Message, Does.Contain(AscTable).And.Contain(BrokenKey)
                .And.Contain(SetColumn).And.Contain(SetTable).And.Contain("core:gas.attrset.missing"));
            var diagnostics = new List<DataPackDiagnostic>();
            tables.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics, Has.Count.EqualTo(1));
            var diagnostic = diagnostics[0];
            Assert.That(diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.RowNotFound));
            Assert.That(diagnostic.SourceTableName, Is.EqualTo(AscTable));
            Assert.That(diagnostic.SourceRowKey, Is.EqualTo(BrokenKey));
            Assert.That(diagnostic.Column, Is.EqualTo(SetColumn));
            Assert.That(diagnostic.TableName, Is.EqualTo(SetTable));
            Assert.That(diagnostic.RowKey, Is.EqualTo("core:gas.attrset.missing"));
        }

        /// <summary>启动后禁止补装属性集；即使单独提交引用该集合的角色，也不能创建缺失属性的根。</summary>
        [Test]
        public void SameHostRegistrationAfterInitializeDoesNotInstallConfiguredAttributes()
        {
            using var gas = new GasHost();
            gas.Initialize();
            var setup = ReadActor(RegisterTables(gas.GetModel<TableModel>(), overlay: true), ScoutKey);
            var model = gas.GetModel<ConfigModel>();
            Assert.Throws<InvalidOperationException>(() => Install(model, setup));
            Assert.That(model.GetAttrSetDef(RuntimeSetId), Is.Null);
            Assert.That(model.GetAscConfig(RuntimeAscId), Is.Null);

            // 运行时仍能登记 ASC，但没有安装属性集的 World 不得接受该定义。
            model.RegisterAscConfig(RuntimeAscId, setup.Asc);
            var carriers = gas.GetService<ICarrierService>();
            Assert.That(carriers.RegisterType(ActorType), Is.Positive);
            Assert.That(gas.TryBeginFrame(), Is.True);
            var before = carriers.TotalCarrierCount;
            Assert.That(gas.RequestCreateGASCarrier(ActorType, RuntimeAscId).State, Is.EqualTo(CarrierBatchState.Rejected));
            gas.EndFrame(0f);
            Assert.That(gas.TryBeginFrame(), Is.True);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(before));
        }

        private static TableModel RegisterTables(TableModel tables, bool overlay)
        {
            var results = overlay ? ConfigPackRegistration.RegisterAll(tables) : new[] { ConfigPackRegistration.Register(tables) };
            Assert.That(results, Has.Length.EqualTo(overlay ? 2 : 1));
            for (var i = 0; i < results.Length; i++)
            {
                var result = results[i];
                Assert.That(result.Accepted, Is.True, result.Diagnostic?.Message);
                Assert.That(result.Tables.Select(table => table.TableName), Is.EquivalentTo(new[] { AscTable, SetTable }));
                foreach (var table in result.Tables)
                    Assert.That(table.Status, Is.EqualTo(i == 0 ? DataPackTableStatus.Created : DataPackTableStatus.Merged),
                        table.Diagnostic?.Message);
            }
            return tables;
        }

        private static (AscConfigData Asc, AttrSetDef Set) ReadActor(TableModel tables, string actorKey)
        {
            if (tables.GetTable<AscRow>(AscTable) is not { } ascTable || !ascTable.TryGet(actorKey, out var asc))
                throw new InvalidOperationException($"Missing active ASC row '{AscTable}[{actorKey}]'.");
            if (!tables.TryResolveReference<AttributeSetRow>(AscTable, actorKey, SetColumn, SetTable, asc.AttributeSetId, out var set))
                throw new InvalidOperationException($"'{AscTable}[{actorKey}].{SetColumn}' could not resolve '{SetTable}[{asc.AttributeSetId}]'.");

            // 字符串键只用于配置查找；数字 ID 是单角色夹具内的适配句柄，不是包级 ID。
            return (new AscConfigData { Level = asc.Level, AttrSetIds = new[] { RuntimeSetId } },
                new AttrSetDef
                {
                    AttrSetCode = set.SetCode,
                    Attributes = new[] { new AttrInitDef { Code = set.AttributeCode, InitValue = set.InitialValue } }
                });
        }

        private static void Install(ConfigModel model, (AscConfigData Asc, AttrSetDef Set) setup)
        {
            model.RegisterAttrSetDef(RuntimeSetId, setup.Set);
            model.RegisterAscConfig(RuntimeAscId, setup.Asc);
        }

        private static int SpawnAndPublish(GasHost host)
        {
            var carriers = host.GetService<ICarrierService>();
            Assert.That(carriers.RegisterType(ActorType), Is.Positive);
            Assert.That(host.TryBeginFrame(), Is.True);
            var previousCount = carriers.TotalCarrierCount;
            var request = host.RequestCreateGASCarrier(ActorType, RuntimeAscId);
            Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
            host.EndFrame(0f);
            Assert.That(request.Receipt.IsCompleted, Is.False);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(previousCount));
            Assert.That(host.TryBeginFrame(), Is.True);
            Assert.That(request.Receipt.IsCompleted, Is.True);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(previousCount + 1));
            Assert.That(request.Receipt.Results, Has.Count.EqualTo(2));
            var actor = request.Receipt.Results[0].CarrierId;
            Assert.That(actor, Is.Positive);
            foreach (var result in request.Receipt.Results)
            {
                Assert.That(result.Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
                Assert.That(result.CarrierId, Is.EqualTo(actor));
            }
            return actor;
        }

        private static TableModel CreateTableModel() => new(new FileDataPackSource(
            Path.Combine(Application.dataPath, "Tests", "GasConfigOnboarding", "DataPacks")));

        private sealed class ConfigHost : Architecture
        {
            public override string ArchitectureType => "GasConfigProbe";

            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(CreateTableModel());
            }
        }

        private sealed class GasHost : GASArchitecture
        {
            private readonly (AscConfigData Asc, AttrSetDef Set)? _setup;

            internal GasHost((AscConfigData Asc, AttrSetDef Set)? setup = null) => _setup = setup;

            protected override void RegisterComponents()
            {
                base.RegisterComponents();
                if (!_setup.HasValue) RegisterModel(CreateTableModel());
            }

            protected override void OnInit()
            {
                base.OnInit();
                if (_setup.HasValue) Install(GetModel<ConfigModel>(), _setup.Value);
            }
        }
    }
}
