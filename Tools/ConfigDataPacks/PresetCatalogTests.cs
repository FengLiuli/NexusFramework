using System;
using System.Collections.Generic;
using System.Linq;
using Luban.SimpleJSON;
using NexusFramework.DataCarrier;
using NUnit.Framework;
using Auto = configdemo.ConfigPresetRegistration;
using Row = configdemo.DemoItemRow;

namespace NexusFramework.Config.Tests
{
    public sealed class PresetCatalogTests
    {
        private const string Items = "tbconfigdemoprobe";
        private const string Tonic = "core:item.tonic";
        private static readonly PresetKey Key = new(Items, Tonic);
        private ConfigTestArchitecture host;
        private TableModel tables;
        private BaseCarrierService carriers;
        private ITagService tags;

        [Serializable] public sealed class Stats : DataTrait { public int Maximum; }
        [Serializable] public sealed class Flavor : DataTrait { public string Text; }
        [Serializable] public sealed class Life : DataTrait
        {
            public NumericData Limit, Current;
            public List<int> Runes;
            public string Table, RowKey;
        }

        [SetUp]
        public void Start()
        {
            host = new ConfigTestArchitecture(new ResourcesDataPackSource());
            host.Initialize();
            tables = host.GetModel<TableModel>();
            carriers = (BaseCarrierService)host.GetService<ICarrierService>();
            tags = host.GetService<ITagService>();
        }

        [TearDown] public void Stop() => host.Dispose();

        private PresetCatalog Build()
        {
            var builder = new PresetBuilder();
            Auto.Map(tables, builder);
            builder.Map(Items, tables.GetTable<Row>(Items), r => r.ID,
                r => new Stats { Maximum = r.StackLimit * 4 + 4 });
            return builder.Build(carriers, MissingPresetPolicy.RejectCatalog);
        }

        private IEnumerable<IDataTrait> Initialize(int preset)
        {
            var stats = carriers.GetTrait<Stats>(preset);
            var row = carriers.GetTrait<Auto.DemoItemRowPreset>(preset);
            yield return new Life
            {
                Limit = new NumericData(stats.Maximum), Current = new NumericData(stats.Maximum),
                Runes = new List<int> { 5 }, Table = Items, RowKey = row.ID
            };
        }

        [Test]
        public void LiveReaderChangesButPublishedCatalogAndInstancesRemainIndependent()
        {
            var initial = configdemo.ConfigPackRegistration.Register(tables);
            Assert.That(initial.Tables.Single().Status, Is.EqualTo(DataPackTableStatus.Created));
            var reader = tables.GetTable<Row>(Items);
            using var first = Build();
            var overlay = tables.RegisterDataPack(new DataPackEntry(new DataPackId("com.nexus.resources"),
                10, new DataPackTableDeclaration(Items)));
            Assert.That(overlay.Tables.Single().Status, Is.EqualTo(DataPackTableStatus.Merged));
            using var current = Build();
            Assert.That(first.Read<Auto.DemoItemRowPreset>(Key).StackLimit, Is.EqualTo(12));
            Assert.That(reader.Get(Tonic).StackLimit, Is.EqualTo(24));
            Assert.That(current.Read<Auto.DemoItemRowPreset>(Key).StackLimit, Is.EqualTo(24));
            Assert.That(current.Read<Stats>(Key).Maximum, Is.EqualTo(100));
            Assert.That(current.Count, Is.EqualTo(3));
            Assert.That(current.TryCreate(Key, "game:actor", Initialize, out int a));
            Assert.That(current.TryCreate(Key, "game:actor", Initialize, out int b));
            var copy = carriers.GetTrait<Life>(a);
            copy.Runes.Clear();
            Assert.That(carriers.ModifyValue(a, typeof(Life), nameof(Life.Current),
                new[] { new CarrierModifier(CarrierModifierOperation.BaseSubtract, 30) }));
            var save = carriers.SerializeCarrier(a);
            Assert.That(carriers.DestroyCarrier(a));
            int restored = carriers.DeserializeCarrier(save);
            var injured = carriers.GetTrait<Life>(restored);
            Assert.That(injured.Current.CurrentValue, Is.EqualTo(70));
            Assert.That(injured.Limit.CurrentValue, Is.EqualTo(100));
            Assert.That(injured.Runes, Is.EqualTo(new[] { 5 }));
            Assert.That(current.TryGet(new PresetKey(injured.Table, injured.RowKey), out _));
            Assert.That(current.Read<Stats>(Key).Maximum, Is.EqualTo(100));
            Assert.That(reader.Get(Tonic).StackLimit, Is.EqualTo(24));
            current.Dispose();
            Assert.That(carriers.GetTrait<Life>(b).Current.CurrentValue, Is.EqualTo(100));
            Assert.That(carriers.GetTrait<Life>(b).Runes, Is.EqualTo(new[] { 5 }));
        }

