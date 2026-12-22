using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Luban.SimpleJSON;
using NexusFramework.Config;
using NexusFramework.ContentPacks;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.Events;
using NexusFramework.Inventory;
using NexusFramework.Inventory.Demo;
using NexusFramework.Localization;
using NexusFramework.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using static NexusFramework.Inventory.Demo.InventoryDemoBattle;

namespace NexusFramework.Potion.Tests
{
    public sealed class PotionTests
    {
        private const string Item = "core:item.potion", Effect = "core:effect.heal";
        private sealed class Definitions : IItemDefinitionProvider
        {
            public bool TryGet(string key, out ItemDefinition definition)
            {
                definition = new ItemDefinition(2, "custom", useEffect: Effect);
                return key == Item;
            }
        }

        private sealed class Session : IDisposable
        {
            public readonly InventoryDemoHost Host;
            public readonly InventoryDemoBattle Battle;
            public readonly int Actor, Other, Stack, Copy;
            public int Confirmed;

            public Session(int heal = 5, bool replace = false)
            {
                Host = replace ? new InventoryDemoHost(null, new Definitions()) : new InventoryDemoHost();
                Battle = new InventoryDemoBattle(heal);
                Battle.Initialize();
                const string type = "PotionOwner";
                Assert.Positive(Battle.GetService<ICarrierService>().RegisterType(type));
                Assert.IsTrue(Battle.TryBeginFrame());
                var a = Battle.RequestCreateGASCarrier(type, Owner).Receipt;
                var b = Battle.RequestCreateGASCarrier(type, Owner).Receipt;
                Next(0);
                Actor = a.Results[0].CarrierId;
                Other = b.Results[0].CarrierId;
                Assert.AreNotEqual(Actor, Other);
                Host.Start();
                Host.Bind(Battle, Actor, _ => Assert.Fail("Duplicate legacy application"));
                Host.RegisterEvent<ItemUsed>(item => { if (item.Confirmed) Confirmed++; });
                Assert.IsTrue(Host.TryGet(Item, out var def));
                Assert.AreEqual(replace ? 2 : 6, def.MaxStack);
                Stack = Add();
                Copy = Add();
                Assert.AreNotEqual(Stack, Copy);
                Check(2, 40);
            }

            private int Add()
            {
                var bag = Host.Inventory.CreateContainer(ContainerMode.Unordered, 1);
                Assert.IsTrue(bag.Succeeded);
                var stack = Host.Inventory.Add(bag.Handle, Item, 2);
                Assert.IsTrue(stack.Succeeded);
                return stack.Handle;
            }

            public void Next(float dt = .125f)
            {
                Battle.EndFrame(dt);
                Assert.IsTrue(Battle.TryBeginFrame());
            }

            public void Check(int count, int hp)
            {
                Assert.IsTrue(Host.Inventory.TryGetItem(Stack, out var item));
                Assert.AreEqual(count, item.Count);
                Assert.IsTrue(Host.Inventory.TryGetItem(Copy, out var untouched));
                Assert.AreEqual(2, untouched.Count);
                Assert.IsTrue(Battle.TryGetAttribute(Actor, Stats, Health, out var first));
                Assert.IsTrue(Battle.TryGetAttribute(Other, Stats, Health, out var other));
                Assert.AreEqual(hp, first);
                Assert.AreEqual(40, other);
                Assert.IsTrue(Battle.TryGetAttribute(Actor, Stats, Power, out var power));
                Assert.AreEqual(10, power);
            }

            public void Drink(int hp)
            {
                var request = Host.RequestUse(Stack);
                Assert.AreEqual(CarrierBatchState.Queued, request.State);
                Assert.AreEqual(CarrierBatchState.Rejected, Host.RequestUse(Stack).State);
                Check(2, 40);
                Assert.AreEqual(0, Confirmed);
                Next();
                Assert.IsTrue(request.Receipt.IsCompleted);
                Assert.IsNull(request.Receipt.Error);
                Assert.AreEqual(1, request.Receipt.Results.Count);
                Assert.AreEqual(CarrierOperationStatus.Succeeded, request.Receipt.Results[0].Status);
                Assert.AreEqual(Actor, request.Receipt.Results[0].CarrierId);
                Check(1, hp);
                Next();
                Check(1, hp);
                Assert.AreEqual(1, Confirmed);
                Debug.Log($"NF_POTION success hp={hp} count=1 confirmed={Confirmed} copy=2 other=40");
            }

