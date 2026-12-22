using System;
using System.Collections.Generic;
using System.Linq;
using Luban.SimpleJSON;
using NexusFramework.Config;
using NexusFramework.DataCarrier;
using NUnit.Framework;

namespace NexusFramework.Inventory.Tests
{
    public sealed class InventoryContainerProbeTests
    {
        private const string ItemType = "inventory.probe.item";
        private const string ContainerType = "inventory.probe.container";
        private const string ItemTable = "tbitem";
        private const string Potion = "core:item.potion";
        private const string AcmePotion = "com.acme:item.potion";
        private const string Sword = "core:item.sword";
        private const string Retired = "core:item.retired";

        private ProbeArchitecture mArchitecture;
        private ICarrierService mCarriers;
        private ITableReader<DefinitionRow> mDefinitions;
        private CarrierGroupIndex<int> mContents;
        private CarrierGroupIndex<string> mByDefinition;
        private CarrierIndex<(int Container, int Slot)> mSlots;

        [SetUp]
        public void SetUp()
        {
            mArchitecture = new ProbeArchitecture();
            mArchitecture.Initialize();
            mCarriers = mArchitecture.GetService<ICarrierService>();
            mCarriers.RegisterType(ItemType);
            mCarriers.RegisterType(ContainerType);
            mCarriers.RegisterIndex(mContents = new CarrierGroupIndex<int>("item.container"));
            mCarriers.RegisterIndex(mByDefinition = new CarrierGroupIndex<string>("item.definition"));
            mCarriers.RegisterIndex(mSlots = new CarrierIndex<(int, int)>("item.slot"));

            var binding = DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String),
                new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("max_stack", DataPackColumnType.Int32),
                new DataPackColumn("category", DataPackColumnType.String)
            }, DefinitionRow.Deserialize);
            var coreRows = new JSONArray();
            coreRows.Add(Row(Potion, 5, "consumable"));
            coreRows.Add(Row(Sword, 1, "weapon"));
            coreRows.Add(Row(Retired, 1, "weapon", true));
            RegisterPack("core", 0, binding, coreRows, DataPackTableStatus.Created);
            var acmeRows = new JSONArray();
            acmeRows.Add(Row(AcmePotion, 9, "consumable"));
            RegisterPack("com.acme", 1, null, acmeRows, DataPackTableStatus.Merged);
            Assert.That(mArchitecture.GetModel<TableModel>().TryGetTable(ItemTable, out mDefinitions), Is.True);
        }

        [TearDown]
        public void TearDown() => mArchitecture.Dispose();

        [Test]
        public void BagUsesRealTraitsAndFullDefinitionKeysWithoutSlotEntries()
        {
            var bag = CreateContainer(2);
            var potion = CreateItem(Potion, 3, bag);
            var acme = CreateItem(AcmePotion, 2, bag);

            Assert.That(mCarriers.GetTypeName(mCarriers.GetCarrierTypeId(bag)), Is.EqualTo(ContainerType));
            Assert.That(mCarriers.GetTypeName(mCarriers.GetCarrierTypeId(potion)), Is.EqualTo(ItemType));
            Assert.That(mCarriers.GetAllTraits(potion).Count(), Is.EqualTo(1));
            Assert.That(Item(potion).DefinitionKey, Is.EqualTo(Potion));
            Assert.That(Item(potion).Count, Is.EqualTo(3));
            Assert.That(mDefinitions.Get(Potion).MaxStack, Is.EqualTo(5));
            Assert.That(mDefinitions.Get(AcmePotion).MaxStack, Is.EqualTo(9));
            Assert.That(mDefinitions.TryGet("core:item.missing", out _), Is.False);
            Assert.That(mDefinitions.IsVoid(Retired), Is.True);
            Assert.That(mDefinitions.TryGet(Retired, out _), Is.False);
            Assert.That(mByDefinition.Get(Potion), Is.EquivalentTo(new[] { potion }));
            Assert.That(mByDefinition.Get(AcmePotion), Is.EquivalentTo(new[] { acme }));
            Assert.That(mContents.Get(bag), Is.EquivalentTo(new[] { potion, acme }));
            Assert.That(Location(potion), Is.EqualTo((bag, -1)));
            Assert.That(Location(acme), Is.EqualTo((bag, -1)));
            Assert.That(mSlots.EntryCount, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SwapPreflightsBothDestinationsBeforeChangingEitherSide(bool allowPotion)
        {
            var bag = CreateContainer(1);
            var rack = CreateContainer(1, allowPotion ? "consumable" : "weapon");
            // 成功例用两个同类栈；失败例中武器进包合法，药水进武器槽不合法。
            var left = CreateItem(allowPotion ? AcmePotion : Sword, allowPotion ? 2 : 1, rack, 0);
            var right = CreateItem(Potion, 3, bag);
            var notifications = 0;
            var slotRemovals = 0;
            mSlots.OnBindingRemoved += (_, _) => slotRemovals++;
            ((int, int), (int, int)) publishedLocations = default;
            var subscription = mArchitecture.RegisterEvent<Swapped>(_ =>
            {
                notifications++;
                publishedLocations = (Location(left), Location(right));
            });
            try
            {
                Assert.That(TrySwap(left, right, out var preflight), Is.EqualTo(allowPotion));
                Assert.That(preflight, Is.EqualTo((true, (bool?)allowPotion)));
                Assert.That(slotRemovals, Is.EqualTo(allowPotion ? 1 : 0));
                var expectedLeft = allowPotion ? (bag, -1) : (rack, 0);
                var expectedRight = allowPotion ? (rack, 0) : (bag, -1);
                Assert.That(Location(left), Is.EqualTo(expectedLeft));
                Assert.That(Location(right), Is.EqualTo(expectedRight));
                Assert.That(mContents.Get(bag), Is.EquivalentTo(new[] { allowPotion ? left : right }));
                Assert.That(mContents.Get(rack), Is.EquivalentTo(new[] { allowPotion ? right : left }));
                Assert.That(mSlots.TryGetCarrier((rack, 0)), Is.EqualTo(allowPotion ? right : left));
                Assert.That(mSlots.TryGetCarrier((bag, -1)), Is.Zero);
                Assert.That(mSlots.EntryCount, Is.EqualTo(1));
                Assert.That(Item(left).Count, Is.EqualTo(allowPotion ? 2 : 1));
                Assert.That(Item(right).Count, Is.EqualTo(3));
                Assert.That(mByDefinition.Get(allowPotion ? AcmePotion : Sword), Is.EquivalentTo(new[] { left }));
                Assert.That(mByDefinition.Get(Potion), Is.EquivalentTo(new[] { right }));
                Assert.That(notifications, Is.EqualTo(allowPotion ? 1 : 0));
                if (allowPotion) Assert.That(publishedLocations, Is.EqualTo((expectedLeft, expectedRight)));
            }
            finally
            {
                subscription.UnRegister();
            }
        }

        [Test]
        public void DestroyRejectsNonemptyThenClearsOwnedItemsAndAllIndexDirections()
        {
            var rack = CreateContainer(2, "weapon");
            var first = CreateItem(Sword, 1, rack, 0);
            var second = CreateItem(Sword, 1, rack, 1);
            var bag = CreateContainer(1);
            var unrelated = CreateItem(Sword, 1, bag);

            Assert.That(TryDestroyContainer(rack, false), Is.False);
            Assert.That(mCarriers.IsCarrierValid(rack), Is.True);
            Assert.That(mContents.Get(rack), Is.EquivalentTo(new[] { first, second }));
            Assert.That(mByDefinition.Get(Sword), Is.EquivalentTo(new[] { first, second, unrelated }));
            Assert.That(Location(first), Is.EqualTo((rack, 0)));
            Assert.That(Location(second), Is.EqualTo((rack, 1)));

            var destroyed = new List<(int Id, bool RackAlive, int SlotEntries)>();
            var subscription = mArchitecture.RegisterEvent<CarrierDestroyedEvent>(e =>
                destroyed.Add((e.Carrier, mCarriers.IsCarrierValid(rack), mSlots.EntryCount)));
            try
            {
                Assert.That(TryDestroyContainer(rack, true), Is.True);
                Assert.That(destroyed.Take(2), Is.EquivalentTo(new[] { (first, true, 0), (second, true, 0) }));
                Assert.That(destroyed.Count, Is.EqualTo(3));
                Assert.That(destroyed[2], Is.EqualTo((rack, false, 0)));
            }
            finally
            {
                subscription.UnRegister();
            }
            Assert.That(mCarriers.IsCarrierValid(rack), Is.False);
            foreach (var item in new[] { first, second })
            {
                Assert.That(mCarriers.IsCarrierValid(item), Is.False);
                Assert.That(mCarriers.HasTrait<ItemTrait>(item), Is.False);
                Assert.That(mContents.KeysOf(item), Is.Empty);
                Assert.That(mByDefinition.KeysOf(item), Is.Empty);
                Assert.That(mSlots.TryGet(item, out _), Is.False);
            }
            Assert.That(mContents.Get(rack), Is.Empty);
            Assert.That(mSlots.TryGetCarrier((rack, 0)), Is.Zero);
            Assert.That(mSlots.TryGetCarrier((rack, 1)), Is.Zero);
            Assert.That(mSlots.EntryCount, Is.Zero);
            Assert.That(mByDefinition.Get(Sword), Is.EquivalentTo(new[] { unrelated }));
            Assert.That(mCarriers.IsCarrierValid(unrelated), Is.True);
            Assert.That(Location(unrelated), Is.EqualTo((bag, -1)));
        }

        [Test]
        public void BypassingContainerOperationClearsIntGroupButNotEmbeddedSlotKey()
        {
            var rack = CreateContainer(1, "weapon");
            var sword = CreateItem(Sword, 1, rack, 0);

            Assert.That(mCarriers.DestroyCarrier(rack), Is.True);
            Assert.That(mCarriers.IsCarrierValid(sword), Is.True);
            Assert.That(mContents.Get(rack), Is.Empty);
            Assert.That(mContents.KeysOf(sword), Is.Empty);
            Assert.That(mSlots.TryGetCarrier((rack, 0)), Is.EqualTo(sword));
            Assert.That(mCarriers.DestroyCarrier(sword), Is.True);
            Assert.That(mSlots.TryGetCarrier((rack, 0)), Is.Zero);
            Assert.That(mByDefinition.Get(Sword), Is.Empty);
        }

        #region 容器用例操作（不是公开 API）

        private bool TrySwap(int left, int right, out (bool Left, bool? Right) preflight)
        {
            var leftLocation = Location(left);
            var rightLocation = Location(right);
            // 先验武器进包，再验另一方向。两边均通过才解绑，避免双射写入驱逐占槽者。
            preflight = (Accepts(left, rightLocation), null);
            if (!preflight.Left) return false;
            preflight.Right = Accepts(right, leftLocation);
            if (preflight.Right != true) return false;
            Detach(left, leftLocation);
            Detach(right, rightLocation);
            Attach(left, rightLocation);
            Attach(right, leftLocation);
            mArchitecture.SendEvent(new Swapped());
            return true;
        }

        private bool Accepts(int item, (int Container, int Slot) destination)
        {
            var container = mCarriers.GetTrait<ContainerTrait>(destination.Container);
            return mDefinitions.TryGet(Item(item).DefinitionKey, out var row) &&
                   Item(item).Count > 0 && Item(item).Count <= row.MaxStack &&
                   (destination.Slot < 0 || row.Category == container.SlotCategory);
        }

        private bool TryDestroyContainer(int container, bool discardContents)
        {
            var items = mContents.Get(container);
            if (items.Count != 0 && !discardContents) return false;
            foreach (var item in items)
                if (mSlots.Contains(item)) Assert.That(mSlots.Unbind(item), Is.True);
            foreach (var item in items) Assert.That(mCarriers.DestroyCarrier(item), Is.True);
            return mCarriers.DestroyCarrier(container);
        }

        private (int Container, int Slot) Location(int item) =>
            (mContents.KeysOf(item).Single(), mSlots.TryGet(item, out var location) ? location.Slot : -1);

        private ItemTrait Item(int item) => mCarriers.GetTrait<ItemTrait>(item);

        private void Attach(int item, (int Container, int Slot) location)
        {
            Assert.That(mContents.KeysOf(item), Is.Empty);
            Assert.That(mContents.Add(location.Container, item), Is.True);
            if (location.Slot < 0) return;
            Assert.That(mSlots.TryGetCarrier(location), Is.Zero);
            Assert.That(mSlots.Bind(item, location), Is.True);
        }

        private void Detach(int item, (int Container, int Slot) location)
        {
            if (location.Slot >= 0) Assert.That(mSlots.Unbind(item), Is.True);
            Assert.That(mContents.Remove(location.Container, item), Is.True);
        }

        private int CreateContainer(int capacity, string slotCategory = null)
        {
            var id = mCarriers.CreateCarrier(ContainerType);
            var trait = new ContainerTrait { Capacity = capacity, SlotCategory = slotCategory };
            Assert.That(mCarriers.AddTrait(id, typeof(ContainerTrait), trait.ToJson()), Is.True);
            return id;
        }

        private int CreateItem(string key, int count, int container, int slot = -1)
        {
            var id = mCarriers.CreateCarrier(ItemType);
            var trait = new ItemTrait { DefinitionKey = key, Count = count };
            Assert.That(mCarriers.AddTrait(id, typeof(ItemTrait), trait.ToJson()), Is.True);
            var target = mCarriers.GetTrait<ContainerTrait>(container);
            Assert.That(mContents.Get(container).Count, Is.LessThan(target.Capacity));
            Assert.That(string.IsNullOrEmpty(target.SlotCategory) ? slot == -1 : slot >= 0 && slot < target.Capacity, Is.True);
            Assert.That(Accepts(id, (container, slot)), Is.True);
            Assert.That(mByDefinition.Add(key, id), Is.True);
            Attach(id, (container, slot));
            return id;
        }

        private void RegisterPack(string packId, int priority, DataPackRowBinding binding, JSONArray rows,
            DataPackTableStatus expected)
        {
            var id = new DataPackId(packId);
            var source = new MemoryDataPackSource();
            source.SetTable(id, ItemTable, rows);
            var entry = new DataPackEntry(id, priority, new DataPackTableDeclaration(ItemTable, binding));
            var result = mArchitecture.GetModel<TableModel>().RegisterDataPack(entry, source);
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables.Single().Status, Is.EqualTo(expected));
        }

        private static JSONObject Row(string key, int maxStack, string category, bool isVoid = false) =>
            new() { ["ID"] = key, ["is_void"] = isVoid, ["max_stack"] = maxStack, ["category"] = category };

        #endregion

        private sealed class ProbeArchitecture : Architecture
        {
            public override string ArchitectureType => "InventoryProbe";
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(new TableModel());
            }
        }

        [Serializable]
        public sealed class ItemTrait : DataTrait
        {
            public string DefinitionKey;
            public int Count;
            public bool Bound;
        }

        [Serializable]
        public sealed class ContainerTrait : DataTrait
        {
            public int Capacity;
            public string SlotCategory;
        }

        private sealed class DefinitionRow
        {
            public int MaxStack { get; }
            public string Category { get; }
            private DefinitionRow(int maxStack, string category) => (MaxStack, Category) = (maxStack, category);
            internal static DefinitionRow Deserialize(JSONNode row) => new(row["max_stack"].AsInt, row["category"].Value);
        }

        private readonly struct Swapped { }
    }
}
