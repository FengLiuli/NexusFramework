using System.Collections.Generic;
using System.Linq;
using Luban.SimpleJSON;
using NexusFramework.Config;
using NexusFramework.DataCarrier;
using NUnit.Framework;

namespace NexusFramework.Inventory.Tests
{
    public sealed class InventoryServiceTests
    {
        private const string Potion = "core:item.potion";
        private const string Acme = "com.acme:item.potion";
        private const string Sword = "core:item.sword";
        private Host mHost;
        private IInventoryService mInventory;
        private ICarrierService Carriers => mHost.GetService<ICarrierService>();

        [SetUp]
        public void SetUp() => InitializeHost(false);

        private void InitializeHost(bool reverse, IItemDefinitionProvider provider = null, bool measureTables = false)
        {
            mHost = new Host(provider);
            mHost.Initialize();
            mInventory = mHost.GetService<IInventoryService>();
            if (provider != null) return;
            var model = mHost.GetModel<TableModel>();
            long beforeTables = measureTables ? System.GC.GetTotalMemory(true) : 0;
            var binding = DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String),
                new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("max_stack", DataPackColumnType.Int32),
                new DataPackColumn("category", DataPackColumnType.String)
            }, row => new ItemDefinition(row["max_stack"].AsInt, row["category"].Value,
                maxDurability: row["ID"].Value == Sword || row["ID"].Value == "core:item.charm" ? 100 : 0,
                perUnitAffixes: row["ID"].Value == "core:item.charm",
                useEffect: row["ID"].Value == Potion ? "core:effect.heal" : null,
                equipmentSlots: row["ID"].Value == Sword ? new[] { "core:slot.hand" } : null));
            var core = new JSONArray();
            core.Add(Row(Potion, 5, "consumable"));
            core.Add(Row(Sword, 1, "weapon"));
            core.Add(Row("core:item.charm", 5, "charm"));
            core.Add(Row("core:item.retired", 5, "consumable", true));
            var acme = new JSONArray();
            acme.Add(Row(Acme, 9, "consumable"));
            if (reverse)
            {
                Register(model, "com.acme", 0, acme, binding, DataPackTableStatus.Created);
                Register(model, "core", 1, core, null, DataPackTableStatus.Merged);
                return;
            }
            Register(model, "core", 0, core, binding, DataPackTableStatus.Created);
            Register(model, "com.acme", 1, acme, null, DataPackTableStatus.Merged);
            if (measureTables)
            {
                long afterTables = System.GC.GetTotalMemory(true);
                UnityEngine.Debug.Log($"R013F fixtureTables managedBefore={beforeTables} managedAfter={afterTables}");
            }
        }

        [TearDown]
        public void TearDown() => mHost.Dispose();

        [Test]
        public void AddSplitMergeAndRemoveWriteLiveCoreCounts()
        {
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 3));
            var initial = Success(mInventory.Add(bag, Potion, 3, true));
            var events = new List<(InventoryChange Change, int[] Counts)>();
            mHost.RegisterEvent<InventoryChanged>(e => events.Add((e.Change,
                mInventory.GetItems(bag).Select(CoreCount).OrderBy(count => count).ToArray())));

            Assert.That(Success(mInventory.Add(bag, Potion, 4, true)), Is.EqualTo(initial));
            var other = mInventory.GetItems(bag).Single(id => id != initial);
            Assert.That(CoreCount(initial), Is.EqualTo(5));
            Assert.That(CoreCount(other), Is.EqualTo(2));
            Assert.That(events.Single().Change, Is.EqualTo(InventoryChange.Added));
            Assert.That(events.Single().Counts, Is.EqualTo(new[] { 2, 5 }));

            var split = Success(mInventory.Split(initial, 2, bag));
            Assert.That(CoreCount(initial), Is.EqualTo(3));
            Assert.That(CoreCount(split), Is.EqualTo(2));
            Assert.That(mInventory.TryGetItem(split, out var view), Is.True);
            Assert.That((view.DefinitionKey, view.Bound), Is.EqualTo((Potion, true)));
            Assert.That(mInventory.GetByDefinition(Potion), Is.EquivalentTo(new[] { initial, other, split }));

            Success(mInventory.Merge(split, other, 1));
            Assert.That(CoreCount(split), Is.EqualTo(1));
            Assert.That(CoreCount(other), Is.EqualTo(3));
            Success(mInventory.Merge(split, other, 1));
            Assert.That(CoreCount(other), Is.EqualTo(4));
            Assert.That(Carriers.IsCarrierValid(split), Is.False);
            Success(mInventory.Remove(initial, 1));
            Assert.That(CoreCount(initial), Is.EqualTo(2));
            Success(mInventory.Remove(initial, 2));
            Assert.That(Carriers.IsCarrierValid(initial), Is.False);
            Assert.That(mInventory.TryGetLocation(initial, out _), Is.False);
            Assert.That(mInventory.GetByDefinition(Potion), Is.EquivalentTo(new[] { other }));
            Assert.That(events.Select(e => e.Change), Is.EqualTo(new[] { InventoryChange.Added, InventoryChange.Split,
                InventoryChange.Merged, InventoryChange.Merged, InventoryChange.Removed, InventoryChange.Removed }));
        }

        [Test]
        public void RejectedCapacityAndDefinitionLeaveExistingStackAndIndexesUntouched()
        {
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 1));
            var incoming = Success(mInventory.CreateContainer(ContainerMode.Unordered, 3));
            var initial = Success(mInventory.Add(bag, Potion, 3));
            var acme = Success(mInventory.Add(incoming, Acme, 7));
            var sword = Success(mInventory.Add(incoming, Sword, 1));
            var bound = Success(mInventory.Add(incoming, Potion, 1, true));
            var events = 0;
            mHost.RegisterEvent<InventoryChanged>(_ => events++);
            var carriers = Carriers.TotalCarrierCount;

            Reject(mInventory.Add(bag, Potion, 4), InventoryError.CapacityExceeded);
            Reject(mInventory.Split(initial, 1, bag), InventoryError.CapacityExceeded);
            Reject(mInventory.Split(sword, 1, bag), InventoryError.InvalidQuantity);
            Reject(mInventory.Move(acme, bag), InventoryError.CapacityExceeded);
            Reject(mInventory.Merge(bound, initial, 1), InventoryError.IncompatibleStack);
            Reject(mInventory.Add(bag, "core:item.retired", 1), InventoryError.MissingDefinition);
            Reject(mInventory.Add(bag, "core:item.missing", 1), InventoryError.MissingDefinition);
            Reject(mInventory.Add(bag, "item.potion", 1), InventoryError.MissingDefinition);
            Reject(mInventory.Add(bag, Potion, 0), InventoryError.InvalidQuantity);
            Assert.That(Carriers.TotalCarrierCount, Is.EqualTo(carriers));
            Assert.That(CoreCount(initial), Is.EqualTo(3));
            Assert.That(CoreCount(acme), Is.EqualTo(7));
            Assert.That(CoreCount(sword), Is.EqualTo(1));
            Assert.That(mInventory.GetByDefinition(Potion), Is.EquivalentTo(new[] { initial, bound }));
            Assert.That(mInventory.GetByDefinition(Acme), Is.EquivalentTo(new[] { acme }));
            Assert.That(mInventory.GetItems(bag), Is.EquivalentTo(new[] { initial }));
            Assert.That(mInventory.GetItems(incoming), Is.EquivalentTo(new[] { acme, sword, bound }));
            Assert.That(Location(initial), Is.EqualTo((bag, -1)));
            Assert.That(Location(acme), Is.EqualTo((incoming, -1)));
            Assert.That(events, Is.Zero);
        }

        [Test]
        public void SwapValidatesBothDirectionsAndPublishesOnlyFinalLocations()
        {
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 2, "bag"));
            var rack = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 2, "weapon"));
            var weapon = Success(mInventory.Add(rack, Sword, 1, slot: 0));
            var potion = Success(mInventory.Add(bag, Potion, 3));
            var alternate = Success(mInventory.Add(bag, Sword, 1));
            var slotIndex = (CarrierIndex<(int, int)>)Carriers.GetIndex("item.slot");
            var detachments = 0;
            slotIndex.OnBindingRemoved += (_, _) => detachments++;
            var events = new List<(InventoryChange Change, (int, int) Weapon, (int, int) Alternate)>();
            var reentry = InventoryError.None;
            mHost.RegisterEvent<InventoryChanged>(e =>
            {
                events.Add((e.Change, Location(weapon), Location(alternate)));
                reentry = mInventory.DestroyItem(weapon).Error;
            });
            Reject(mInventory.Move(alternate, rack, 0), InventoryError.SlotOccupied);
            mHost.PlacementChecks.Clear();
            Reject(mInventory.Swap(weapon, potion), InventoryError.RuleRejected);
            Assert.That(mHost.PlacementChecks, Is.EqualTo(new[] { ("bag", Sword), ("weapon", Potion) }));
            Assert.That(detachments, Is.Zero);
            Assert.That(events, Is.Empty);
            Assert.That(mInventory.GetSlotItem(rack, 0), Is.EqualTo(weapon));
            Assert.That(mInventory.GetItems(bag), Is.EquivalentTo(new[] { potion, alternate }));
            Assert.That(mInventory.GetItems(rack), Is.EquivalentTo(new[] { weapon }));
            Assert.That(mInventory.GetByDefinition(Sword), Is.EquivalentTo(new[] { weapon, alternate }));
            Assert.That(mInventory.GetByDefinition(Potion), Is.EquivalentTo(new[] { potion }));
            Assert.That(CoreCount(weapon), Is.EqualTo(1));
            Assert.That(CoreCount(potion), Is.EqualTo(3));

            Success(mInventory.Swap(weapon, alternate));
            Assert.That(events.Single(), Is.EqualTo((InventoryChange.Swapped, (bag, -1), (rack, 0))));
            Assert.That(mInventory.GetSlotItem(rack, 0), Is.EqualTo(alternate));
            Assert.That(detachments, Is.EqualTo(1));
            Assert.That(reentry, Is.EqualTo(InventoryError.Busy));
            Success(mInventory.Move(alternate, rack, 1));
            Assert.That(mInventory.GetSlotItem(rack, 0), Is.Zero);
            Assert.That(mInventory.GetSlotItem(rack, 1), Is.EqualTo(alternate));
        }

        [Test]
        public void NonemptyRejectAndExplicitDestroyClearSlotsBeforeCoreNotifications()
        {
            var rack = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 2));
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 1));
            var first = Success(mInventory.Add(rack, Sword, 1, slot: 0));
            var second = Success(mInventory.Add(rack, Potion, 3, slot: 1));
            var unrelated = Success(mInventory.Add(bag, Sword, 1));
            var deaths = new List<(int Id, bool RackAlive, int Slot0, int Slot1)>();
            var events = new List<int>();
            mHost.RegisterEvent<CarrierDestroyedEvent>(e => deaths.Add((e.Carrier, Carriers.IsCarrierValid(rack),
                mInventory.GetSlotItem(rack, 0), mInventory.GetSlotItem(rack, 1))));
            mHost.RegisterEvent<InventoryChanged>(_ => events.Add(deaths.Count));
            Reject(mInventory.DestroyContainer(rack), InventoryError.ContainerNotEmpty);
            Assert.That(events, Is.Empty);
            Assert.That(deaths, Is.Empty);
            Assert.That(mInventory.GetSlotItem(rack, 0), Is.EqualTo(first));
            Assert.That(mInventory.GetSlotItem(rack, 1), Is.EqualTo(second));

            Success(mInventory.DestroyContainer(rack, discardContents: true));
            Assert.That(deaths.Take(2), Is.EquivalentTo(new[] { (first, true, 0, 0), (second, true, 0, 0) }));
            Assert.That(deaths.Last(), Is.EqualTo((rack, false, 0, 0)));
            Assert.That(events, Is.EqualTo(new[] { 3 }));
            Assert.That(mInventory.GetItems(rack), Is.Empty);
            Assert.That(mInventory.GetByDefinition(Sword), Is.EquivalentTo(new[] { unrelated }));
            Assert.That(mInventory.GetByDefinition(Potion), Is.Empty);
            Assert.That(mInventory.TryGetLocation(first, out _), Is.False);
            Assert.That(mInventory.TryGetLocation(second, out _), Is.False);
            Assert.That(mInventory.TryGetItem(second, out _), Is.False);
            Assert.That(Location(unrelated), Is.EqualTo((bag, -1)));
        }

        [Test]
        public void AcceptedContainerDestroyCompletesWhenFirstCoreNotificationRequestsShutdown()
        {
            var rack = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 2));
            var first = Success(mInventory.Add(rack, Sword, 1, slot: 0));
            var second = Success(mInventory.Add(rack, Potion, 1, slot: 1));
            var carriers = Carriers;
            var deaths = new List<int>();
            var successEvents = 0;
            mHost.RegisterEvent<CarrierDestroyedEvent>(e =>
            {
                deaths.Add(e.Carrier);
                if (deaths.Count == 1) mHost.RequestShutdown();
            });
            mHost.RegisterEvent<InventoryChanged>(_ =>
            {
                if (!carriers.IsCarrierValid(first) && !carriers.IsCarrierValid(second) && !carriers.IsCarrierValid(rack))
                    successEvents++;
            });

            Success(mInventory.DestroyContainer(rack, discardContents: true));
            Assert.That(deaths.Take(2), Is.EquivalentTo(new[] { first, second }));
            Assert.That(deaths.Last(), Is.EqualTo(rack));
            Assert.That(successEvents, Is.EqualTo(1));
            Assert.That(mHost.State, Is.EqualTo(ArchitectureState.Shutdown));
        }

        [Test]
        public void SnapshotPreservesSeparateStacksAcrossReversedPackOrder()
        {
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 4, "bag"));
            var first = Success(mInventory.Add(bag, Potion, 5, true));
            Success(mInventory.Split(first, 2, bag));
            Success(mInventory.Add(bag, Acme, 7));
            Success(mInventory.Add(bag, Sword, 1));
            Success(mInventory.Serialize(bag, out var payload));
            Success(mInventory.DestroyContainer(bag, true));
            Assert.That(Carriers.TotalCarrierCount, Is.Zero);
            mHost.Dispose();
            InitializeHost(true);
            Success(mInventory.Deserialize(payload, out var snapshot));
            Assert.That(snapshot.Slots, Is.Empty);
            Assert.That(snapshot.Rule, Is.EqualTo("bag"));
            Assert.That(Carriers.TotalCarrierCount, Is.Zero);
            var restored = Success(mInventory.Restore(snapshot));
            var members = mInventory.GetItems(restored);
            Assert.That(members.Count, Is.EqualTo(4));
            foreach (var id in members)
            {
                Assert.That(Location(id), Is.EqualTo((restored, -1)));
                Assert.That(mInventory.TryGetItem(id, out var view), Is.True);
                Assert.That(view.Bound, Is.EqualTo(view.DefinitionKey == Potion));
            }
            Assert.That(mInventory.GetByDefinition(Potion).Select(CoreCount), Is.EquivalentTo(new[] { 2, 3 }));
            Assert.That(CoreCount(mInventory.GetByDefinition(Acme).Single()), Is.EqualTo(7));
            Assert.That(CoreCount(mInventory.GetByDefinition(Sword).Single()), Is.EqualTo(1));
            Reject(mInventory.Add(restored, Sword, 1), InventoryError.CapacityExceeded);
        }

        [Test]
        public void RestorePublishesSparseSlotsOnceAndKeepsRules()
        {
            var rack = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 4, "weapon"));
            Success(mInventory.Add(rack, Sword, 1, true, 3));
            Success(mInventory.Add(rack, Sword, 1, false, 1));
            Success(mInventory.Serialize(rack, out var payload));
            Success(mInventory.DestroyContainer(rack, true));
            Success(mInventory.Deserialize(payload, out var snapshot));
            Assert.That(snapshot.Slots[0], Is.EqualTo(-1));
            Assert.That(snapshot.Items[snapshot.Slots[3]].Bound, Is.True);
            var events = new List<(InventoryChange, int, int, int)>();
            mHost.RegisterEvent<InventoryChanged>(e => events.Add((e.Change, e.Handle, e.Quantity, mInventory.GetItems(e.Handle).Count)));
            var restored = Success(mInventory.Restore(snapshot));
            Assert.That(events.Single(), Is.EqualTo((InventoryChange.ContainerRestored, restored, 2, 2)));
            Assert.That(mInventory.GetSlotItem(restored, 0), Is.Zero);
            Assert.That(mInventory.GetSlotItem(restored, 2), Is.Zero);
            foreach (var slot in new[] { 1, 3 })
            {
                var id = mInventory.GetSlotItem(restored, slot);
                Assert.That(Location(id), Is.EqualTo((restored, slot)));
                Assert.That(mInventory.TryGetItem(id, out var view), Is.True);
                Assert.That(view.Bound, Is.EqualTo(slot == 3));
            }
            Reject(mInventory.Add(restored, Potion, 1, slot: 2), InventoryError.RuleRejected);
        }

        [Test]
        public void CorruptSnapshotsFailBeforeAnyCarrierOrIndexWrite()
        {
            var rack = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 2));
            var existing = Success(mInventory.Add(rack, Potion, 3, true, 1));
            var events = 0;
            mHost.RegisterEvent<InventoryChanged>(_ => events++);
            mHost.RegisterEvent<CarrierDestroyedEvent>(_ => events++);
            var total = Carriers.TotalCarrierCount;
            void Check(System.Action<ContainerSnapshot> corrupt, InventoryError error, string path)
            {
                var snapshot = new ContainerSnapshot
                {
                    SchemaVersion = 1, Capacity = 2, Mode = ContainerMode.FixedSlots, Slots = new[] { 1, 0 },
                    Items = new[] { new ItemRecord { DefinitionKey = Sword, Count = 1 },
                        new ItemRecord { DefinitionKey = Potion, Count = 3 } }
                };
                corrupt(snapshot);
                var result = mInventory.Restore(snapshot);
                Reject(result, error);
                Assert.That(result.ErrorPath, Is.EqualTo(path));
                Assert.That(Carriers.TotalCarrierCount, Is.EqualTo(total));
                Assert.That(mInventory.GetItems(rack), Is.EquivalentTo(new[] { existing }));
                Assert.That(mInventory.GetByDefinition(Potion), Is.EquivalentTo(new[] { existing }));
                Assert.That(mInventory.GetByDefinition(Sword), Is.Empty);
                Assert.That(mInventory.GetSlotItem(rack, 1), Is.EqualTo(existing));
                Assert.That(Location(existing), Is.EqualTo((rack, 1)));
                Assert.That(CoreCount(existing), Is.EqualTo(3));
                Assert.That(events, Is.Zero);
            }
            Reject(mInventory.Restore(null), InventoryError.InvalidSnapshot);
            Check(s => s.SchemaVersion = 999, InventoryError.UnsupportedVersion, "SchemaVersion");
            Check(s => s.Mode = (ContainerMode)99, InventoryError.InvalidContainer, "Mode");
            Check(s => s.Capacity = 1, InventoryError.CapacityExceeded, "Capacity");
            Check(s => s.Items = null, InventoryError.InvalidSnapshot, "Items");
            Check(s => s.Slots = null, InventoryError.InvalidSlot, "Slots");
            Check(s => s.Slots = new[] { 0 }, InventoryError.InvalidSlot, "Slots");
            Check(s => s.Mode = ContainerMode.Unordered, InventoryError.InvalidSlot, "Slots");
            Check(s => s.Slots[1] = 1, InventoryError.InvalidSlot, "Slots[1]");
            Check(s => s.Slots[1] = -2, InventoryError.InvalidSlot, "Slots[1]");
            Check(s => s.Slots[1] = 2, InventoryError.InvalidSlot, "Slots[1]");
            Check(s => s.Slots[1] = -1, InventoryError.InvalidSlot, "Items[0]");
            Check(s => s.Rule = "missing", InventoryError.RuleRejected, "Rule");
            Check(s => s.Rule = "weapon", InventoryError.RuleRejected, "Items[1]");
            foreach (var key in new[] { "potion", "core:item.retired", "core:item.missing" })
                Check(s => s.Items[1].DefinitionKey = key, InventoryError.MissingDefinition, "Items[1].DefinitionKey");
            foreach (var count in new[] { -1, 0, 6 })
                Check(s => s.Items[1].Count = count, InventoryError.InvalidQuantity, "Items[1].Count");
        }

        [Test]
        public void DecodeRejectsMalformedAndLossyPayloadsWithoutPublishing()
        {
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 2));
            Success(mInventory.Add(bag, Potion, 2));
            Success(mInventory.Serialize(bag, out var payload));
            foreach (var bad in new[] { null, "", "{", payload + "junk", payload.Replace(",\"Bound\":false", ""),
                         payload.Replace(Potion, "core:item.absent"), payload.Replace("\"Count\":2", "\"Count\":2.5") })
            {
                Assert.That(mInventory.Deserialize(bad, out var snapshot).Succeeded, Is.False, bad);
                Assert.That(snapshot, Is.Null);
            }
            Assert.That(Carriers.TotalCarrierCount, Is.EqualTo(2));
        }

        [Test]
        public void EquipmentAndUsePublishOnlyCommittedState()
        {
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 4));
            var gear = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 1, "core:gear"));
            var first = Success(mInventory.Add(bag, Sword, 1));
            var other = Success(mInventory.Add(bag, Sword, 1));
            var potion = Success(mInventory.Add(bag, Potion, 3));
            var events = new List<(int, bool, int)>();
            var uses = new List<(string, string, int, int)>();
            mHost.RegisterEvent<EquipmentChanged>(e => events.Add((e.Item, e.Equipped, mInventory.GetSlotItem(e.Container, e.Slot))));
            mHost.RegisterEvent<ItemUsed>(e => uses.Add((e.DefinitionKey, e.EffectKey, e.Quantity,
                mInventory.TryGetItem(e.Item, out var current) ? current.Count : 0)));
            Reject(mInventory.Move(potion, gear, 0), InventoryError.RuleRejected);
            Reject(mInventory.Use(first), InventoryError.NotUsable);
            Reject(mInventory.Use(potion, 4), InventoryError.InvalidQuantity);
            Success(mInventory.Move(first, gear, 0));
            Success(mInventory.Swap(first, other));
            Success(mInventory.Move(other, bag));
            Success(mInventory.Move(first, gear, 0));
            Success(mInventory.DestroyContainer(gear, true));
            Assert.That(events, Is.EqualTo(new[] { (first,true,first), (first,false,other), (other,true,other),
                (other,false,0), (first,true,first), (first,false,0) }));
            Success(mInventory.Use(potion, 2));
            Success(mInventory.Use(potion));
            Assert.That(uses, Is.EqualTo(new[] { (Potion,"core:effect.heal",2,1), (Potion,"core:effect.heal",1,0) }));
            Assert.That(mInventory.TryGetLocation(potion, out _), Is.False);
        }

        [Test]
        public void PerUnitStateRequiresExactOrderedEquality()
        {
            const string charm = "core:item.charm";
            int bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 6));
            var a = new ItemAffix { Key = "core:stat.a", Value = -5 };
            var b = new ItemAffix { Key = "core:stat.b", Value = 3 };
            int Add(int count, int durability, params ItemAffix[] affixes) =>
                Success(mInventory.Add(bag, charm, count, true, durability: durability, affixes: affixes));
            int source = Add(4, 0, a, b);
            int split = Success(mInventory.Split(source, 2, bag));
            Assert.That(mInventory.TryGetItem(split, out var view), Is.True);
            Assert.That(view.Bound && view.Durability == 0 && view.Count == 2, Is.True);
            Assert.That(view.Affixes, Is.EqualTo(new[] { a, b }));
            int worn = Add(1, 1, a, b), reversed = Add(1, 0, b, a);
            a.Value++;
            int different = Add(1, 0, a, b);
            var changes = new List<InventoryChanged>();
            mHost.RegisterEvent<InventoryChanged>(changes.Add);
            foreach (int other in new[] { worn, reversed, different })
            {
                Reject(mInventory.Merge(other, source, 1), InventoryError.IncompatibleStack);
                Assert.That(CoreCount(other), Is.EqualTo(1));
            }
            Assert.That(changes, Is.Empty);
            Success(mInventory.Merge(split, source, 1));
            Assert.That((CoreCount(source), CoreCount(split)), Is.EqualTo((3, 1)));
            Success(mInventory.Merge(split, source, 1));
            Assert.That(mInventory.TryGetItem(split, out _), Is.False);
            Assert.That(mInventory.TryGetItem(source, out var final), Is.True);
            Assert.That((final.Count, final.Affixes[0].Value), Is.EqualTo((4, -5)));
            Assert.That(changes, Has.Count.EqualTo(2));
        }

        [Test]
        public void ReservationGuardsWritesAndRejectsStaleAndDuplicateReceipts()
        {
            int rack = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 2));
            int item = Success(mInventory.Add(rack, Potion, 3, slot: 0));
            int other = Success(mInventory.Add(rack, Potion, 1, slot: 1));
            int bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 1));
            var used = new List<ItemUsed>();
            mHost.RegisterEvent<ItemUsed>(used.Add);
            Reject(mInventory.ReserveUse(item, out _, 4), InventoryError.InvalidQuantity);
            Success(mInventory.ReserveUse(item, out var first));
            Reject(mInventory.ReserveUse(item, out _), InventoryError.Busy);
            Reject(mInventory.Add(rack, Potion, 1, slot: 0), InventoryError.Busy);
            Reject(mInventory.Split(item, 1, bag), InventoryError.Busy);
            Reject(mInventory.Merge(other, item, 1), InventoryError.Busy);
            Reject(mInventory.Merge(item, other, 1), InventoryError.Busy);
            Reject(mInventory.Swap(other, item), InventoryError.Busy);
            Reject(mInventory.Move(item, bag), InventoryError.Busy);
            Reject(mInventory.Remove(item, 1), InventoryError.Busy);
            Reject(mInventory.Use(item), InventoryError.Busy);
            Reject(mInventory.DestroyItem(item), InventoryError.Busy);
            Reject(mInventory.DestroyContainer(rack, true), InventoryError.Busy);
            Reject(mInventory.Serialize(rack, out _), InventoryError.Busy);
            Success(mInventory.ResolveUse(first, false));
            Success(mInventory.ReserveUse(item, out var current, 2));
            Reject(mInventory.ResolveUse(first, true), InventoryError.InvalidItem);
            Assert.That(CoreCount(item), Is.EqualTo(3));
            Assert.That(used, Is.Empty);
            Success(mInventory.ResolveUse(current, true));
            Reject(mInventory.ResolveUse(current, true), InventoryError.InvalidItem);
            Reject(mInventory.ResolveUse(current, false), InventoryError.InvalidItem);
            Assert.That(CoreCount(item), Is.EqualTo(1));
            Assert.That(used.Single().Quantity, Is.EqualTo(2));
            Success(mInventory.Move(item, bag));
            Success(mInventory.ReserveUse(item, out var last));
            Reject(mInventory.Add(bag, Potion, 1), InventoryError.CapacityExceeded);
            Success(mInventory.ResolveUse(last, true));
            Assert.That(mInventory.GetItems(bag), Is.Empty);
            Assert.That(used, Has.Count.EqualTo(2));
        }

        [Test]
        public void DetailsPreserveOrderAndZeroAndRejectLossyOperations()
        {
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 4));
            var gear = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 1, "core:gear"));
            var affixes = new[] { new ItemAffix { Key = "core:stat.a", Value = -5 }, new ItemAffix { Key = "com.acme:stat.b", Value = 9 } };
            var sword = Success(mInventory.Add(bag, Sword, 1, true, durability: 0, affixes: affixes));
            var special = Success(mInventory.Add(bag, Potion, 2, affixes: affixes));
            var ordinary = Success(mInventory.Add(bag, Potion, 1));
            affixes[0].Value = 123;
            Assert.That(CoreCount(special), Is.EqualTo(2));
            Reject(mInventory.Split(special, 1, bag), InventoryError.IncompatibleStack);
            Reject(mInventory.Merge(special, ordinary, 1), InventoryError.IncompatibleStack);
            Reject(mInventory.Merge(ordinary, special, 1), InventoryError.IncompatibleStack);
            Reject(mInventory.Add(bag, Potion, 6, affixes: affixes), InventoryError.InvalidDetails);
            Success(mInventory.Move(sword, gear, 0));
            Success(mInventory.Serialize(gear, out var json));
            Success(mInventory.DestroyContainer(gear, true));
            Success(mInventory.Deserialize(json, out var dto));
            var restored = Success(mInventory.Restore(dto));
            dto.Items[0].Affixes[0].Key = "bad";
            Reject(mInventory.Restore(dto), InventoryError.InvalidDetails);
            dto.Items[0].Affixes[0].Key = "core:stat.a";
            dto.Items[0].Durability = 101;
            Reject(mInventory.Restore(dto), InventoryError.InvalidDetails);
            Assert.That(mInventory.TryGetItem(mInventory.GetSlotItem(restored, 0), out var item), Is.True);
            Assert.That(item.Bound && item.Durability == 0, Is.True);
            Assert.That(item.Affixes.Select(a => (a.Key, a.Value)), Is.EqualTo(new[] { ("core:stat.a",-5), ("com.acme:stat.b",9) }));
            Assert.That(mInventory.GetByDefinition(Sword).Count, Is.EqualTo(1));
        }

        [Test]
        public void LegacySnapshotDefaultsToFullDurabilityWithoutAcceptingMissingBound()
        {
            const string legacy = "{\"SchemaVersion\":1,\"Mode\":0,\"Capacity\":1,\"Rule\":\"\",\"Items\":[{\"DefinitionKey\":\"core:item.sword\",\"Count\":1,\"Bound\":false}],\"Slots\":[]}";
            Success(mInventory.Deserialize(legacy, out var dto));
            var bag = Success(mInventory.Restore(dto));
            Assert.That(mInventory.TryGetItem(mInventory.GetItems(bag).Single(), out var item), Is.True);
            Assert.That(item.Durability, Is.EqualTo(100));
            Assert.That(item.Affixes, Is.Empty);
            Reject(mInventory.Deserialize(legacy.Replace(",\"Bound\":false", ""), out _), InventoryError.InvalidSnapshot);
        }

        [Test]
        public void WarmIndexBuffersOverwriteWithoutAllocation()
        {
            var bag = Success(mInventory.CreateContainer(ContainerMode.Unordered, 4));
            Success(mInventory.Add(bag, Potion, 7));
            var buffer = new List<int>(4);
            mInventory.CopyItems(bag, buffer);
            mInventory.CopyByDefinition(Potion, buffer);
            var total = 0;
            var before = System.GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10000; i++)
                total += mInventory.CopyItems(bag, buffer) + mInventory.CopyByDefinition(Potion, buffer);
            var bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
            UnityEngine.Debug.Log($"R007 indexQueries=20000 bytes={bytes}");
            Assert.That(total, Is.EqualTo(40000));
            Assert.That(bytes, Is.Zero);
            Assert.That(buffer, Is.EquivalentTo(mInventory.GetItems(bag)));
            Success(mInventory.DestroyContainer(bag, true));
            Assert.That(mInventory.CopyByDefinition(Potion, buffer), Is.Zero);
            Assert.That(buffer, Is.Empty);
        }

        private sealed class ProjectItems : IItemDefinitionProvider
        {
            public bool TryGet(string key, out ItemDefinition definition)
            {
                definition = key switch
                {
                    Potion => new ItemDefinition(5, "consumable", useEffect: "core:effect.heal"),
                    Sword => new ItemDefinition(1, "weapon", 100, equipmentSlots: new[] { "core:slot.hand" }),
                    _ => default
                };
                return key == Sword || key == Potion;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DefinitionSourcesPreserveOwnershipReservationAndRecovery(bool project)
        {
            if (project)
            {
                mHost.Dispose();
                InitializeHost(false, new ProjectItems());
            }
            int bag = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 3, "bag"));
            int warehouse = Success(mInventory.CreateContainer(ContainerMode.FixedSlots, 1, "warehouse"));
            int potion = Success(mInventory.Add(bag, Potion, 4, slot: 0));
            int sword = Success(mInventory.Add(bag, Sword, 1, slot: 1, durability: 73,
                affixes: new[] { new ItemAffix { Key = "core:stat.fire", Value = 7 } }));
            int split = Success(mInventory.Split(potion, 1, bag, 2));
            Reject(mInventory.Add(bag, Sword, 1), InventoryError.InvalidSlot);
            Reject(mInventory.Add(bag, Sword, 1, slot: 0), InventoryError.SlotOccupied);
            int full = Success(mInventory.CreateContainer(ContainerMode.Unordered, 1));
            Success(mInventory.Add(full, Potion, 5));
            Reject(mInventory.Move(sword, full), InventoryError.CapacityExceeded);
            Assert.That(Location(sword), Is.EqualTo((bag, 1)));
            Success(mInventory.Merge(split, potion, 1));
            Assert.That(CoreCount(potion), Is.EqualTo(4));
            Success(mInventory.Swap(sword, potion));
            Assert.That(Location(sword), Is.EqualTo((bag, 0)));
            Reject(mInventory.Move(potion, warehouse, 0), InventoryError.RuleRejected);
            Success(mInventory.Move(sword, warehouse, 0));
            Assert.That(mInventory.GetItems(bag), Is.EquivalentTo(new[] { potion }));
            Assert.That(mInventory.GetItems(warehouse), Is.EquivalentTo(new[] { sword }));
            Assert.That(mInventory.GetByDefinition(Sword), Is.EquivalentTo(new[] { sword }));
            Assert.That(Location(potion), Is.EqualTo((bag, 1)));
            Assert.That(Location(sword), Is.EqualTo((warehouse, 0)));

            void CheckSword(int id)
            {
                Assert.That(mInventory.TryGetItem(id, out var details));
                Assert.That(details.DefinitionKey, Is.EqualTo(Sword));
                Assert.That(details.Durability, Is.EqualTo(73));
                Assert.That(details.Affixes.Single().Key, Is.EqualTo("core:stat.fire"));
                Assert.That(details.Affixes.Single().Value, Is.EqualTo(7));
            }

            CheckSword(sword);
            var uses = new List<ItemUsed>();
            var changes = new List<InventoryChange>();
            mHost.RegisterEvent<ItemUsed>(uses.Add);
            mHost.RegisterEvent<InventoryChanged>(e => changes.Add(e.Change));
            Success(mInventory.ReserveUse(potion, out var rejected, 2));
            Success(mInventory.ResolveUse(rejected, false));
            Assert.That(CoreCount(potion), Is.EqualTo(4));
            Assert.That(uses, Is.Empty);
            Assert.That(changes, Is.Empty);
            Success(mInventory.ReserveUse(potion, out var accepted, 2));
            Success(mInventory.ResolveUse(accepted, true));
            Assert.That(CoreCount(potion), Is.EqualTo(2));
            Assert.That(uses.Single().Confirmed && uses.Single().Quantity == 2);
            Assert.That(changes, Is.EqualTo(new[] { InventoryChange.Used }));

            Success(mInventory.Serialize(warehouse, out var json));
            Success(mInventory.Deserialize(json, out var snapshot));
            Success(mInventory.DestroyContainer(warehouse, true));
            int restored = Success(mInventory.Restore(snapshot));
            CheckSword(mInventory.GetSlotItem(restored, 0));
            int total = Carriers.TotalCarrierCount;
            changes.Clear();
            snapshot.Items[0].DefinitionKey = "core:item.missing";
            Reject(mInventory.Restore(snapshot), InventoryError.MissingDefinition);
            snapshot.Items[0].DefinitionKey = Sword;
            snapshot.Slots[0] = 42;
            Reject(mInventory.Restore(snapshot), InventoryError.InvalidSlot);
            Assert.That(Carriers.TotalCarrierCount, Is.EqualTo(total));
            Assert.That(mInventory.GetByDefinition(Sword), Is.EquivalentTo(mInventory.GetItems(restored)));
            Assert.That(mInventory.GetItems(bag), Is.EquivalentTo(new[] { potion }));
            Assert.That(changes, Is.Empty);
        }

