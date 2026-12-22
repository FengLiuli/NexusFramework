using System;
using System.Collections.Generic;
using System.Linq;
using Luban.SimpleJSON;
using NUnit.Framework;
using UnityEngine;

namespace NexusFramework.Config.Tests
{
    /// <summary>使用生成工具也读取的中立 JSON 验证运行时行键与顺序合并。</summary>
    public sealed class RowKeyContractTests
    {
        private static readonly DataPackRowBinding sBinding = DataPackRowBinding.Create(new[]
        {
            new DataPackColumn("ID", DataPackColumnType.String),
            new DataPackColumn("is_void", DataPackColumnType.Boolean),
            new DataPackColumn("value", DataPackColumnType.Int32)
        }, row => (Key: row["ID"].Value, Value: row["value"].AsInt));

        /// <summary>从 Editor Resources 加载中立数据，使结果不依赖仓库或进程工作目录。</summary>
        [Test]
        public void SharedContractMatchesRuntimeMerging()
        {
            var fixture = Resources.Load<TextAsset>("P006RowKeyContract");
            Assert.That(fixture, Is.Not.Null);
            var matrix = JSON.Parse(fixture.text);
            Assert.That(matrix["version"].AsInt, Is.EqualTo(1));
            Assert.That(matrix["cases"].Count, Is.GreaterThan(0));
            foreach (var example in matrix["cases"].Children)
                AssertCase(example);
        }

        /// <summary>逐包注册；在预期失败的位置检查诊断类型、完整键与行号，在成功路径核对最终行。</summary>
        private static void AssertCase(JSONNode example)
        {
            var label = example["name"].Value;
            var expectedError = example.HasKey("error") ? example["error"].Value : null;
            var packs = example["packs"];
            var failurePack = example.HasKey("failurePack") ? example["failurePack"].AsInt : packs.Count - 1;
            var memory = new MemoryDataPackSource();
            using var host = new ConfigTestArchitecture(memory);
            host.Initialize();
            var model = host.GetModel<TableModel>();
            for (var index = 0; index < packs.Count; index++)
            {
                var pack = packs[index];
                if (!DataPackId.TryParse(pack["id"].Value, out var id))
                {
                    Assert.That(expectedError, Is.EqualTo(nameof(DataPackDiagnosticCode.InvalidPackId)), label);
                    var rejected = model.RegisterDataPack(new DataPackEntry(default, pack["priority"].AsInt,
                        new DataPackTableDeclaration("tbitems", sBinding)));
                    Assert.That(rejected.Accepted, Is.False, label);
                    Assert.That(rejected.Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.InvalidPackId), label);
                    return;
                }
                var tables = pack["tables"];
                var declarations = new List<DataPackTableDeclaration>();
                foreach (var name in tables.Keys)
                {
                    memory.SetTable(id, name, ToRows(tables[name]));
                    declarations.Add(new DataPackTableDeclaration(name, index == 0 ? sBinding : null));
                }
                var result = model.RegisterDataPack(new DataPackEntry(id, pack["priority"].AsInt, declarations.ToArray()));
                Assert.That(result.Accepted, Is.True, label);
                Assert.That(result.Tables.Count, Is.EqualTo(declarations.Count), label);
                foreach (var table in result.Tables)
                {
                    if (expectedError != null && index == failurePack && table.TableName == example["table"].Value)
                    {
                        var rowIndex = example["row"].AsInt;
                        Assert.That(table.Status, Is.EqualTo(DataPackTableStatus.Failed), label);
                        Assert.That(table.Diagnostic.Code.ToString(), Is.EqualTo(expectedError), label);
                        Assert.That(table.Diagnostic.PackId, Is.EqualTo(id), label);
                        Assert.That(table.Diagnostic.RowIndex, Is.EqualTo(rowIndex), label);
                        Assert.That(table.Diagnostic.RowKey, Is.EqualTo(tables[table.TableName][rowIndex][0].Value), label);
                    }
                    else
                    {
                        Assert.That(table.Status, Is.EqualTo(index == 0 ? DataPackTableStatus.Created : DataPackTableStatus.Merged),
                            $"{label}: {table.Diagnostic?.Message}");
                    }
                }
                if (expectedError != null && index == failurePack)
                {
                    Assert.That(result.Tables.Any(t => t.Status == DataPackTableStatus.Failed), Is.True, label);
                    return;
                }
            }
            Assert.That(expectedError, Is.Null, label);
            if (!example.HasKey("final")) return;
            foreach (var name in example["final"].Keys)
                AssertFinal(model.GetTable<(string Key, int Value)>(name), example["final"][name], label);
        }

        /// <summary>把矩阵中的紧凑行序列换成生成工具输出的列节点，不调用受测文本解析。</summary>
        private static JSONArray ToRows(JSONNode input)
        {
            var rows = new JSONArray();
            foreach (var row in input.Children)
                rows.Add(new JSONObject { ["ID"] = row[0].Value, ["value"] = row[1].AsInt, ["is_void"] = row[2].AsBool });
            return rows;
        }

        /// <summary>核对有效、废除和总数；同名及 Unicode 差异按精确原键读取。</summary>
        private static void AssertFinal(ITableReader<(string Key, int Value)> reader, JSONNode expected, string label)
        {
            Assert.That(reader, Is.Not.Null, label);
            Assert.That(reader.TotalCount, Is.EqualTo(expected.Count), label);
            Assert.That(reader.Count, Is.EqualTo(expected.Children.Count(row => !row[2].AsBool)), label);
            foreach (var row in expected.Children)
            {
                var key = row[0].Value;
                var isVoid = row[2].AsBool;
                Assert.That(reader.IsVoid(key), Is.EqualTo(isVoid), label);
                Assert.That(reader.TryGet(key, out var typed), Is.EqualTo(!isVoid), label);
                if (isVoid) continue;
                Assert.That(typed.Key, Is.EqualTo(key), label);
                Assert.That(typed.Value, Is.EqualTo(row[1].AsInt), label);
            }
        }
    }
}
