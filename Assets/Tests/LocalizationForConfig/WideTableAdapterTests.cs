using System.Linq;
using Luban.SimpleJSON;
using NexusFramework.Config;
using NexusFramework.Localization;
using NUnit.Framework;

namespace NexusFramework.LocalizationForConfig.Tests
{
    public sealed class WideTableAdapterTests
    {
        private sealed class Host : Architecture
        {
            public override string ArchitectureType => "LocalizationTest";
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(new TableModel());
            }
        }

        private sealed class Row
        {
            public string Id, English, Chinese, Japanese;
        }

        private static readonly TextColumn<Row>[] Columns =
        {
            new("en", "en", r => r.English), new("zh_cn", "zh-CN", r => r.Chinese), new("ja", "ja", r => r.Japanese),
            new("fr"), new("description")
        };
        private const string Source = "com.patch", A = "com.patch:a", B = "com.patch:b", Ok = "core:ui.ok", Back = "core:ui.back";
        private Host mHost;
        private LocalizationCatalog mCatalog;
        private WideTableAdapter mAdapter;
        private TableModel Model => mHost.GetModel<TableModel>();

        [SetUp]
        public void Init()
        {
            mHost = new Host();
            mHost.Initialize();
            mCatalog = new LocalizationCatalog();
            mAdapter = new WideTableAdapter(mCatalog);
        }

        [TearDown]
        public void Dispose() => mHost.Dispose();

        private static JSONObject Text(string key, string en = "OK", string zh = "确认", string ja = "はい", bool deleted = false) =>
            new() { ["ID"] = key, ["is_void"] = deleted, ["en"] = en, ["zh_cn"] = zh, ["ja"] = ja, ["fr"] = "Oui", ["description"] = "Note" };

        private void Load(string pack, params (string Table, JSONObject[] Rows)[] inputs)
        {
            var binding = DataPackRowBinding.Create(new DataPackColumn[]
            {
                new("ID", DataPackColumnType.String), new("is_void", DataPackColumnType.Boolean),
                new("en", DataPackColumnType.String), new("zh_cn", DataPackColumnType.String), new("ja", DataPackColumnType.String),
                new("fr", DataPackColumnType.String), new("description", DataPackColumnType.String)
            }, node => new Row { Id = node["ID"].Value, English = node["en"].Value, Chinese = node["zh_cn"].Value, Japanese = node["ja"].Value });
            var source = new MemoryDataPackSource();
            var id = new DataPackId(pack);
            foreach (var input in inputs)
            {
                var array = new JSONArray();
                foreach (var row in input.Rows) array.Add(row);
                source.SetTable(id, input.Table, array);
            }
            var entry = new DataPackEntry(id, 0, inputs.Select(i => new DataPackTableDeclaration(i.Table, binding)).ToArray());
            var result = Model.RegisterDataPack(entry, source);
            Assert.That(result.Accepted, Is.True);
            foreach (var table in result.Tables) Assert.That(table.Status, Is.Not.EqualTo(DataPackTableStatus.Failed));
        }

        private WideTableResult Register(string id, string name, params string[] targets) => mAdapter.Register(Source, id, name,
            targets.Length == 0 ? new[] { "core" } : targets, 10, Model.GetTable<Row>(name), row => row.Id, Columns);

