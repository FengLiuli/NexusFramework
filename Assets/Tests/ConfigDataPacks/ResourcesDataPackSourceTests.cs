using System;
using System.Collections.Generic;
using System.Linq;
using configprobe;
using NUnit.Framework;

namespace NexusFramework.Config.Tests
{
    public sealed class ResourcesDataPackSourceTests
    {
        private const string TableName = "tbconfigresourcesprobe";
        private const string TonicKey = "core:item.tonic";
        private const string ElixirKey = "com.nexus.resources:item.elixir";
        private static readonly DataPackId sCore = new("core");
        private static readonly DataPackId sOverlay = new("com.nexus.resources");
        private static readonly DataPackRowBinding sBinding = DataPackRowBinding.Create(new[]
        {
            new DataPackColumn("ID", DataPackColumnType.String),
            new DataPackColumn("is_void", DataPackColumnType.Boolean),
            new DataPackColumn("stack_limit", DataPackColumnType.Int32)
        }, ItemRow.DeserializeItemRow);

        [Test]
        public void ResourcesRegistersRealLubanRowsAndAppliesADataOnlyOverlay()
        {
            var model = new TableModel();
            using var host = new ConfigTestArchitecture(null, model);
            host.Initialize();
            IDataPackDataSource source = new ResourcesDataPackSource();

            AssertTableStatus(model.RegisterDataPack(BasePack(), source), DataPackTableStatus.Created);
            var table = host.GetModel<TableModel>().GetTable<ItemRow>(TableName);
            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.Get(TonicKey).StackLimit, Is.EqualTo(12));

            AssertTableStatus(model.RegisterDataPack(OverlayPack(), source), DataPackTableStatus.Merged);
            Assert.That(table.Count, Is.EqualTo(3));
            Assert.That(table.Get(TonicKey).StackLimit, Is.EqualTo(24));
            Assert.That(table.Get("core:item.bandage").StackLimit, Is.EqualTo(6));
            Assert.That(table.Get(ElixirKey).StackLimit, Is.EqualTo(8));
        }

        [Test]
        public void ReplacingResourcesWithMemoryDoesNotChangeTheMergedRows()
        {
            var resources = new ResourcesDataPackSource();
            var memory = new MemoryDataPackSource();
            // Memory 源接收相同的 Luban 导出数据；不替换用例中的列契约或解码方法。
            memory.SetTable(sCore, TableName, resources.Load(sCore, TableName));
            memory.SetTable(sOverlay, TableName, resources.Load(sOverlay, TableName));

            using var resourceHost = new ConfigTestArchitecture(resources);
            resourceHost.Initialize();
            using var memoryHost = new ConfigTestArchitecture(memory);
            memoryHost.Initialize();

            var resourceRows = RegisterAndRead(resourceHost);
            var memoryRows = RegisterAndRead(memoryHost);
            Assert.That(resourceRows.Count, Is.EqualTo(3));
            Assert.That(memoryRows.Select(row => (row.ID, row.IsVoid, row.StackLimit)),
                Is.EqualTo(resourceRows.Select(row => (row.ID, row.IsVoid, row.StackLimit))));
        }