            public void Dispose()
            {
                Host.Dispose();
                Battle.Dispose();
            }
        }

        [Test]
        public void LanguageChangesOnlyPresentation()
        {
            using var session = new Session();
            Assert.IsTrue(session.Host.TryGet(Item, out var potion));
            var catalog = new LocalizationCatalog("en");
            var v = new Version(1, 0, 0);
            var range = new VersionRange(v, new Version(2, 0, 0));
            var core = new PackManifest("core", v, 0, range,
                parts: new[] { new ContentPart(PartKind.Text, "game.names", "core") });
            var patch = new PackManifest("mod.language", v, 1, range, new[] { new Dependency("core", range) },
                new[] { new ContentPart(PartKind.Text, "mod.names", "core") });
            var bundle = new BundleManifest("game.text", v, new[] { core, patch });
            IPackOperation Text(PackStep step)
            {
                bool zh = step.Pack.Id == "mod.language";
                return new LocalContentHost.TextTable(catalog, step,
                    new Dictionary<string, IReadOnlyDictionary<string, string>>
                    {
                        [zh ? "zh" : "en"] = new Dictionary<string, string>
                        {
                            [potion.NameKey] = zh ? "药水" : "Potion",
                            [potion.IconKey] = zh ? "Icons/zh/Potion" : "Icons/en/Potion"
                        }
                    });
            }
            var runtime = new LocalPackRuntime(new LocalContentHost(text: Text));
            Assert.IsTrue(runtime.Start(new[] { bundle }, new[] { core.Id, patch.Id }).Success);
            try
            {
                Assert.AreEqual("Potion", catalog.Get(potion.NameKey));
                Assert.AreEqual("Icons/en/Potion", catalog.Get(potion.IconKey));
                catalog.SetLanguage("zh");
                Assert.AreEqual("药水", catalog.Get(potion.NameKey));
                Assert.AreEqual("Icons/zh/Potion", catalog.Get(potion.IconKey));
                session.Check(2, 40);
                session.Drink(45);
            }
            finally { Assert.IsTrue(runtime.Stop().Success); }
            Assert.IsFalse(catalog.TryResolve(potion.NameKey, out _));
            session.Check(1, 45);
        }

        private sealed class Voice : ICueHandler<SoundCue>
        {
            public bool Fail;
            public int Plays, Clears;
            public void Present(SoundCue cue)
            {
                if (cue.Clip == null) return;
                Plays++;
                if (Fail) throw new InvalidOperationException("potion sound failed");
            }
            public void Clear() => Clears++;
        }

        private sealed class Feedback : ICueHandler<GASAttributeChangedEvent>
        {
            public int Actor, Clears, Played;
            public CueBinding<SoundCue> Channel;
            public AudioClip Clip;
            public void Present(GASAttributeChangedEvent cue)
            {
                if (cue.CarrierId != Actor || cue.AttrSetCode != Stats || cue.AttrCode != Health ||
                    cue.OldValue >= cue.NewValue) return;
                Played++;
                Channel.Present(new SoundCue(Clip));
            }
            public void Clear()
            {
                Clears++;
                Channel.Dispose();
            }
        }