        [Test]
        public void UntaggedDefinitionsAndRemovedTagsDoNotChangeMembership()
        {
            configdemo.ConfigPackRegistration.RegisterAll(tables);
            using var catalog = Build();
            Assert.That(catalog.TryGet(Key, out var preset));
            Assert.That(tags.GetTagCount(preset), Is.Zero);
            Assert.That(catalog.TryGetKey(preset, out var identity) && identity.Equals(Key));
            Assert.That(catalog.TryCreate(Key, "game:actor", Initialize, out int id));
            Assert.That(tags.GetTagCount(id), Is.Zero);
            Assert.That(tags.FindCarriersWithTag("game.test"), Is.Empty);
            Assert.That(tags.AddTag(id, "game.test"));
            Assert.That(tags.FindCarriersWithTag("game.test"), Is.EquivalentTo(new[] { id }));
            Assert.That(tags.RemoveTag(id, "game.test"));
            Assert.That(tags.GetTagCount(id), Is.Zero);
            Assert.That(tags.FindCarriersWithTag("game.test"), Is.Empty);
            Assert.That(carriers.FindCarriersWithTrait<Life>(), Is.EquivalentTo(new[] { id }));
            Assert.That(carriers.GetCarrierCount(carriers.GetTypeId("game:actor")), Is.EqualTo(1));
            Assert.That(catalog.Count, Is.EqualTo(3));
        }

        [Test]
        public void OnlyCompositionCanRejectOrOmitAnUnavailableDependency()
        {
            configdemo.ConfigPackRegistration.RegisterAll(tables);
            using var previous = Build();
            Assert.That(previous.TryCreate(Key, "game:actor", Initialize, out int actor));
            var builder = new PresetBuilder();
            Auto.Map(tables, builder);
            var child = new PresetKey("recipes", "core:tonic");
            builder.Set(child, new Flavor { Text = "recipe" });
            builder.Require(child, Key);
            builder.Require(Key, new PresetKey("effects", "core:missing"));
            int before = carriers.TotalCarrierCount;
            Assert.Throws<InvalidOperationException>(() => builder.Build(carriers, MissingPresetPolicy.RejectCatalog));
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(before));
            using var filtered = builder.Build(carriers, MissingPresetPolicy.OmitDependent);
            Assert.That(filtered.Count, Is.EqualTo(2));
            Assert.That(filtered.TryGet(child, out _), Is.False);
            Assert.That(filtered.TryCreate(Key, "game:actor", _ => throw new Exception("must not map"), out int id), Is.False);
            Assert.That(id, Is.Zero);
            Assert.That(filtered.Read<Stats>(Key), Is.Null);
            Assert.That(previous.TryGet(Key, out _));
            Assert.That(carriers.GetTrait<Life>(actor).Current.CurrentValue, Is.EqualTo(100));
        }

        private static JSONObject Item(string key, int limit, bool remove = false) =>
            new() { ["ID"] = key, ["is_void"] = remove, ["stack_limit"] = limit };