        [Test]
        public void MissingEmptyAndJsonNullResourcesRemainDistinct()
        {
            const string missing = "tbconfigresourcesmissing";
            const string empty = "tbconfigresourcesempty";
            const string jsonNull = "tbconfigresourcesnull";
            using var host = new ConfigTestArchitecture(new ResourcesDataPackSource());
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var pack = new DataPackEntry(sCore, 0, new DataPackTableDeclaration(missing, sBinding),
                new DataPackTableDeclaration(empty, sBinding), new DataPackTableDeclaration(jsonNull, sBinding));

            var result = model.RegisterDataPack(pack);
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.MissingTableData));
            Assert.That(result.Tables[1].Status, Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(model.GetTable<ItemRow>(empty).Count, Is.Zero);
            Assert.That(result.Tables[2].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.InvalidTableData));
        }

        [Test]
        public void TruncatedOverrideReportsItsResourcePathAndKeepsTheBaseTable()
        {
            var source = new ResourcesDataPackSource();
            using var host = new ConfigTestArchitecture(source);
            host.Initialize();
            var model = host.GetModel<TableModel>();
            AssertTableStatus(model.RegisterDataPack(BasePack()), DataPackTableStatus.Created);
            var table = model.GetTable<ItemRow>(TableName);
            var original = table.Get(TonicKey);
            var broken = new DataPackId("com.nexus.broken");

            var result = model.RegisterDataPack(new DataPackEntry(broken, 5, new DataPackTableDeclaration(TableName)));
            Assert.That(result.Accepted, Is.True);
            var failure = result.Tables.Single().Diagnostic;
            Assert.That(failure.Code, Is.EqualTo(DataPackDiagnosticCode.LoadFailed));
            Assert.That(failure.Message, Does.Contain($"DataPacks/{broken.Value}/{TableName}"));
            Assert.That(table.Get(TonicKey), Is.SameAs(original));
            Assert.That(table.Count, Is.EqualTo(2));
            AssertTableStatus(model.RegisterDataPack(OverlayPack()), DataPackTableStatus.Merged);
        }

        /// <summary>真实 TextAsset 验证字符保真；重复成员失败后，合法同包表依然可读。</summary>
        [Test]
        public void ResourcesPreservesTextAssetCharactersAndSettlesTablesIndependently()
        {
            const string valid = "tbconfigresourcesstrict";
            const string duplicate = "tbconfigresourcesduplicate";
            const string expected = "a﻿汉\U0001F680";
            var imported = UnityEngine.Resources.Load<UnityEngine.TextAsset>($"DataPacks/core/{valid}");
            Assert.That(imported, Is.Not.Null);
            Assert.That(imported.text, Does.Contain(expected), "The importer must expose the original characters to Config.");
            var source = new ResourcesDataPackSource();
            using var host = new ConfigTestArchitecture(source);
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var strict = DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String),
                new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("literal", DataPackColumnType.String),
                new DataPackColumn("value", DataPackColumnType.Int32)
            }, row => (Literal: row["literal"].Value, Value: row["value"].AsInt));
            var result = model.RegisterDataPack(new DataPackEntry(sCore, 0,
                new DataPackTableDeclaration(duplicate, sBinding), new DataPackTableDeclaration(valid, strict)));
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables[1].Status, Is.EqualTo(DataPackTableStatus.Created), result.Tables[1].Diagnostic?.Message);
            var row = model.GetTable<(string Literal, int Value)>(valid).Get("core:item.strict");
            Assert.That(row.Literal, Is.EqualTo(expected));
            Assert.That(row.Value, Is.EqualTo(24));
            Assert.That(result.Tables[0].Diagnostic?.Code, Is.EqualTo(DataPackDiagnosticCode.LoadFailed));
            Assert.That(result.Tables[0].Diagnostic?.Message, Does.Contain($"DataPacks/core/{duplicate}"));
        }

        [Test]
        public void InvalidLocatorIsRejectedBeforeUnityResourceLookup()
        {
            var source = new ResourcesDataPackSource();
            Assert.Throws<ArgumentException>(() => source.Load(default, TableName));
            Assert.Throws<ArgumentException>(() => source.Load(sCore, "../tbconfigresourcesprobe"));
            Assert.Throws<ArgumentException>(() => source.Load(sCore, TableName + ".json"));
        }

        private static DataPackEntry BasePack() => new(sCore, 0, new DataPackTableDeclaration(TableName, sBinding));
        private static DataPackEntry OverlayPack() => new(sOverlay, 10, new DataPackTableDeclaration(TableName));

        private static void AssertTableStatus(DataPackRegisterResult result, DataPackTableStatus status)
        {
            Assert.That(result.Accepted, Is.True, result.Diagnostic?.Message);
            var table = result.Tables.Single();
            Assert.That(table.Status, Is.EqualTo(status), table.Diagnostic?.Message);
        }

        private static List<ItemRow> RegisterAndRead(ConfigTestArchitecture host)
        {
            var model = host.GetModel<TableModel>();
            AssertTableStatus(model.RegisterDataPack(BasePack()), DataPackTableStatus.Created);
            AssertTableStatus(model.RegisterDataPack(OverlayPack()), DataPackTableStatus.Merged);
            var rows = new List<ItemRow>();
            model.GetTable<ItemRow>(TableName).CopyRowsTo(rows);
            rows.Sort((first, second) => StringComparer.Ordinal.Compare(first.ID, second.ID));
            return rows;
        }
    }
}
