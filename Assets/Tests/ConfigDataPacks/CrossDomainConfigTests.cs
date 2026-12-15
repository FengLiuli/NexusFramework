using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using configprobe;
using Luban.SimpleJSON;
using NUnit.Framework;

namespace NexusFramework.Config.Tests
{
    public sealed class CrossDomainConfigTests
    {
        private const string TonicKey = "core:item.tonic";
        private const string ElixirKey = "com.nexus.resources:item.elixir";
        private const string BurnKey = "core:effect.burn";
        private const string FreezeKey = "com.nexus.resources:effect.freeze";
        private static readonly DataPackId sCore = new("core");
        private static readonly DataPackId sOverlay = new("com.nexus.resources");

        [Test]
        public void GeneratedRegistrationFeedsBothDomainConsumersBeforeAndAfterOverlay()
        {
            using var host = new ConfigTestArchitecture(new ResourcesDataPackSource());
            host.Initialize();
            var model = host.GetModel<TableModel>();

            AssertBothTables(ConfigPackRegistration.Register(model), DataPackTableStatus.Created);
            Assert.That(ItemDefinitions.Read(model), Is.EqualTo(new[]
            {
                new ItemDefinition("core:item.bandage", 6),
                new ItemDefinition(TonicKey, 12)
            }));
            Assert.That(EffectDefinitions.Read(model), Is.EqualTo(new[] { new EffectDefinition(BurnKey, 3, "fire") }));

            AssertBothTables(model.RegisterDataPack(Overlay()), DataPackTableStatus.Merged);
            Assert.That(ItemDefinitions.Read(model), Is.EqualTo(new[]
            {
                new ItemDefinition(ElixirKey, 8),
                new ItemDefinition("core:item.bandage", 6),
                new ItemDefinition(TonicKey, 24)
            }));
            Assert.That(EffectDefinitions.Read(model), Is.EqualTo(new[]
            {
                new EffectDefinition(FreezeKey, 4, "ice"),
                new EffectDefinition(BurnKey, 7, "arcane")
            }));
        }

        [Test]
        public void BothConsumersReadTheSameDefinitionsAfterReplacingResourcesWithMemory()
        {
            var resources = new ResourcesDataPackSource();
            var memory = new ObservedMemorySource();
            var tables = new[] { ItemDefinitions.TableName, EffectDefinitions.TableName };
            foreach (var pack in new[] { sCore, sOverlay })
            {
                foreach (var table in tables)
                    memory.Storage.SetTable(pack, table, resources.Load(pack, table));
            }

            using var resourceHost = new ConfigTestArchitecture(resources);
            resourceHost.Initialize();
            using var memoryHost = new ConfigTestArchitecture(memory);
            memoryHost.Initialize();
            var resourceModel = resourceHost.GetModel<TableModel>();
            var memoryModel = memoryHost.GetModel<TableModel>();

            AssertBothTables(ConfigPackRegistration.Register(resourceModel), DataPackTableStatus.Created);
            AssertBothTables(ConfigPackRegistration.Register(memoryModel), DataPackTableStatus.Created);
            AssertSameDefinitions(resourceModel, memoryModel);
            AssertBothTables(resourceModel.RegisterDataPack(Overlay()), DataPackTableStatus.Merged);
            AssertBothTables(memoryModel.RegisterDataPack(Overlay()), DataPackTableStatus.Merged);
            AssertSameDefinitions(resourceModel, memoryModel);
            Assert.That(memory.Loads, Is.EquivalentTo(new[] { sCore, sOverlay }
                .SelectMany(pack => tables.Select(table => (pack, table)))));
        }

