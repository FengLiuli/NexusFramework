using System;
using System.Collections.Generic;
using System.IO;
using gasconfig;
using NexusFramework.Config;
using NexusFramework.DataCarrier;
using NexusFramework.GAS;
using NexusFramework.GAS.ConfigOnboarding;
using NexusFramework.GAS.Editor;
using NUnit.Framework;
using UnityEngine;

namespace NexusFramework.GasConfigOfficial.Tests
{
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
                Assert.That(GasConfigOnboardingTools.CreateEmptyTables(root), Is.EqualTo((10, 0)));
                var manifest = Path.Combine(root, "config-pack.json");
                var workbook = Path.Combine(root, "Data", "ascs.xlsx");
                File.WriteAllText(manifest, "custom manifest bytes");
                var savedWorkbook = File.ReadAllBytes(workbook);
                File.Delete(Path.Combine(root, "Overlay", "attributes.xlsx"));
                Assert.That(GasConfigOnboardingTools.CreateEmptyTables(root), Is.EqualTo((1, 9)));
                Assert.That(File.ReadAllText(manifest), Is.EqualTo("custom manifest bytes"));
                Assert.That(File.ReadAllBytes(workbook), Is.EqualTo(savedWorkbook));
                Assert.That(GasConfigOnboardingTools.CreateEmptyTables(root), Is.EqualTo((0, 10)));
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
                Assert.That(files, Has.Length.EqualTo(6));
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

        private static void AssertBadReference(TableModel tables, DataPackDiagnosticCode code, string table, string row, string target)
        {
            var error = Assert.Throws<InvalidOperationException>(() => Map(tables));
            Assert.That(error.Message, Does.Contain($"{table}[{row}]").And.Contain(target));
            var diagnostics = new List<DataPackDiagnostic>();
            tables.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics, Has.Count.EqualTo(1));
            var diagnostic = diagnostics[0];
            Assert.That(diagnostic.Code, Is.EqualTo(code));
            Assert.That(diagnostic.SourceTableName, Is.EqualTo(table));
            Assert.That(diagnostic.SourceRowKey, Is.EqualTo(row));
            Assert.That(diagnostic.Column, Is.EqualTo(GasTableConfiguration.SetColumn));
            Assert.That(diagnostic.TableName, Is.EqualTo(GasTableConfiguration.SetTable));
            Assert.That(diagnostic.RowKey, Is.EqualTo(target));
        }

        private static void RequireTables(DataPackRegisterResult result, DataPackTableStatus status)
        {
            Assert.That(result.Accepted, Is.True, result.Diagnostic?.Message);
            Assert.That(result.Tables, Has.Count.EqualTo(3));
            foreach (var table in result.Tables) Assert.That(table.Status, Is.EqualTo(status), table.Diagnostic?.Message);
        }

        private static DataPackEntry Overlay() => new(new DataPackId("com.example.gas"), 10,
            new DataPackTableDeclaration(GasTableConfiguration.SetTable), new DataPackTableDeclaration(GasTableConfiguration.AttributeTable),
            new DataPackTableDeclaration(GasTableConfiguration.AscTable));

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

        private sealed class GasHost : GASArchitecture
        {
            private readonly GasTableConfiguration mSnapshot;
            internal GasHost(GasTableConfiguration snapshot) => mSnapshot = snapshot;
            protected override void OnInit()
            {
                base.OnInit();
                mSnapshot.InstallDuringInitialization(this);
            }
        }
    }
}