        [Test]
        public void ConfigWideTableMapsExplicitColumnsAndEmptyReloadFallsBack()
        {
            Load("core", ("ui", new[] { Text(Ok), Text(Back, deleted: true) }), ("empty", new[] { Text(Ok, ja: "") }));
            var result = Register(A, "ui");
            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.RowCount, Is.EqualTo(1));
            Assert.That(result.IgnoredColumns, Is.EquivalentTo(new[] { "fr", "description" }));
            StringAssert.Contains("fr", result.Warnings.Single());
            Assert.That(result.Counts.Keys, Is.EquivalentTo(new[] { "en", "zh-CN", "ja" }));
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("OK"));
            mCatalog.SetLanguage("fr");
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("OK"));
            mCatalog.SetLanguage("zh-CN");
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("确认"));
            mCatalog.SetLanguage("ja");
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("はい"));
            Assert.That(Register(A, "empty").Counts["ja"], Is.Zero);
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("OK"));
        }

        [Test]
        public void InvalidTargetsDuplicateSelectorsAndMappingsRejectEntireTable()
        {
            Load("core", ("ui", new[] { Text(Ok), Text(Back) }));
            Assert.That(Register(A, "ui").Success, Is.True);
            Load("com.other", ("ui", new[] { Text("com.other:ui.ok") }));
            var error = Register(A, "ui").Error;
            foreach (var part in new[] { "ui", "com.other:ui.ok", "core" }) StringAssert.Contains(part, error);
            var view = Model.GetTable<Row>("ui");
            var duplicate = mAdapter.Register(Source, A, "ui", new[] { "core" }, 0, view, _ => Ok, Columns);
            StringAssert.Contains("DuplicateKey", duplicate.Error);
            foreach (var column in new[] { new TextColumn<Row>("zh-cn", "zh", r => r.Chinese), new TextColumn<Row>("zh_cn", "xx", r => r.Chinese) })
            {
                var invalid = mAdapter.Register(Source, A, "ui", new[] { "core" }, 0, view, r => r.Id, column);
                StringAssert.Contains(column.Name, invalid.Error);
            }
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("OK"));
            Assert.That(mCatalog.Has("com.other:ui.ok"), Is.False);
        }

        [Test]
        public void ReportsOrphansPendingAndCoverageFromLiveConfigViews()
        {
            var items = Enumerable.Range(0, 899).Select(i => Text("core:k" + i, zh: i < 812 ? "有" : "")).ToArray();
            Load("core", ("translations", items.Append(Text("core:ui.removed", zh: "")).ToArray()), ("target", items));
            Load("com.other", ("translations", new[] { Text("com.other:k") }));
            mAdapter.BindTarget("core", Model.GetTable<Row>("target"));
            var result = Register(A, "translations", "core", "com.other");
            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.OrphanKeys, Is.EqualTo(new[] { "core:ui.removed" }));
            Assert.That(result.PendingTargets, Is.EqualTo(new[] { "com.other" }));
            var coverage = result.Coverage.Single(c => c.TableId == A && c.SourcePackId == Source && c.Target == "core" && c.Language == "zh-CN");
            Assert.That((coverage.Provided, coverage.Total), Is.EqualTo((812, 900)));
            Assert.That(coverage.Fraction, Is.EqualTo(0.902).Within(0.001));
            Assert.That(mCatalog.Get("core:ui.removed"), Is.EqualTo("OK"));
            Assert.That(mCatalog.Has("com.other:k"), Is.True);
        }

        [Test]
        public void SiblingReloadRejectsConflictAcrossAllLanguagesAndRevokesIndependently()
        {
            Load("core", ("first", new[] { Text(Ok) }), ("second", new[] { Text(Back, "Back", "返回") }),
                ("conflict", new[] { Text(Back, "Changed"), Text(Ok, "", "", "bad") }), ("newfirst", new[] { Text("core:new", "New") }));
            Assert.That(Register(A, "first").Success, Is.True);
            Assert.That(Register(B, "second").Success, Is.True);
            StringAssert.Contains("DuplicateKey", Register(B, "conflict").Error);
            Assert.That(mCatalog.Get(Back), Is.EqualTo("Back"));
            mCatalog.SetLanguage("zh_CN");
            Assert.That(mCatalog.Get(Back), Is.EqualTo("返回"));
            mCatalog.SetLanguage("ja");
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("はい"));
            Assert.That(Register(A, "newfirst").Success, Is.True);
            Assert.That(mCatalog.Has(Ok), Is.False);
            Assert.That(mCatalog.TryResolve(Back, out var hit), Is.True);
            Assert.That(hit.TableId, Is.EqualTo(B));
            Assert.That(mCatalog.RemoveTable(Source, B), Is.True);
            Assert.That(mCatalog.Has(Back), Is.False);
            Assert.That(mCatalog.Has("core:new"), Is.True);
        }
    }
}