        /// <summary>同一份物品与效果导出同时走真 Resources、File 和调用方持有的 Memory 数据。</summary>
        [Test]
        public void AllThreeSourcesFeedTheSameTypedItemAndEffectRows()
        {
            var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nf-config-two-tables-" + Guid.NewGuid().ToString("N")));
            try
            {
                var resources = new ResourcesDataPackSource();
                var memory = new MemoryDataPackSource();
                foreach (var pack in new[] { sCore, sOverlay })
                {
                    var packRoot = root.CreateSubdirectory(pack.Value);
                    foreach (var table in new[] { ItemDefinitions.TableName, EffectDefinitions.TableName })
                    {
                        var asset = UnityEngine.Resources.Load<UnityEngine.TextAsset>($"DataPacks/{pack.Value}/{table}");
                        Assert.That(asset, Is.Not.Null, $"Missing generated input for {pack.Value}/{table}.");
                        File.WriteAllBytes(Path.Combine(packRoot.FullName, table + ".json"), asset.bytes);
                        memory.SetTable(pack, table, resources.Load(pack, table));
                    }
                }
                using var resourcesHost = new ConfigTestArchitecture(resources);
                using var filesHost = new ConfigTestArchitecture(new FileDataPackSource(root.FullName));
                using var memoryHost = new ConfigTestArchitecture(memory);
                foreach (var host in new[] { resourcesHost, filesHost, memoryHost })
                {
                    host.Initialize();
                    var model = host.GetModel<TableModel>();
                    AssertBothTables(ConfigPackRegistration.Register(model), DataPackTableStatus.Created);
                    AssertBothTables(model.RegisterDataPack(Overlay()), DataPackTableStatus.Merged);
                }
                AssertSameDefinitions(resourcesHost.GetModel<TableModel>(), filesHost.GetModel<TableModel>());
                AssertSameDefinitions(resourcesHost.GetModel<TableModel>(), memoryHost.GetModel<TableModel>());
            }
            finally { root.Delete(recursive: true); }
        }

        private sealed class ObservedMemorySource : IDataPackDataSource
        {
            internal MemoryDataPackSource Storage { get; } = new();
            internal List<(DataPackId, string)> Loads { get; } = new();

            public JSONNode Load(DataPackId packId, string dataName)
            {
                Loads.Add((packId, dataName));
                return Storage.Load(packId, dataName);
            }
        }

        // 纯数据包由宿主声明表集合，不提供行类型或加载胶水。
        private static DataPackEntry Overlay() => new(sOverlay, 10,
            new DataPackTableDeclaration(ItemDefinitions.TableName), new DataPackTableDeclaration(EffectDefinitions.TableName));

        private static void AssertSameDefinitions(TableModel expected, TableModel actual)
        {
            Assert.That(ItemDefinitions.Read(actual), Is.EqualTo(ItemDefinitions.Read(expected)));
            Assert.That(EffectDefinitions.Read(actual), Is.EqualTo(EffectDefinitions.Read(expected)));
        }

        private static void AssertBothTables(DataPackRegisterResult result, DataPackTableStatus expected)
        {
            Assert.That(result.Accepted, Is.True, result.Diagnostic?.Message);
            Assert.That(result.Tables.Select(table => table.TableName),
                Is.EquivalentTo(new[] { ItemDefinitions.TableName, EffectDefinitions.TableName }));
            foreach (var table in result.Tables)
                Assert.That(table.Status, Is.EqualTo(expected), $"{table.TableName}: {table.Diagnostic?.Message}");
        }
    }

    #region 物品消费方

    internal readonly struct ItemDefinition
    {
        internal readonly string Key;
        internal readonly int StackLimit;

        internal ItemDefinition(string key, int stackLimit) => (Key, StackLimit) = (key, stackLimit);
    }

    internal static class ItemDefinitions
    {
        internal const string TableName = "tbconfigresourcesprobe";

        internal static ItemDefinition[] Read(TableModel model)
        {
            var rows = new List<ItemRow>();
            model.GetTable<ItemRow>(TableName).CopyRowsTo(rows);
            return rows.OrderBy(row => row.ID, StringComparer.Ordinal)
                .Select(row => new ItemDefinition(row.ID, row.StackLimit)).ToArray();
        }
    }

    #endregion

    #region 战斗效果消费方

    internal readonly struct EffectDefinition
    {
        internal readonly string Key;
        internal readonly int Damage;
        internal readonly string DamageKind;

        internal EffectDefinition(string key, int damage, string damageKind) =>
            (Key, Damage, DamageKind) = (key, damage, damageKind);
    }

    internal static class EffectDefinitions
    {
        internal const string TableName = "tbconfigeffectdefinitions";

        internal static EffectDefinition[] Read(TableModel model)
        {
            var rows = new List<EffectRow>();
            model.GetTable<EffectRow>(TableName).CopyRowsTo(rows);
            return rows.OrderBy(row => row.ID, StringComparer.Ordinal)
                .Select(row => new EffectDefinition(row.ID, row.Damage, row.DamageKind)).ToArray();
        }
    }

    #endregion
}
