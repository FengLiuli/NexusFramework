using System;
using System.Collections.Generic;
using System.Linq;
using Luban.SimpleJSON;
using NexusFramework.Asset;
using NexusFramework.Config;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.Localization;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NexusFramework.ContentIntegration.Tests
{
    using ContentPacks;

    public sealed class ContentOwnershipTests
    {
        private const string Item = "core:item.potion", Title = "core:ui.potion";
        private const string Formula = "game.formula", Hook = "game.hook", Table = "tbpotion";
        private static readonly Version V = new(1, 0, 0);
        private static readonly VersionRange Range = new(V, new Version(2, 0, 0));
        private static Dependency[] Needs(string id) => new[] { new Dependency(id, Range) };
        private static readonly BundleManifest[] Packages =
        {
            new("game.base", V, new[]
            {
                new PackManifest("core", V, 0, Range, parts: new[]
                {
                    new ContentPart(PartKind.Data, "game.values"),
                    new ContentPart(PartKind.Text, "game.names", "core")
                }, services: new[] { Formula, Hook }),
                new PackManifest("game.art", V, 1, Range, Needs("core"),
                    new[] { new ContentPart(PartKind.Resource, "game.icon") })
            }),
            new("game.dlc", V, new[]
            {
                new PackManifest("dlc.balance", V, 2, Range, Needs("core"),
                    new[] { new ContentPart(PartKind.Data, "dlc.values") }, new[] { Hook })
            }, Needs("game.base")),
            new("game.mods", V, new[]
            {
                new PackManifest("mod.rules", V, 3, Range, Needs("dlc.balance"), services: new[] { Formula }),
                new PackManifest("mod.language", V, 3, Range, Needs("core"),
                    new[] { new ContentPart(PartKind.Text, "mod.names", "core") }),
                new PackManifest("mod.empty", V, 3, Range)
            })
        };

        private static readonly string[] All =
            { "mod.rules", "mod.language", "mod.empty", "dlc.balance", "game.art", "core" };

        private sealed class Step : IPackOperation
        {
            private readonly Action _apply, _release;
            public Step(Action apply = null, Action release = null) => (_apply, _release) = (apply, release);
            public void Apply() => _apply?.Invoke();
            public void Dispose() => _release?.Invoke();
        }

        private sealed class Loader : IAssetLoader
        {
            public int Releases;
            public bool Delay;
            public Action Finish;

            public void Begin(string key, Type type, Action<LoadedAsset> complete)
            {
                void Deliver()
                {
                    var asset = new TextAsset(key);
                    complete(new LoadedAsset(asset, () => { Releases++; Object.DestroyImmediate(asset); }));
                }
                if (Delay) Finish = Deliver;
                else Deliver();
            }
        }

        private sealed class FormulaService : AbstractService
        {
            public readonly string Provider;
            public readonly string[] Hooks;
            public FormulaService(string source, string[] hooks) => (Provider, Hooks) = (source, hooks);
            public int Recover(int input) => Provider == "mod.rules" ? input + Hooks.Length : input;
            protected override void OnInit() { }
            protected override void OnDeinit() { }
        }

        // The game chooses the target Architecture. Only its RegisterComponents can install services.
        private sealed class Batch : Architecture
        {
            public override string ArchitectureType => "contents";
            public readonly Loader Loader = new();
            public readonly TableModel Tables = new();
            public readonly List<string> Hooks = new();
            public string Provider;
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterService<IAssetService>(new AssetService(Loader));
                RegisterModel(Tables);
                RegisterService(new FormulaService(Provider, Hooks.ToArray()));
            }
        }

        private sealed class Row
        {
            public int Heal;
            public static readonly DataPackRowBinding Binding = DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String),
                new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("heal", DataPackColumnType.Int32)
            }, (JSONNode node) => new Row { Heal = node["heal"].AsInt });
        }

        private static void Register(Batch owner, PackManifest pack, int amount)
        {
            var id = new DataPackId(pack.Id);
            var rows = new JSONArray();
            rows.Add(new JSONObject { ["ID"] = Item, ["is_void"] = false, ["heal"] = amount });
            var source = new MemoryDataPackSource();
            source.SetTable(id, Table, rows);
            var entry = new DataPackEntry(id, pack.Priority,
                new DataPackTableDeclaration(Table, pack.Id == "core" ? Row.Binding : null));
            var result = owner.Tables.RegisterDataPack(entry, source);
            if (!result.Accepted || result.Tables.Single().Status == DataPackTableStatus.Failed)
                throw new InvalidOperationException("Failed to register " + pack.Id);
        }

        private sealed class Session : IDisposable
        {
            public readonly Batch Owner = new();
            public readonly LocalizationCatalog Catalog = new();
            public readonly LocalPackRuntime Runtime;
            public readonly List<string> Applied = new();
            private readonly string _custom;
            private readonly Stack<int> _rows = new();
            private readonly Stack<string> _texts = new();
            private LocalContentHost.Assets<TextAsset> _assets;
            private TextAsset _projectAsset;
            public int ProjectReleases;
            public bool FailStart;
            public int Health => _custom == "data" ? _rows.Peek() : Owner.Tables.GetTable<Row>(Table).Get(Item).Heal;
            public string Text => _custom == "text" ? _texts.Peek() : Catalog.Get(Title);
            public TextAsset Icon => _custom == "resource" ? _projectAsset : _assets?.Borrow("game.art", "game.icon");

            public Session(string custom)
            {
                _custom = custom;
                var host = new LocalContentHost(Code, Data, Resource, Language);
                Runtime = new LocalPackRuntime(host, new Dictionary<string, ServicePolicy>
                {
                    [Formula] = ServicePolicy.Replaceable, [Hook] = ServicePolicy.Extensible
                });
            }

            // All content for this sample belongs to a fresh architecture. The first registration
            // owns it, so rollback also removes every row registered by subsequent steps.
            private IPackOperation Code(PackStep step)
            {
                var source = step.Pack.Id;
                if (step.Phase == PackPhase.RegisterService)
                {
                    bool owns = Applied.Count == 0;
                    return new Step(() =>
                    {
                        Applied.Add(source + "/" + step.ServiceKey);
                        if (step.ServiceKey == Formula) Owner.Provider = source;
                        else Owner.Hooks.Add(source);
                    }, () =>
                    {
                        Applied.RemoveAt(Applied.Count - 1);
                        if (step.ServiceKey == Formula) Owner.Provider = null;
                        else Owner.Hooks.RemoveAt(Owner.Hooks.Count - 1);
                        if (owns) Owner.Dispose();
                    });
                }
                return new Step(() =>
                {
                    if (FailStart && step.Phase == PackPhase.Start && source == "mod.rules")
                        throw new InvalidOperationException("Rejected by project");
                });
            }

            private IPackOperation Resource(PackStep step)
            {
                if (_custom == "resource") return new Step(() =>
                {
                    Owner.Initialize();
                    _projectAsset = new TextAsset("project");
                }, () =>
                {
                    Object.DestroyImmediate(_projectAsset);
                    _projectAsset = null;
                    ProjectReleases++;
                });
                IPackOperation mount = null;
                return new Step(() =>
                {
                    Owner.Initialize();
                    _assets = new LocalContentHost.Assets<TextAsset>(Owner.GetService<IAssetService>(), s => s.Part.Key);
                    mount = _assets.Prepare(step);
                    mount.Apply();
                }, () => mount?.Dispose());
            }

            private IPackOperation Data(PackStep step)
            {
                int heal = step.Pack.Id == "core" ? 50 : 80;
                if (_custom == "data") return new Step(() => _rows.Push(heal), () => _rows.Pop());
                return new Step(() => Register(Owner, step.Pack, heal));
            }

            private IPackOperation Language(PackStep step)
            {
                string value = step.Pack.Id == "core" ? "Potion" : "Tonic";
                if (_custom == "text") return new Step(() => _texts.Push(value), () => _texts.Pop());
                return new LocalContentHost.TextTable(Catalog, step,
                    new Dictionary<string, IReadOnlyDictionary<string, string>>
                    {
                        ["en"] = new Dictionary<string, string> { [Title] = value }
                    });
            }

            public void AssertStopped()
            {
                Assert.AreEqual(PackState.Stopped, Runtime.State);
                Assert.IsEmpty(Applied);
                Assert.IsEmpty(_rows);
                Assert.IsEmpty(_texts);
                Assert.IsNull(Icon);
                Assert.IsFalse(Catalog.Has(Title));
                Assert.IsNull(Owner.Tables.GetTable<Row>(Table));
                Assert.AreEqual(ArchitectureState.Shutdown, Owner.State);
            }

            public void Dispose()
            {
                if (Runtime.State == PackState.Running) Runtime.Stop();
                Owner.Dispose();
            }
        }

        [TestCase("default")]
        [TestCase("resource")]
        [TestCase("data")]
        [TestCase("text")]
        public void IndependentImplementationsRestoreBaseOnRestart(string implementation)
        {
            using var other = new Batch { Provider = "independent" };
            other.Initialize();
            var unchanged = other.GetService<FormulaService>();
            foreach (bool withMods in new[] { true, false })
            {
                using var session = new Session(implementation);
                var ids = withMods ? All : new[] { "game.art", "core" };
                var result = session.Runtime.Start(Packages, ids);
                Assert.IsTrue(result.Success, string.Join(", ", result.Failures.Select(f => f.Message)));
                var rule = session.Owner.GetService<FormulaService>();
                Assert.AreEqual(withMods ? "mod.rules" : "core", rule.Provider);
                CollectionAssert.AreEqual(withMods ? new[] { "core", "dlc.balance" } : new[] { "core" }, rule.Hooks);
                Assert.AreEqual(withMods ? 80 : 50, session.Health);
                Assert.AreEqual(withMods ? 82 : 50, rule.Recover(session.Health));
                Assert.AreEqual(withMods ? "Tonic" : "Potion", session.Text);
                Assert.AreEqual(implementation == "resource" ? "project" : "game.icon", session.Icon.text);
                Assert.IsTrue(session.Runtime.Stop().Success);
                session.AssertStopped();
                Assert.AreEqual(implementation == "resource" ? 1 : 0, session.ProjectReleases);
                Assert.AreEqual(implementation == "resource" ? 0 : 1, session.Owner.Loader.Releases);
                Assert.AreSame(unchanged, other.GetService<FormulaService>());
                Assert.AreEqual("independent", unchanged.Provider);
                Assert.IsTrue(unchanged.Initialized);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PendingAssetOrRejectedStartRollsBackEveryCompletedStep(bool pending)
        {
            using var session = new Session("default") { FailStart = !pending };
            session.Owner.Loader.Delay = pending;
            var result = session.Runtime.Start(Packages, All);
            var failure = result.Failures.Single();
            Assert.AreEqual(pending ? "Mount" : "Start", failure.Stage);
            Assert.AreEqual(pending ? "game.art" : "mod.rules", failure.SourceId);
            session.AssertStopped();
            Assert.AreEqual(pending ? 0 : 1, session.Owner.Loader.Releases);
            if (pending) session.Owner.Loader.Finish();
            Assert.AreEqual(1, session.Owner.Loader.Releases);
        }

        [Test]
        public void UndeclaredStepsAreOptionalButDeclaredPartsNeedProviders()
        {
            var runtime = new LocalPackRuntime(new LocalContentHost());
            var empty = new BundleManifest("game.local", V, new[] { new PackManifest("core", V, 0, Range) });
            Assert.IsTrue(runtime.Start(new[] { empty }, new[] { "core" }).Success);
            Assert.IsTrue(runtime.Stop().Success);
            var data = new BundleManifest("game.local", V, new[]
            {
                new PackManifest("core", V, 0, Range, parts: new[] { new ContentPart(PartKind.Data, "game.rows") })
            });
            Assert.AreEqual("Mount", runtime.Start(new[] { data }, new[] { "core" }).Failures.Single().Stage);
        }
    }
}
