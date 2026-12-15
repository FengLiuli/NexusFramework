using System;
using System.Collections.Generic;
using System.IO;
using gasconfig;
using NexusFramework.Config;
using NexusFramework.DataCarrier;
using NexusFramework.GAS;
using NexusFramework.GAS.ConfigOnboarding;
using NexusFramework.GAS.Editor;
using NexusFramework.GAS.ECS;
using NUnit.Framework;
using UnityEngine;

namespace NexusFramework.GasConfigOfficial.Tests
{
    /// <summary>通过正式数据包验证 GAS 表格联装、覆盖与生产执行。</summary>
    public sealed class GasConfigOfficialTests
    {
        private const string Scout = "core:gas.asc.scout";
        private const string ActorType = "OfficialGasConfigScout";

        [Test]
        public void CreatesEmptyProjectAndPreservesExistingFiles()
        {
            var root = TemporaryRoot();
            try
            {
                Assert.That(GasConfigOnboardingTools.CreateEmptyTables(root), Is.EqualTo((26, 0)));
                var manifest = Path.Combine(root, "config-pack.json");
                var schema = Path.Combine(root, "Tables.xml");
                var workbook = Path.Combine(root, "Data", "ascs.xlsx");
                var ability = Path.Combine(root, "Data", "abilities.xlsx");
                File.WriteAllText(manifest, "custom manifest bytes");
                File.WriteAllText(schema, "custom schema");
                File.WriteAllText(ability, "custom ability");
                var savedWorkbook = File.ReadAllBytes(workbook);
                File.Delete(Path.Combine(root, "Overlay", "effects.xlsx"));
                Assert.That(GasConfigOnboardingTools.CreateEmptyTables(root), Is.EqualTo((1, 25)));
                Assert.That(File.ReadAllText(manifest), Is.EqualTo("custom manifest bytes"));
                Assert.That(File.ReadAllText(schema), Is.EqualTo("custom schema"));
                Assert.That(File.ReadAllText(ability), Is.EqualTo("custom ability"));
                Assert.That(File.ReadAllBytes(workbook), Is.EqualTo(savedWorkbook));
                Assert.That(GasConfigOnboardingTools.CreateEmptyTables(root), Is.EqualTo((0, 26)));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test, Explicit("Requires Python and the .NET runtime used by NF.Config tools.")]
        public void EditorToolsValidateAndGenerateEmptyProject()
        {
            var root = TemporaryRoot();
            try
            {
                var input = Path.Combine(root, "Empty GAS tables");
                var output = Path.Combine(root, "Generated GAS tables");
                var project = Path.GetDirectoryName(Application.dataPath);
                GasConfigOnboardingTools.CreateEmptyTables(input);
                var manifest = Path.Combine(input, "config-pack.json");
                GasConfigOnboardingTools.ValidateSources(project, manifest);
                Assert.That(Directory.Exists(output), Is.False);
                GasConfigOnboardingTools.Generate(project, manifest, output);
                GasConfigOnboardingTools.Generate(project, manifest, output, check: true);
                var files = Directory.GetFiles(Path.Combine(output, "Resources", "DataPacks"), "*.json", SearchOption.AllDirectories);
                Assert.That(files, Has.Length.EqualTo(22));
                foreach (var file in files) Assert.That(File.ReadAllText(file).Trim(), Is.EqualTo("[]"));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [TestCase(false, 3, 125.5f)]
        [TestCase(true, 7, 240.5f)]
        public void ExcelPacksDrivePublishedAttributes(bool overlay, int expectedLevel, float expectedHealth)
        {
            GasTableConfiguration snapshot;
            using (var config = new ConfigHost())
            {
                config.Initialize();
                var tables = config.GetModel<TableModel>();
                RequireTables(ConfigPackRegistration.Register(tables), DataPackTableStatus.Created);
                if (overlay) RequireTables(tables.RegisterDataPack(Overlay()), DataPackTableStatus.Merged);
                snapshot = Map(tables);
            }

            using var gas = new GasHost(snapshot);
            gas.Initialize();
            Assert.That(snapshot.TryGetAscId(Scout, out var ascId), Is.True);
            Assert.Throws<InvalidOperationException>(() => snapshot.InstallDuringInitialization(gas));
            var carriers = gas.GetService<ICarrierService>();
            Assert.That(carriers.RegisterType(ActorType), Is.Positive);
            Assert.That(gas.TryBeginFrame(), Is.True);
            var before = carriers.TotalCarrierCount;
            var request = gas.RequestCreateGASCarrier(ActorType, ascId);
            Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
            gas.EndFrame(0f);
            Assert.That(request.Receipt.IsCompleted, Is.False);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(before));
            Assert.That(gas.TryBeginFrame(), Is.True);
            Assert.That(request.Receipt.IsCompleted, Is.True);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(before + 1));
            Assert.That(request.Receipt.Results, Has.Count.EqualTo(2));
            var actor = request.Receipt.Results[0].CarrierId;
            Assert.That(actor, Is.Positive);
            foreach (var result in request.Receipt.Results)
            {
                Assert.That(result.Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
                Assert.That(result.CarrierId, Is.EqualTo(actor));
            }
            Assert.That(gas.TryGetGASLevel(actor, out var level), Is.True);
            Assert.That(level, Is.EqualTo(expectedLevel));
            Assert.That(gas.TryGetAttribute(actor, 21, 31, out var health), Is.True);
            Assert.That(health, Is.EqualTo(expectedHealth));
            Assert.That(gas.TryGetAttribute(actor, 21, 32, out var mana), Is.True);
            Assert.That(mana, Is.EqualTo(64f));
        }

        public sealed class FocusCue : GameplayCueBase
        {
            public static int Activations;
            public override void InitParameters(XParam parameter) { }
            public override void OnActivate(float time) => Activations++;
        }

        [TestCase(false, 53f)]
        [TestCase(true, 48f)]
        public void MergedGrantRunsTimelineEffectAndCue(bool overlay, float expectedMana)
        {
            GasTableConfiguration snapshot;
            using (var config = new ConfigHost())
            {
                config.Initialize();
                var tables = config.GetModel<TableModel>();
                RequireTables(ConfigPackRegistration.Register(tables), DataPackTableStatus.Created);
                if (overlay) RequireTables(tables.RegisterDataPack(Overlay()), DataPackTableStatus.Merged);
                snapshot = MapCombat(tables);
            }

            using var host = new GasHost(snapshot);
            host.Initialize();
            Assert.That(snapshot.TryGetAscId(Scout, out var asc), Is.True);
            Assert.That(snapshot.TryGetAbilityId("core:gas.ability.focus", out var ability), Is.True);
            Assert.That(host.GetService<ICarrierService>().RegisterType(ActorType), Is.Positive);
            Assert.That(host.TryBeginFrame(), Is.True);
            var create = host.RequestCreateGASCarrier(ActorType, asc);
            Assert.That(create.State, Is.EqualTo(CarrierBatchState.Queued));
            Advance();
            var actor = create.Receipt.Results[0].CarrierId;
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, "gas.state.ready"), Is.True);
            FocusCue.Activations = 0;
            var activated = new List<GAS.Events.GASAbilityActivatedEvent>();
            host.RegisterEvent<GAS.Events.GASAbilityActivatedEvent>(activated.Add);
            var activate = host.RequestActivateAbility(actor, ability);
            Assert.That(activate.State, Is.EqualTo(CarrierBatchState.Queued));
            Advance();
            Assert.That(activate.Receipt.Results[0].Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
            Assert.That(activated, Has.Count.EqualTo(1));
            Assert.That((activated[0].CarrierId, activated[0].AbilityCode, activated[0].Success), Is.EqualTo((actor, ability, true)));
            Advance();
            Assert.That(host.TryGetAttribute(actor, 21, 32, out var before), Is.True);
            Assert.That(before, Is.EqualTo(64f));
            Assert.That(FocusCue.Activations, Is.Zero);
            Advance();
            Assert.That(host.TryGetAttribute(actor, 21, 32, out var after), Is.True);
            Assert.That(after, Is.EqualTo(expectedMana));
            Assert.That(FocusCue.Activations, Is.EqualTo(1));

            void Advance()
            {
                host.EndFrame(0.125f);
                Assert.That(host.TryBeginFrame(), Is.True);
            }
        }

        /// <summary>同一表格快照交给两个独立宿主后，移除一个宿主的缓存内容不能破坏另一个宿主的授予。</summary>
        [TestCase(false, 53f)]
        [TestCase(true, 48f)]
        public void SharedTableSnapshotIsIndependentAcrossHosts(bool overlay, float expectedMana)
        {
            GasTableConfiguration snapshot;
            using (var config = new ConfigHost())
            {
                config.Initialize();
                var tables = config.GetModel<TableModel>();
                RequireTables(ConfigPackRegistration.Register(tables), DataPackTableStatus.Created);
                if (overlay) RequireTables(tables.RegisterDataPack(Overlay()), DataPackTableStatus.Merged);
                snapshot = MapCombat(tables);
            }
            using var first = new GasHost(snapshot);
            using var second = new GasHost(snapshot, 1);
            first.Initialize();
            second.Initialize();
            Assert.That(snapshot.TryGetAbilityId("core:gas.ability.focus", out var ability), Is.True);
            Assert.That(snapshot.TryGetAscId(Scout, out var asc), Is.True);
            first.GetModel<GAS.Models.ConfigModel>().RegisterAbility(ability, null);
            first.Dispose();
            Assert.That(second.GetService<ICarrierService>().RegisterType(ActorType), Is.Positive);
            Assert.That(second.TryBeginFrame(), Is.True);
            var request = second.RequestCreateGASCarrier(ActorType, asc);
            Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
            second.EndFrame(0f);
            Assert.That(second.TryBeginFrame(), Is.True);
            var actor = request.Receipt.Results[0].CarrierId;
            Assert.That(second.RequestActivateAbility(actor, ability).State, Is.EqualTo(CarrierBatchState.Queued));
            FocusCue.Activations = 0;
            for (var i = 0; i < 4; i++)
            {
                second.EndFrame(0.125f);
                Assert.That(second.TryBeginFrame(), Is.True);
            }
            Assert.That(second.TryGetAttribute(actor, 21, 32, out var mana), Is.True);
            Assert.That(mana, Is.EqualTo(expectedMana));
            Assert.That(FocusCue.Activations, Is.EqualTo(1));
        }

        [Test]
        public void VoidedInitialTagBlocksGrantedAbility()
        {
            GasTableConfiguration snapshot;
            using (var config = new ConfigHost())
            {
                config.Initialize();
                var tables = config.GetModel<TableModel>();
                RequireTables(ConfigPackRegistration.Register(tables), DataPackTableStatus.Created);
                // 只废除初始 Tag 关联，保留技能、授予关系和激活要求。
                var withoutTag = new DataPackEntry(new DataPackId("com.example.broken"), 20,
                    new DataPackTableDeclaration(GasTableConfiguration.AscTagTable));
                Assert.That(tables.RegisterDataPack(withoutTag).Tables[0].Status, Is.EqualTo(DataPackTableStatus.Merged));
                snapshot = MapCombat(tables);
            }

            using var host = new GasHost(snapshot);
            host.Initialize();
            Assert.That(snapshot.TryGetAscId(Scout, out var asc), Is.True);
            Assert.That(snapshot.TryGetAbilityId("core:gas.ability.focus", out var ability), Is.True);
            Assert.That(host.GetModel<GAS.Models.ConfigModel>().GetAscConfig(asc).Value.AbilityIds, Does.Contain(ability));
            Assert.That(host.GetService<ICarrierService>().RegisterType(ActorType), Is.Positive);
            Assert.That(host.TryBeginFrame(), Is.True);
            var create = host.RequestCreateGASCarrier(ActorType, asc);
            Assert.That(create.State, Is.EqualTo(CarrierBatchState.Queued));
            host.EndFrame(0.125f);
            Assert.That(host.TryBeginFrame(), Is.True);
            var actor = create.Receipt.Results[0].CarrierId;
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, "gas.state.ready"), Is.False);
            FocusCue.Activations = 0;
            var activated = new List<GAS.Events.GASAbilityActivatedEvent>();
            host.RegisterEvent<GAS.Events.GASAbilityActivatedEvent>(activated.Add);
            var activate = host.RequestActivateAbility(actor, ability);
            Assert.That(activate.State, Is.EqualTo(CarrierBatchState.Queued));
            for (var frame = 0; frame < 4; frame++)
            {
                host.EndFrame(0.125f);
                Assert.That(host.TryBeginFrame(), Is.True);
            }
            Assert.That(activate.Receipt.Results[0].Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
            Assert.That(activated, Is.Empty);
            Assert.That(host.TryGetAttribute(actor, 21, 32, out var mana), Is.True);
            Assert.That(mana, Is.EqualTo(64f));
            Assert.That(FocusCue.Activations, Is.Zero);
        }