        private static void Register(TableModel model, string pack, string table, int priority, bool declare,
            params JSONObject[] values)
        {
            var rows = new JSONArray();
            foreach (var row in values) rows.Add(row);
            var id = new DataPackId(pack);
            var source = new MemoryDataPackSource();
            source.SetTable(id, table, rows);
            var binding = declare ? DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String),
                new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("stack_limit", DataPackColumnType.Int32)
            }, Row.DeserializeDemoItemRow) : null;
            var registration = model.RegisterDataPack(new DataPackEntry(id, priority,
                new DataPackTableDeclaration(table, binding)), source);
            Assert.That(registration.Accepted);
            Assert.That(registration.Tables.Single().Status, Is.EqualTo(declare ?
                DataPackTableStatus.Created : DataPackTableStatus.Merged));
        }

        [Test]
        public void NewTablesAndTraitsAreComposedUsingFullBusinessKeys()
        {
            Register(tables, "core", Items, 0, true, Item(Tonic, 12));
            Register(tables, "mod.items", Items, 1, false, Item(Tonic, 25), Item("mod.items:apple", 8));
            Register(tables, "mod.extra", "bonus", 2, true, Item("mod.extra:flag", 7));
            var builder = new PresetBuilder();
            Auto.Map(tables, builder);
            builder.Map("bonus", tables.GetTable<Row>("bonus"), r => r.ID, r => new Stats { Maximum = r.StackLimit });
            builder.Set(Key, new Flavor { Text = "core" });
            builder.Set(Key, new Flavor { Text = "mod" });
            var other = new PresetKey("recipes", Tonic);
            builder.Set(other, new Flavor { Text = "recipe" });
            using var catalog = builder.Build(carriers, MissingPresetPolicy.RejectCatalog);
            Assert.That(catalog.Read<Auto.DemoItemRowPreset>(Key).StackLimit, Is.EqualTo(25));
            Assert.That(catalog.Read<Flavor>(Key).Text, Is.EqualTo("mod"));
            Assert.That(catalog.Read<Flavor>(other).Text, Is.EqualTo("recipe"));
            Assert.That(catalog.Read<Stats>(new PresetKey("bonus", "mod.extra:flag")).Maximum, Is.EqualTo(7));
            Assert.That(catalog.Count, Is.EqualTo(4));
            builder.Set(Key, new Flavor { Text = "changed" });
            Assert.That(catalog.Read<Flavor>(Key).Text, Is.EqualTo("mod"));
        }

        [Test]
        public void ReusedNumberNeverSubstitutesForARetiredDefinition()
        {
            Register(tables, "core", Items, 0, true, Item(Tonic, 12));
            using var original = Build();
            Assert.That(original.TryGet(Key, out int old));
            Assert.That(original.TryGetKey(old, out var identity));
            using var newer = new ConfigTestArchitecture(new MemoryDataPackSource());
            newer.Initialize();
            var model = newer.GetModel<TableModel>();
            var store = newer.GetService<ICarrierService>();
            // 输入顺序故意与完整键的发布顺序相反。
            Register(model, "core", Items, 0, true, Item(Tonic, 12), Item("core:item.apple", 2));
            var second = new PresetBuilder();
            Auto.Map(model, second);
            using var shifted = second.Build(store, MissingPresetPolicy.RejectCatalog);
            Assert.That(shifted.TryGetKey(old, out var now) && now.Row == "core:item.apple");
            Assert.That(shifted.TryGet(identity, out int current) && current != old);
            Register(model, "mod.items", Items, 1, false, Item(Tonic, 0, true));
            Assert.That(model.GetTable<Row>(Items).IsVoid(Tonic));
            var third = new PresetBuilder();
            Auto.Map(model, third);
            using var retired = third.Build(store, MissingPresetPolicy.RejectCatalog);
            Assert.That(store.IsCarrierValid(old));
            Assert.That(retired.TryGet(identity, out _), Is.False);
            Assert.That(retired.TryCreate(identity, "game:actor", _ => throw new Exception("retired"), out _), Is.False);
            Assert.That(shifted.TryGet(identity, out _));
        }

        [Test]
        public void InvalidMappingIsRejectedBeforeAnyInstanceIsPublished()
        {
            configdemo.ConfigPackRegistration.RegisterAll(tables);
            using var catalog = Build();
            int before = carriers.TotalCarrierCount;
            Assert.That(catalog.TryCreate(Key, "game:actor", _ => new IDataTrait[] { new Life(), new Life() },
                out int rejected), Is.False);
            Assert.That(rejected, Is.Zero);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(before));
            Assert.That(catalog.TryCreate(Key, "game:actor", Initialize, out var id));
            Assert.That(carriers.GetTrait<Life>(id).Current.CurrentValue, Is.EqualTo(100));
        }
    }
}
