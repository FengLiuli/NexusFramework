using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Luban.SimpleJSON;
using NexusFramework.Config;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.Localization;
using NUnit.Framework;

namespace NexusFramework.ContentPacks.Tests
{
    public sealed class LocalPackIntegrationTests
    {
        private const string Table = "tbpotion";
        private const string Item = "core:item.potion";
        private const string Name = "core:ui.potion";
        private const string Patch = "game.patch";
        private static readonly Version V1 = new Version(1, 0, 0);
        private static readonly VersionRange Range = new VersionRange(V1, new Version(2, 0, 0));
        private static readonly BundleManifest[] Catalog =
        {
            new BundleManifest("game.local", V1, new[]
            {
                new PackManifest("core", V1, 0, Range, parts: new[]
                {
                    new ContentPart(PartKind.Resource, "core.label"),
                    new ContentPart(PartKind.Data, "core.rows"),
                    new ContentPart(PartKind.Text, "core.names", "core")
                }),
                new PackManifest(Patch, V1, 10, Range, new[] { new Dependency("core", Range) }, new[]
                {
                    new ContentPart(PartKind.Data, "game.patch.rows"),
                    new ContentPart(PartKind.Text, "game.patch.names", "core")
                })
            })
        };

        private sealed class Row
        {
            public string Label;
            public int Limit;
            public static readonly DataPackRowBinding Binding = DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String),
                new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("label", DataPackColumnType.String),
                new DataPackColumn("limit", DataPackColumnType.Int32)
            }, (JSONNode node) => new Row { Label = node["label"].Value, Limit = node["limit"].AsInt });
        }

        private sealed class Batch : Architecture
        {
            public override string ArchitectureType => "LocalContentPackTest";
            public readonly TableModel Tables = new TableModel();
            public readonly LocalizationCatalog Text = new LocalizationCatalog();
            public Stream Resource;
            public string Label;

            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(Tables);
            }
        }

        private sealed class Host : ILocalPackHost
        {
            public readonly LocalResourceHost Resources;

            public Host()
            {
                Resources = new LocalResourceHost(this, "Assets/Tests/ContentPacks",
                    new Dictionary<(string, string), string> { [("core", "core.label")] = "Potion.txt" });
            }

            public Batch Current;
            public Batch Released;
            public bool InvalidRow;
            public bool MissingText;
            public string Resolved;

            public IPackOperation Prepare(PackStep step) => new Operation(this, step);

            private sealed class Operation : IPackOperation
            {
                private readonly Host _host;
                private readonly PackStep _step;
                private bool _ownsBatch;

                public Operation(Host host, PackStep step) => (_host, _step) = (host, step);

                public void Apply()
                {
                    // 每批第一步拥有独立架构，即使后续来源已被受理也能整体丢弃。
                    if (_host.Current == null)
                    {
                        _host.Current = new Batch();
                        _ownsBatch = true;
                        _host.Current.Initialize();
                        if (!_host.Resources.TryBorrow("core.label", out _host.Current.Resource))
                            throw new InvalidOperationException("Missing resource.");
                        using var reader = new StreamReader(_host.Current.Resource, System.Text.Encoding.UTF8, true, 1024, true);
                        _host.Current.Label = reader.ReadLine();
                    }
                    var batch = _host.Current;
                    var pack = _step.Pack;
                    if (_step.Phase == PackPhase.Resolve)
                    {
                        var row = batch.Tables.GetTable<Row>(Table).Get(Item);
                        if (!batch.Text.TryGet(row.Label, out _host.Resolved))
                            throw new InvalidOperationException("Missing item text.");
                    }
                    switch (_step.Part?.Kind)
                    {
                        case PartKind.Data:
                            RegisterRows(batch, pack);
                            break;
                        case PartKind.Text:
                            batch.Text.ReplaceSource(pack.Id, new[] { _step.Part.TargetPackId }, pack.Priority, "en",
                                new Dictionary<string, string> { [Name] = pack.Id == Patch ? "Large " + batch.Label : batch.Label });
                            break;
                    }
                }

                private void RegisterRows(Batch batch, PackManifest pack)
                {
                    var patch = pack.Id == Patch;
                    var id = new DataPackId(pack.Id);
                    var source = new MemoryDataPackSource();
                    var rows = new JSONArray();
                    rows.Add(new JSONObject
                    {
                        ["ID"] = patch && _host.InvalidRow ? "core:item.unknown" : Item,
                        ["is_void"] = false,
                        ["label"] = patch && _host.MissingText ? "core:ui.missing" : Name,
                        ["limit"] = patch ? 20 : 10
                    });
                    source.SetTable(id, Table, rows);
                    var entry = new DataPackEntry(id, pack.Priority, new DataPackTableDeclaration(Table, patch ? null : Row.Binding));
                    var result = batch.Tables.RegisterDataPack(entry, source);
                    if (!result.Accepted) throw new InvalidOperationException(result.Diagnostic.Message);
                    var table = result.Tables.Single();
                    if (table.Status == DataPackTableStatus.Failed)
                        throw new InvalidOperationException("Table failed: " + table.Diagnostic.Message);
                }

                public void Dispose()
                {
                    var batch = _host.Current;
                    if (_step.Part?.Kind == PartKind.Text) batch.Text.RemoveSource(_step.Pack.Id);
                    if (_step.Phase == PackPhase.Resolve) _host.Resolved = null;
                    if (!_ownsBatch) return;
                    _host.Released = batch;
                    _host.Current = null;
                    batch.Dispose();
                }
            }
        }

        private static void AssertReleased(Host host)
        {
            Assert.IsNull(host.Current);
            Assert.IsNull(host.Resolved);
            Assert.AreEqual(ArchitectureState.Shutdown, host.Released.State);
            Assert.IsNull(host.Released.Tables.GetTable<Row>(Table));
            Assert.IsFalse(host.Released.Text.Has(Name));
            Assert.IsFalse(host.Released.Resource.CanRead);
            Assert.IsFalse(host.Resources.TryBorrow("core.label", out _));
        }

        [Test]
        public void ConflictingResourceRollsBackAndDisabledPatchDoesNotMount()
        {
            var host = new Host();
            var runtime = new LocalPackRuntime(host.Resources);
            var conflict = new PackManifest(Patch, V1, 10, Range, new[] { new Dependency("core", Range) },
                new[] { new ContentPart(PartKind.Resource, "core.label") });
            var catalog = new[] { new BundleManifest("game.local", V1, new[] { Catalog[0].Packs[0], conflict }) };
            try
            {
                var failure = runtime.Start(catalog, new[] { "core", Patch }).Failures.Single();
                Assert.AreEqual("Mount", failure.Stage);
                Assert.AreEqual(Patch, failure.SourceId);
                StringAssert.Contains("'core'", failure.Message);
                StringAssert.Contains(Patch, failure.Message);
                StringAssert.Contains("core.label", failure.Message);
                Assert.AreEqual(PackState.Stopped, runtime.State);
                Assert.IsFalse(host.Resources.TryBorrow("core.label", out _));
                Assert.IsNull(host.Current);
                Assert.IsTrue(runtime.Start(catalog, new[] { "core" }).Success);
                Assert.AreEqual("Potion", host.Resolved);
            }
            finally { runtime.Stop(); }
            AssertReleased(host);
        }

        [Test]
        public void ResourceMappingIsSourceScopedAndFailedOperationCannotReleaseOwner()
        {
            var paths = new Dictionary<(string, string), string> { [("core", "core.label")] = "ContentPacks/Potion.txt" };
            var resources = new LocalResourceHost(new Host(), "Assets/Tests", paths);
            paths.Clear();
            var bundle = Catalog[0];
            var part = bundle.Packs[0].Parts[0];
            var core = new PackStep(PackPhase.Mount, bundle.Id, bundle.Packs[0], part: part);
            var patch = new PackStep(PackPhase.Mount, bundle.Id, bundle.Packs[1], part: part);
            using var owner = resources.Prepare(core);
            Assert.IsFalse(resources.TryBorrow(part.Key, out _));
            owner.Apply();
            Assert.IsTrue(resources.TryBorrow(part.Key, out var file));
            Assert.IsFalse(file.CanWrite);
            using (var duplicate = resources.Prepare(patch))
                Assert.Throws<InvalidOperationException>(duplicate.Apply);
            Assert.IsTrue(resources.TryBorrow(part.Key, out var retained));
            Assert.AreSame(file, retained);
            owner.Dispose();
            Assert.IsFalse(file.CanRead);
            using var missing = resources.Prepare(patch);
            StringAssert.Contains("Missing resource mapping", Assert.Throws<InvalidOperationException>(missing.Apply).Message);
            Assert.IsFalse(resources.TryBorrow(part.Key, out _));
        }

        [Test]
        public void InvalidResourcePathsAndMissingFilesLeaveNoOpenHandles()
        {
            var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            try
            {
                var folder = root.CreateSubdirectory("local");
                var file = Path.Combine(folder.FullName, "valid.txt");
                File.WriteAllText(file, "ok");
                var pack = new PackManifest("core", V1, 0, Range, parts: new[]
                {
                    new ContentPart(PartKind.Resource, "core.label"), new ContentPart(PartKind.Resource, "core.second")
                });
                var catalog = new[] { new BundleManifest("game.local", V1, new[] { pack }) };
                foreach (var path in new[] { null, "", ".", "..", "local/../local/valid.txt", "local/./valid.txt",
                             "local//valid.txt", "local\\valid.txt", file, "/local/valid.txt", "C:valid.txt", "local",
                             "local/valid.txt:extra", "local/valid.txt.", "local/valid.txt ", "NUL.txt", "missing.txt" })
                {
                    var resources = new LocalResourceHost(new Host(), root.FullName, new Dictionary<(string, string), string>
                    {
                        [("core", "core.label")] = "local/valid.txt", [("core", "core.second")] = path
                    });
                    var runtime = new LocalPackRuntime(resources);
                    try
                    {
                        var failure = runtime.Start(catalog, new[] { "core" }).Failures.Single();
                        Assert.AreEqual("Mount", failure.Stage, path);
                        Assert.AreEqual("core.second", failure.Step.Part.Key, path);
                        Assert.AreEqual(PackState.Stopped, runtime.State);
                        Assert.IsFalse(resources.TryBorrow("core.label", out _));
                        Assert.IsFalse(resources.TryBorrow("core.second", out _));
                        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    }
                    finally { runtime.Stop(); }
                }
            }
            finally { root.Delete(true); }
        }

        [Test]
        public void LocalFileAndMergedDataAndTextAreReleasedBeforeCoreOnlyRestart()
        {
            var host = new Host();
            var runtime = new LocalPackRuntime(host.Resources);
            try
            {
                Assert.IsTrue(runtime.Start(Catalog, new[] { Patch, "core" }).Success);
                var first = host.Current;
                Assert.IsTrue(first.Resource.CanRead);
                Assert.AreEqual(20, first.Tables.GetTable<Row>(Table).Get(Item).Limit);
                Assert.AreEqual("Large Potion", host.Resolved);
                Assert.IsTrue(first.Text.TryResolve(Name, out var hit));
                Assert.AreEqual(Patch, hit.SourcePackId);
                Assert.IsTrue(runtime.Stop().Success);
                AssertReleased(host);
                Assert.IsTrue(runtime.Start(Catalog, new[] { "core" }).Success);
                Assert.AreNotSame(first, host.Current);
                Assert.AreEqual(10, host.Current.Tables.GetTable<Row>(Table).Get(Item).Limit);
                Assert.AreEqual("Potion", host.Resolved);
            }
            finally { runtime.Stop(); }
            AssertReleased(host);
        }

        [Test]
        public void TableFailureAndUnresolvedTextDiscardBatchBeforeSameIdRetry()
        {
            var host = new Host { InvalidRow = true };
            var runtime = new LocalPackRuntime(host.Resources);
            var enabled = new[] { "core", Patch };
            try
            {
                var failure = runtime.Start(Catalog, enabled).Failures.Single();
                Assert.AreEqual("game.patch.rows", failure.Step.Part.Key);
                StringAssert.StartsWith("Table failed:", failure.Message);
                AssertReleased(host);
                var first = host.Released;
                host.InvalidRow = false;
                host.MissingText = true;
                var unresolved = runtime.Start(Catalog, enabled).Failures.Single();
                Assert.AreEqual("Resolve", unresolved.Stage);
                Assert.AreEqual("Missing item text.", unresolved.Message);
                AssertReleased(host);
                Assert.AreNotSame(first, host.Released);
                host.MissingText = false;
                Assert.IsTrue(runtime.Start(Catalog, enabled).Success);
                Assert.AreNotSame(host.Released, host.Current);
                Assert.AreEqual("Large Potion", host.Resolved);
            }
            finally { runtime.Stop(); }
            AssertReleased(host);
        }
    }
}
