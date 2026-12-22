using System;
using System.Collections.Generic;
using Luban.SimpleJSON;
using NexusFramework.Config;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.Localization;
using NUnit.Framework;

namespace NexusFramework.ContentPacks.Tests
{
    /// <summary>用各模块公开入口校验标识交集，不让一个模块替另一个模块做验证。</summary>
    public sealed class ContentIdentifierMatrixTests
    {
        private static readonly Version VersionOne = new(1, 0, 0);
        private static readonly VersionRange Compatible = new(VersionOne, new Version(2, 0, 0));
        private static readonly DataPackRowBinding RowBinding = DataPackRowBinding.Create(new[]
        {
            new DataPackColumn("ID", DataPackColumnType.String), new DataPackColumn("is_void", DataPackColumnType.Boolean)
        }, row => row["ID"].Value);

        /// <summary>核对包 ID 在 SDK、Config 与 Localization 中的接受结果。</summary>
        [TestCase("core", true)]
        [TestCase("game.mod_2-dev", true)]
        [TestCase("42.mod", true)]
        [TestCase("42", false)]
        [TestCase("game", false)]
        [TestCase("Game.mod", false)]
        [TestCase("game.Mod", false)]
        [TestCase("game..mod", false)]
        [TestCase(".game.mod", false)]
        [TestCase("game.mod.", false)]
        [TestCase("game:mod", false)]
        [TestCase("game/mod", false)]
        [TestCase("game.补丁", false)]
        [TestCase("game.mod\n", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void PackIdsMatchAcrossModules(string id, bool accepted)
        {
            // 用正确的包优先级，排除 SDK 的非标识规则干扰。
            var sdk = Accepts(() => _ = new PackManifest(id, VersionOne, id == "core" ? 0 : 1, Compatible));
            var config = DataPackId.TryParse(id, out _);
            var localization = Accepts(() => LocalizationRules.ValidatePack(id));
            Assert.That((sdk, config, localization), Is.EqualTo((accepted, accepted, accepted)), "SDK, Config, Localization");
        }

        /// <summary>锁定长度 64/65 分界；SDK 逻辑键不允许把保留的包 ID 当成键。</summary>
        [TestCase(64, true)]
        [TestCase(65, false)]
        public void PackIdAndSdkPartKeyEnforceLengthBoundary(int length, bool accepted)
        {
            var id = "game." + new string('a', length - "game.".Length);
            PackIdsMatchAcrossModules(id, accepted);
            Assert.That(Accepts(() => _ = new ContentPart(PartKind.Resource, id)), Is.EqualTo(accepted));
            Assert.Throws<ArgumentException>(() => new ContentPart(PartKind.Resource, "core"));
        }

        /// <summary>Config 通过实际表合并、Localization 通过实际注册校验同一行键。</summary>
        [TestCase("core:item.potion", true)]
        [TestCase("core:药水.é", true)]
        [TestCase("core:ui.{0}", true)]
        [TestCase("core:ui.{name}", true)]
        [TestCase("core:a..b", true)]
        [TestCase("core:É", false)]
        [TestCase("core:ǅ", false)]
        [TestCase("core:𐐀", false)]
        [TestCase("core:aB", false)]
        [TestCase("core:a b", false)]
        [TestCase("core:a b", false)]
        [TestCase("core:a\u0085b", false)]
        [TestCase("core:a\u007fb", false)]
        [TestCase("core:a:b", false)]
        [TestCase("core:", false)]
        [TestCase(":row", false)]
        [TestCase("CORE:row", false)]
        [TestCase("row", false)]
        public void RowKeySyntaxMatchesConfigAndLocalization(string key, bool accepted)
        {
            const string table = "matrix";
            var id = new DataPackId("core");
            var source = new MemoryDataPackSource();
            var rows = new JSONArray();
            rows.Add(new JSONObject { ["ID"] = key, ["is_void"] = false });
            source.SetTable(id, table, rows);
            using var architecture = new MatrixArchitecture();
            architecture.Initialize();
            var result = architecture.Tables.RegisterDataPack(new DataPackEntry(id, 0,
                new DataPackTableDeclaration(table, RowBinding)), source);
            var catalog = new LocalizationCatalog();
            // 根登记成功并不代表表内容通过；必须区分行键诊断。
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables[0].Status, Is.EqualTo(accepted ? DataPackTableStatus.Created : DataPackTableStatus.Failed), "Config");
            if (!accepted) Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.InvalidRowKey));
            Assert.That(Accepts(() => catalog.ReplaceSource("core", new[] { "core" }, 0, "en",
                new Dictionary<string, string> { [key] = "Potion" })), Is.EqualTo(accepted), "Localization");
            if (accepted) Assert.That(catalog.Get(key), Is.EqualTo("Potion"));
        }

        /// <summary>只将相应的参数校验异常转换为拒绝，其他异常保留给测试运行器。</summary>
        private static bool Accepts(Action validate)
        {
            try { validate(); return true; }
            catch (ArgumentException) { return false; }
        }

        /// <summary>在真实 Core 生命周期中持有矩阵用表模型。</summary>
        private sealed class MatrixArchitecture : Architecture
        {
            public override string ArchitectureType => "ContentIdentifierMatrixTest";
            public readonly TableModel Tables = new();

            /// <summary>先安装 Core 默认组件，再注册未初始化的表模型。</summary>
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(Tables);
            }
        }
    }
}