        [Test]
        public void MissingGrantedAbilityFromExcelReportsMergedRow()
        {
            using var config = new ConfigHost();
            config.Initialize();
            var tables = config.GetModel<TableModel>();
            RequireTables(ConfigPackRegistration.Register(tables), DataPackTableStatus.Created);
            var broken = new DataPackEntry(new DataPackId("com.example.broken"), 20,
                new DataPackTableDeclaration(GasTableConfiguration.GrantTable));
            Assert.That(tables.RegisterDataPack(broken).Tables[0].Status, Is.EqualTo(DataPackTableStatus.Merged));
            AssertBadReference(tables, DataPackDiagnosticCode.RowNotFound, GasTableConfiguration.GrantTable,
                "core:gas.grant.focus", "core:gas.ability.missing", "ability_id", GasTableConfiguration.AbilityTable);
        }

        [Test]
        public void MissingReferenceFromExcelReportsMergedRow()
        {
            using var config = new ConfigHost();
            config.Initialize();
            var tables = config.GetModel<TableModel>();
            var results = ConfigPackRegistration.RegisterAll(tables);
            Assert.That(results, Has.Length.EqualTo(3));
            for (var i = 0; i < results.Length; i++)
                RequireTables(results[i], i == 0 ? DataPackTableStatus.Created : DataPackTableStatus.Merged);
            AssertBadReference(tables, DataPackDiagnosticCode.RowNotFound, GasTableConfiguration.AscTable, Scout, "core:gas.set.missing");
        }