#if UNITY_EDITOR_WIN && !NF_INVENTORY_STANDALONE
        #region R013 F 库存单独负载

        // MEMORYSTATUSEX 的前四个 64 位字段；尾部保留系统要求的完整长度。
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 64)]
        private struct MemoryStatus
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public uint Length;
            [System.Runtime.InteropServices.FieldOffset(16)] public ulong AvailablePhysical;
            [System.Runtime.InteropServices.FieldOffset(32)] public ulong AvailableCommit;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        // Unity Mono 的 Process.WorkingSet64 在本机始终为零，改读 Win64 PROCESS_MEMORY_COUNTERS。
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 72)]
        private struct ProcessCounters
        {
            [System.Runtime.InteropServices.FieldOffset(8)] public ulong PeakWorkingSet;
            [System.Runtime.InteropServices.FieldOffset(16)] public ulong WorkingSet;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool K32GetProcessMemoryInfo(System.IntPtr process, out ProcessCounters counters, uint size);

        private static ProcessCounters ReadProcessCounters()
        {
            if (!K32GetProcessMemoryInfo(new System.IntPtr(-1), out var counters, 72) || counters.WorkingSet == 0)
                Assert.Fail("Cannot read the Editor working set.");
            return counters;
        }

        [Test, Explicit("Run in a dedicated Windows Editor batch process only.")]
        public void InventoryLoadBaseline() => RunLoad(false);

        [Test, Explicit("Run in a dedicated Windows Editor batch process only.")]
        public void BattleComparison() => RunLoad(true);

        private void RunLoad(bool battle)
        {
            const int batch = 1000;
            var raw = System.Environment.GetEnvironmentVariable("NF_INVENTORY_ITEMS") ?? "10000";
            Assert.That(int.TryParse(raw, out var count) && count >= batch && count <= 500000 && count % batch == 0,
                Is.True, "Expected a multiple of 1000 from 1000 to 500000.");
            var seed = new ContainerSnapshot
            {
                SchemaVersion = 1, Mode = ContainerMode.FixedSlots, Capacity = batch,
                Slots = Enumerable.Range(0, batch).ToArray(),
                Items = Enumerable.Range(0, batch).Select(i => i % 2 == 0
                    ? new ItemRecord { DefinitionKey = Potion, Count = 3, Bound = true }
                    : new ItemRecord { DefinitionKey = Sword, Count = 1 }).ToArray()
            };
            var source = Success(mInventory.Restore(seed));
            Success(mInventory.Serialize(source, out var payload));
            mHost.Dispose();
            InitializeHost(false, measureTables: true);
            if (battle) MeasureBattle(0, null);
            var bags = new int[count / batch];
            var decode = new System.Diagnostics.Stopwatch();
            var restore = new System.Diagnostics.Stopwatch();
            var before = System.GC.GetTotalMemory(true);
            var startMemory = ReadProcessCounters();
            var wall = System.Diagnostics.Stopwatch.StartNew();
            var minFree = ulong.MaxValue;
            for (var i = 0; i < bags.Length; i++)
            {
                var status = new MemoryStatus { Length = 64 };
                if (!GlobalMemoryStatusEx(ref status) || status.AvailablePhysical < (2UL << 30) ||
                    status.AvailableCommit < (4UL << 30) || wall.Elapsed.TotalSeconds > 180)
                    Assert.Inconclusive($"Load guard at {i * batch}: free={status.AvailablePhysical}, commit={status.AvailableCommit}, elapsed={wall.Elapsed}");
                minFree = System.Math.Min(minFree, status.AvailablePhysical);
                decode.Start();
                var decoded = mInventory.Deserialize(payload, out var snapshot);
                decode.Stop();
                Success(decoded);
                restore.Start();
                var restored = mInventory.Restore(snapshot);
                restore.Stop();
                bags[i] = Success(restored);
                Assert.That(mInventory.GetItems(bags[i]).Count, Is.EqualTo(batch));
            }
            wall.Stop();
            Assert.That(Carriers.TotalCarrierCount, Is.EqualTo(count + bags.Length));
            var after = System.GC.GetTotalMemory(true);
            var loadedMemory = ReadProcessCounters();

            // 按容器轮转取互不重复的偶数槽，查改分段计时，写后逐个读回。
            var ids = Enumerable.Range(0, System.Math.Min(10000, count / 2))
                .Select(i => mInventory.GetSlotItem(bags[i % bags.Length], 2 * (i / bags.Length))).ToArray();
            var sum = 0;
            var read = System.Diagnostics.Stopwatch.StartNew();
            foreach (var id in ids)
                if (mInventory.TryGetItem(id, out var view)) sum += view.Count;
            read.Stop();
            Assert.That(sum, Is.EqualTo(ids.Length * 3));
            var written = 0;
            var write = System.Diagnostics.Stopwatch.StartNew();
            foreach (var id in ids)
                if (mInventory.Remove(id, 1).Succeeded) written++;
            write.Stop();
            Assert.That(written, Is.EqualTo(ids.Length));
            Assert.That(ids.All(id => mInventory.TryGetItem(id, out var item) && item.DefinitionKey == Potion &&
                item.Count == 2 && item.Bound), Is.True);
            // 重读每个容器的全部只读物品视图。计时不包含界面创建、排序和绘制。
            var refresh = System.Diagnostics.Stopwatch.StartNew();
            long units = 0;
            foreach (var bag in bags)
                foreach (var id in mInventory.GetItems(bag))
                    if (mInventory.TryGetItem(id, out var view)) units += view.Count;
            refresh.Stop();
            Assert.AreEqual(count * 2L - ids.Length, units);
            UnityEngine.Debug.Log($"R013F refresh items={count} viewsMs={refresh.Elapsed.TotalMilliseconds:F3} " +
                $"editorPeakBytes={startMemory.PeakWorkingSet}->{loadedMemory.PeakWorkingSet}");
            UnityEngine.Debug.Log($"R013F items={count} bags={bags.Length} charsPerBag={payload.Length} " +
                $"decodeMs={decode.Elapsed.TotalMilliseconds:F3} restoreMs={restore.Elapsed.TotalMilliseconds:F3} wallMs={wall.Elapsed.TotalMilliseconds:F3} " +
                $"managedBytes={before}->{after} workingSetBytes={startMemory.WorkingSet}->{loadedMemory.WorkingSet} minFreeBytes={minFree} samples={ids.Length} " +
                $"readUs={read.Elapsed.TotalMilliseconds * 1000 / ids.Length:F4} writeUs={write.Elapsed.TotalMilliseconds * 1000 / ids.Length:F4}");
            if (battle)
            {
                MeasureBattle(count, ids);
                Assert.That(Carriers.TotalCarrierCount, Is.EqualTo(count + bags.Length));
            }
        }

        private void MeasureBattle(int count, int[] ids)
        {
            var cursor = 0;
            void Touch()
            {
                var id = ids[cursor++];
                if (!mInventory.TryGetItem(id, out var item) || item.Count != 2 || !mInventory.Remove(id, 1).Succeeded)
                    Assert.Fail("Mixed inventory update failed.");
            }
            var samples = new List<double>();
            var battleFrames = new List<double>(27);
            var totalFrames = new List<double>(27);
            for (var wave = -1; wave < 9; wave++)
            {
                var status = new MemoryStatus { Length = 64 };
                if (!GlobalMemoryStatusEx(ref status) || status.AvailablePhysical < (2UL << 30) || status.AvailableCommit < (4UL << 30))
                    Assert.Inconclusive($"Battle guard: free={status.AvailablePhysical}, commit={status.AvailableCommit}");
                // The same thread touches inventory once after each published battle frame.
                var elapsed = GAS.Tests.Runtime.ProductionGASRegressionTests.MeasureTimelineWave(
                    ids == null ? null : Touch, (logicMs, totalMs) =>
                    {
                        if (wave < 0) return;
                        battleFrames.Add(logicMs);
                        totalFrames.Add(totalMs);
                    });
                if (wave >= 0) samples.Add(elapsed);
            }
            if (ids != null)
            {
                Assert.That(cursor, Is.EqualTo(30));
                Assert.That(ids.Take(cursor).All(id => CoreCount(id) == 1), Is.True);
            }
            samples.Sort();
            Assert.That(battleFrames.Count, Is.EqualTo(27));
            Assert.That(Enumerable.Range(0, 27).All(i => totalFrames[i] >= battleFrames[i]), Is.True);
            UnityEngine.Debug.Log($"R013F frames items={count} mode=serial battleMs={string.Join(",", battleFrames)} " +
                $"totalMs={string.Join(",", totalFrames)}");
            UnityEngine.Debug.Log($"R013F battle items={count} actors=32 ticks=3 waves=9 medianMs={samples[4]:F4} meanMs={samples.Average():F4} sortedMs={string.Join(",", samples)} updates={cursor}");
        }

        #endregion
#endif

        private int CoreCount(int id)
        {
            var type = Carriers.GetTraitTypes(id).Single();
            Assert.That(Carriers.TryGetValue(id, type, "count", out var count), Is.True);
            return (int)count;
        }

        private (int, int) Location(int id)
        {
            Assert.That(mInventory.TryGetLocation(id, out var location), Is.True);
            return location;
        }

        private static int Success(InventoryResult result)
        {
            Assert.That(result.Error, Is.EqualTo(InventoryError.None));
            return result.Handle;
        }

        private static void Reject(InventoryResult result, InventoryError error)
        {
            Assert.That(result.Error, Is.EqualTo(error));
            Assert.That(result.AffectedQuantity, Is.Zero);
            Assert.That(result.Handle, Is.Zero);
        }

        private static JSONObject Row(string key, int maxStack, string category, bool retired = false) =>
            new() { ["ID"] = key, ["max_stack"] = maxStack, ["category"] = category, ["is_void"] = retired };

        private static void Register(TableModel model, string id, int priority, JSONArray rows, DataPackRowBinding binding,
            DataPackTableStatus expected)
        {
            var source = new MemoryDataPackSource();
            var pack = new DataPackId(id);
            source.SetTable(pack, "tbitem", rows);
            var result = model.RegisterDataPack(new DataPackEntry(pack, priority, new DataPackTableDeclaration("tbitem", binding)), source);
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables.Single().Status, Is.EqualTo(expected));
        }

        private sealed class Host : Architecture
        {
            private readonly IItemDefinitionProvider mProvider;
            internal Host(IItemDefinitionProvider provider = null) => mProvider = provider;
            internal readonly List<(string Rule, string Key)> PlacementChecks = new();
            public override string ArchitectureType => "InventoryProductionTests";

            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                var model = new TableModel();
                RegisterModel(model);
                // 注入实际表视图；延迟到首次定义读取，以便宿主初始化后登记数据包。
                RegisterService<IInventoryService>(new InventoryService(mProvider ?? new Definitions(model), new Dictionary<string, ContainerRule>
                {
                    ["warehouse"] = (_, _, item, _) => item.Category == "weapon",
                    ["bag"] = (_, key, _, _) => { PlacementChecks.Add(("bag", key)); return true; },
                    ["weapon"] = (_, key, definition, _) =>
                    {
                        PlacementChecks.Add(("weapon", key));
                        return definition.Category == "weapon";
                    }
                }, new Dictionary<string, string[]> { ["core:gear"] = new[] { "core:slot.hand" } }));
            }
        }

        private sealed class Definitions : IItemDefinitionProvider
        {
            private readonly TableModel mModel;
            private ConfigItemDefinitionProvider<ItemDefinition> mAdapter;
            internal Definitions(TableModel model) => mModel = model;

            public bool TryGet(string key, out ItemDefinition definition)
            {
                definition = default;
                if (mAdapter == null)
                {
                    if (!mModel.TryGetTable<ItemDefinition>("tbitem", out var table)) return false;
                    mAdapter = new ConfigItemDefinitionProvider<ItemDefinition>(table, row => row);
                }
                return mAdapter.TryGet(key, out definition);
            }
        }
    }
}