        [TestCase("disabled")]
        [TestCase("default")]
        [TestCase("replace")]
        [TestCase("throw")]
        public void ReplacementAndPlaybackFailureLeaveOneReceipt(string mode)
        {
            var root = new GameObject("Potion");
            var clip = AudioClip.Create("Heal", 1000, 1, 22050, false);
            var next = new Voice { Fail = mode == "throw" };
            var old = new Voice();
            var view = root.AddComponent<PresentationView>();
            var feedback = new Feedback { Channel = view.Sound, Clip = clip };
            try
            {
                using (var session = new Session(replace: mode == "replace"))
                {
                    feedback.Actor = session.Actor;
                    if (mode != "disabled")
                    {
                        session.Battle.AttributeCue.Bind(feedback);
                        if (mode == "default") view.Sound.Bind(new SoundHandler(root));
                        else
                        {
                            view.Sound.Bind(old);
                            view.Sound.Bind(next);
                            Assert.AreEqual(1, old.Clears);
                        }
                    }
                    if (next.Fail) LogAssert.Expect(LogType.Error, new Regex("Error handling cue .*potion sound failed"));
                    session.Drink(45);
                    Assert.AreEqual(mode == "disabled" ? 0 : 1, feedback.Played);
                    Assert.AreEqual(mode == "default" ? 1 : 0, root.GetComponents<AudioSource>().Length);
                    Assert.AreEqual(0, old.Plays);
                    Assert.AreEqual(mode == "replace" || mode == "throw" ? 1 : 0, next.Plays);
                }
                Assert.AreEqual(mode == "disabled" ? 0 : 1, feedback.Clears);
                Assert.AreEqual(mode == "replace" || mode == "throw" ? 1 : 0, next.Clears);
                Assert.IsEmpty(root.GetComponents<AudioSource>());
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(clip);
            }
        }

        private sealed class Recipe
        {
            public int Amount;
            public string Source;
        }

        private sealed class RecipeBook : Architecture
        {
            public override string ArchitectureType => "PotionRecipe";
            private readonly TableModel _tables = new();
            private const string Table = "tbpotion";
            private string _registering;
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(_tables);
            }

            public Recipe Read(bool patch)
            {
                Initialize();
                var binding = DataPackRowBinding.Create(new[]
                {
                    new DataPackColumn("ID", DataPackColumnType.String),
                    new DataPackColumn("is_void", DataPackColumnType.Boolean),
                    new DataPackColumn("heal", DataPackColumnType.Int32)
                }, (JSONNode row) => new Recipe { Amount = row["heal"].AsInt, Source = _registering });
                Register("core", 0, 5, binding);
                if (patch) Register("mod.balance", 10, 8, null);
                Assert.IsTrue(_tables.TryGetTable<Recipe>(Table, out var reader));
                Assert.IsTrue(reader.TryGet(Item, out var recipe));
                return recipe;

                void Register(string pack, int priority, int amount, DataPackRowBinding schema)
                {
                    _registering = pack;
                    var id = new DataPackId(pack);
                    var rows = new JSONArray();
                    rows.Add(new JSONObject { ["ID"] = Item, ["is_void"] = false, ["heal"] = amount });
                    var source = new MemoryDataPackSource();
                    source.SetTable(id, Table, rows);
                    var result = _tables.RegisterDataPack(new DataPackEntry(id, priority,
                        new DataPackTableDeclaration(Table, schema)), source);
                    Assert.IsTrue(result.Accepted);
                    Assert.IsNull(result.Tables[0].Diagnostic);
                }
            }
        }

        [Test]
        public void RecipeChangesOnlyNewSessions()
        {
            using var first = new RecipeBook();
            var baseline = first.Read(false);
            Assert.AreEqual(("core", 5), (baseline.Source, baseline.Amount));
            using var original = new Session(baseline.Amount);
            using (var second = new RecipeBook())
            {
                var patch = second.Read(true);
                Assert.AreEqual(("mod.balance", 8), (patch.Source, patch.Amount));
                using var modified = new Session(patch.Amount);
                modified.Drink(48);
                original.Check(2, 40);
            }
            original.Drink(45);
            using var third = new RecipeBook();
            var restored = third.Read(false);
            Assert.AreEqual(("core", 5), (restored.Source, restored.Amount));
            using var fresh = new Session(restored.Amount);
            fresh.Drink(45);
        }
    }
}