        [Test]
        public void TombstoneCannotLeaveActiveAttributesPointingToVoidedSet()
        {
            using var config = new ConfigHost();
            config.Initialize();
            var tables = config.GetModel<TableModel>();
            RequireTables(ConfigPackRegistration.Register(tables), DataPackTableStatus.Created);
            var pack = new DataPackId("com.example.voided");
            var source = new MemoryDataPackSource();
            source.SetTable(pack, GasTableConfiguration.SetTable,
                Luban.SimpleJSON.JSON.Parse("[{\"ID\":\"core:gas.set.vitals\",\"is_void\":true,\"set_code\":21}]"));
            var result = tables.RegisterDataPack(new DataPackEntry(pack, 10,
                new DataPackTableDeclaration(GasTableConfiguration.SetTable)), source);
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables[0].Status, Is.EqualTo(DataPackTableStatus.Merged));
            AssertBadReference(tables, DataPackDiagnosticCode.RowVoided, GasTableConfiguration.AttributeTable, "core:gas.attr.hp", "core:gas.set.vitals");
        }

        private static void AssertBadReference(TableModel tables, DataPackDiagnosticCode code, string table, string row, string target,
            string column = GasTableConfiguration.SetColumn, string targetTable = GasTableConfiguration.SetTable)
        {
            var error = Assert.Throws<InvalidOperationException>(() => MapCombat(tables));
            Assert.That(error.Message, Does.Contain($"{table}[{row}]").And.Contain(target));
            var diagnostics = new List<DataPackDiagnostic>();
            tables.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics, Has.Count.EqualTo(1));
            var diagnostic = diagnostics[0];
            Assert.That(diagnostic.Code, Is.EqualTo(code));
            Assert.That(diagnostic.SourceTableName, Is.EqualTo(table));
            Assert.That(diagnostic.SourceRowKey, Is.EqualTo(row));
            Assert.That(diagnostic.Column, Is.EqualTo(column));
            Assert.That(diagnostic.TableName, Is.EqualTo(targetTable));
            Assert.That(diagnostic.RowKey, Is.EqualTo(target));
        }

        private static void RequireTables(DataPackRegisterResult result, DataPackTableStatus status)
        {
            Assert.That(result.Accepted, Is.True, result.Diagnostic?.Message);
            Assert.That(result.Tables, Has.Count.EqualTo(11));
            foreach (var table in result.Tables) Assert.That(table.Status, Is.EqualTo(status), table.Diagnostic?.Message);
        }

        private static DataPackEntry Overlay() => new(new DataPackId("com.example.gas"), 10,
            new DataPackTableDeclaration(GasTableConfiguration.SetTable), new DataPackTableDeclaration(GasTableConfiguration.AttributeTable),
            new DataPackTableDeclaration(GasTableConfiguration.AscTable), new DataPackTableDeclaration(GasTableConfiguration.TagTable),
            new DataPackTableDeclaration(GasTableConfiguration.AscTagTable), new DataPackTableDeclaration(GasTableConfiguration.GrantTable),
            new DataPackTableDeclaration(GasTableConfiguration.AbilityTable), new DataPackTableDeclaration(GasTableConfiguration.TimelineTable),
            new DataPackTableDeclaration(GasTableConfiguration.EffectTable), new DataPackTableDeclaration(GasTableConfiguration.CueTable),
            new DataPackTableDeclaration(GasTableConfiguration.MmcTable));

        private static GasTableConfiguration MapCombat(TableModel tables) => GasTableConfiguration.ReadCombat<
            AttributeSetRow, AttributeRow, AscRow, TagRow, AscTagRow, GrantRow, AbilityRow, TimelineRow, EffectRow, CueRow, MmcRow>(tables,
            row => (row.ID, row.SetCode),
            row => (row.ID, row.AttributeSetId, row.AttributeCode, row.InitialValue),
            row => (row.ID, row.AttributeSetId, row.Level),
            row => (row.ID, row.Name),
            row => (row.ID, row.AscId, row.TagId),
            row => (row.ID, row.AscId, row.AbilityId),
            row => (row.ID, row.TimelineId, row.RequiredTagId),
            row => (row.ID, row.DurationFrames, row.TriggerFrame, row.EffectId),
            row => (row.ID, row.AttributeId, row.Operation, row.Magnitude, row.MmcId, row.CueId),
            row => (row.ID, row.CueKey, row.RequiredTagId),
            row => (row.ID, row.Scale, row.Offset),
            new Dictionary<string, Type> { ["core:cue.focus"] = typeof(FocusCue) });

        private static GasTableConfiguration Map(TableModel tables) => GasTableConfiguration.Read<AttributeSetRow, AttributeRow, AscRow>(tables,
            row => (row.ID, row.SetCode),
            row => (row.ID, row.AttributeSetId, row.AttributeCode, row.InitialValue),
            row => (row.ID, row.AttributeSetId, row.Level));

        private static string TemporaryRoot() => Path.Combine(Path.GetTempPath(), "NF GAS " + Guid.NewGuid().ToString("N"));

        private sealed class ConfigHost : Architecture
        {
            public override string ArchitectureType => "OfficialGasConfigTests";
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(new TableModel(new FileDataPackSource(Path.Combine(Application.dataPath, "Tests", "GasConfigOfficial", "DataPacks"))));
            }
        }

        /// <summary>按给定实例号安装表格快照的生产宿主。</summary>
        private sealed class GasHost : GASArchitecture
        {
            private readonly GasTableConfiguration mSnapshot;
            protected override float BattleFixedStep => 0.125f;
            /// <summary>允许在同一测试中启动两份互不依赖的架构。</summary>
            internal GasHost(GasTableConfiguration snapshot, byte instanceId = 0) : base(instanceId) => mSnapshot = snapshot;
            protected override void OnInit()
            {
                base.OnInit();
                mSnapshot.InstallDuringInitialization(this);
            }
        }
    }
}
