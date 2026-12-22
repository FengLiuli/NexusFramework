using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NexusFramework.Config;
using NexusFramework.DataCarrier;

namespace NexusFramework.Inventory
{
    public sealed class InventoryService : AbstractService, IInventoryService
    {
        private const string ItemType = "inventory.item";
        private const string ContainerType = "inventory.container";
        private readonly IItemDefinitionProvider mDefinitions;
        private readonly Dictionary<string, ContainerRule> mRules = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> mEquipment = new(StringComparer.Ordinal);
        private CarrierGroupIndex<int> mContents;
        private CarrierGroupIndex<string> mByDefinition;
        private CarrierIndex<(int Container, int Slot)> mSlots;
        private ICarrierService mCarriers;
        private bool mWriting;
        private readonly Dictionary<int, UseReservation> mReserved = new();

        /// <summary>首切要求宿主使用默认 Core Carrier 服务，不为 Inventory 载体配置销毁否决。</summary>
        public InventoryService(IItemDefinitionProvider definitions, IReadOnlyDictionary<string, ContainerRule> rules = null,
            IReadOnlyDictionary<string, string[]> equipment = null)
        {
            mDefinitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
            if (equipment != null)
                foreach (var entry in equipment)
                {
                    if (!ValidKey(entry.Key) || entry.Value == null || entry.Value.Length == 0 || entry.Value.Any(k => !ValidKey(k)))
                        throw new ArgumentException("Invalid equipment layout.", nameof(equipment));
                    mEquipment.Add(entry.Key, (string[])entry.Value.Clone());
                }
            if (rules != null)
                foreach (var rule in rules)
                    mRules.Add(rule.Key, rule.Value ?? throw new ArgumentException("A container rule cannot be null.", nameof(rules)));
        }

        protected override void OnInit()
        {
            mCarriers = Architecture.GetService<ICarrierService>();
            if (mCarriers == null || mCarriers.ReadMode != CarrierReadMode.Realtime)
                throw new InvalidOperationException("Inventory requires a realtime carrier service.");
            mContents = new CarrierGroupIndex<int>("item.container");
            mByDefinition = new CarrierGroupIndex<string>("item.definition");
            mSlots = new CarrierIndex<(int Container, int Slot)>("item.slot");
            var indexes = new ICarrierIndex[] { mContents, mByDefinition, mSlots };
            if (indexes.Any(index => mCarriers.GetIndex(index.Name) != null))
                throw new InvalidOperationException("An inventory index name is already registered.");
            mCarriers.RegisterType(ItemType);
            mCarriers.RegisterType(ContainerType);
            foreach (var index in indexes) mCarriers.RegisterIndex(index);
        }

        protected override void OnDeinit()
        {
            var carriers = mCarriers;
            mReserved.Clear();
            mCarriers = null;
            var indexes = new ICarrierIndex[] { mContents, mByDefinition, mSlots };
            mContents = null;
            mByDefinition = null;
            mSlots = null;
            if (carriers == null) return;
            foreach (var index in indexes)
                if (index != null && ReferenceEquals(carriers.GetIndex(index.Name), index)) carriers.UnregisterIndex(index.Name);
        }

        #region 查询

        public bool TryGetItem(int item, out ItemView view)
        {
            var trait = mCarriers?.GetTrait<ItemTrait>(item);
            view = trait == null ? default : new ItemView(trait.Key, trait.Count, trait.Bound,
                trait.HasDurability ? trait.Durability : (int?)null, trait.Affixes);
            return trait != null;
        }

        public bool TryGetLocation(int item, out (int Container, int Slot) location)
        {
            location = default;
            if (mCarriers == null) return false;
            var containers = mContents.KeysOf(item);
            if (containers.Count != 1) return false;
            location = (containers.Single(), mSlots.TryGet(item, out var slot) ? slot.Slot : -1);
            return true;
        }

        public int CopyItems(int container, List<int> buffer) => mContents == null ? Clear(buffer) : mContents.CopyTo(container, buffer);
        public int CopyByDefinition(string definitionKey, List<int> buffer) =>
            mByDefinition == null || definitionKey == null ? Clear(buffer) : mByDefinition.CopyTo(definitionKey, buffer);

        private static int Clear(List<int> buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            buffer.Clear();
            return 0;
        }

        public int GetSlotItem(int container, int slot) => mCarriers == null ? 0 : mSlots.TryGetCarrier((container, slot));
        public IReadOnlyCollection<int> GetItems(int container) => mCarriers == null ? Array.Empty<int>() : mContents.Get(container);
        public IReadOnlyCollection<int> GetByDefinition(string definitionKey) =>
            mCarriers == null || definitionKey == null ? Array.Empty<int>() : mByDefinition.Get(definitionKey);

        #endregion

        #region 实例、堆叠与容器

        public InventoryResult CreateContainer(ContainerMode mode, int capacity, string rule = null) => Write(() =>
        {
            if (mode is not (ContainerMode.Unordered or ContainerMode.FixedSlots)) return Error(InventoryError.InvalidContainer);
            if (capacity <= 0) return Error(InventoryError.CapacityExceeded);
            if (!ValidLayout(rule, mode, capacity)) return Error(InventoryError.RuleRejected);
            var id = CreateCarrier(ContainerType, new ContainerTrait { Mode = mode, Capacity = capacity, Rule = rule });
            return id == 0 ? Error(InventoryError.WriteFailed) : new InventoryResult(InventoryError.None, handle: id);
        });

        public InventoryResult Add(int container, string definitionKey, int count, bool bound = false, int slot = -1,
            int? durability = null, ItemAffix[] affixes = null) => Write(() =>
        {
            if (count <= 0) return Error(InventoryError.InvalidQuantity);
            if (!TryDefinition(definitionKey, out var definition)) return Error(InventoryError.MissingDefinition);
            var target = Container(container);
            var failure = CheckPosition(target, slot);
            if (failure != InventoryError.None) return Error(failure);

            // 带实例状态的入包只允许创建一堆，不补堆、不复制状态。
            if (definition.MaxDurability > 0) durability ??= definition.MaxDurability;
            affixes = (ItemAffix[])affixes?.Clone();
            var detailed = durability.HasValue || affixes?.Length > 0;
            if (!ValidDetails(definition, durability, affixes) || detailed && count > definition.MaxStack)
                return Error(InventoryError.InvalidDetails);
            var changes = new List<CountChange>();
            var members = mContents.Get(container);
            var remaining = count;
            if (slot >= 0)
            {
                var occupant = GetSlotItem(container, slot);
                if (occupant != 0)
                {
                    if (mReserved.ContainsKey(occupant)) return Error(InventoryError.Busy);
                    if (detailed || !TryGetItem(occupant, out var current) || !Compatible(current, definitionKey, bound))
                        return Error(InventoryError.SlotOccupied);
                    if (count > definition.MaxStack - current.Count) return Error(InventoryError.CapacityExceeded);
                    if (!Accepts(target, slot, definitionKey, definition, current.Count + count))
                        return Error(InventoryError.RuleRejected);
                    changes.Add(new CountChange(occupant, current.Count, current.Count + count));
                    remaining = 0;
                }
                else if (count > definition.MaxStack) return Error(InventoryError.CapacityExceeded);
            }
            else if (!detailed)
            {
                foreach (var id in members.OrderBy(id => id))
                {
                    if (remaining == 0) break;
                    if (mReserved.ContainsKey(id) || !TryGetItem(id, out var current) || !Compatible(current, definitionKey, bound) ||
                        current.Count >= definition.MaxStack) continue;
                    var added = Math.Min(remaining, definition.MaxStack - current.Count);
                    if (!Accepts(target, slot, definitionKey, definition, current.Count + added)) continue;
                    changes.Add(new CountChange(id, current.Count, current.Count + added));
                    remaining -= added;
                }
            }

            var newStackCount = ((long)remaining + definition.MaxStack - 1) / definition.MaxStack;
            if (slot < 0 && newStackCount > target.Capacity - members.Count) return Error(InventoryError.CapacityExceeded);
            var counts = new List<int>();
            while (remaining > 0)
            {
                var stack = Math.Min(remaining, definition.MaxStack);
                if (!Accepts(target, slot, definitionKey, definition, stack)) return Error(InventoryError.RuleRejected);
                counts.Add(stack);
                remaining -= stack;
            }

            var created = new List<int>();
            foreach (var stack in counts)
            {
                var item = CreateItem(definitionKey, stack, bound, durability, affixes);
                if (item == 0)
                {
                    DestroyUnpublished(created);
                    return Error(InventoryError.WriteFailed);
                }
                created.Add(item);
            }
            if (!ApplyCounts(changes))
            {
                DestroyUnpublished(created);
                return Error(InventoryError.WriteFailed);
            }
            foreach (var item in created) PublishItem(item, definitionKey, (container, slot));
            var first = changes.Count == 0 ? created[0] : changes[0].Item;
            if (slot >= 0) Equipment(first, definitionKey, (container, slot), true);
            return Notify(InventoryChange.Added, first, container, count);
        });

        public InventoryResult Split(int item, int count, int container, int slot = -1) => Write(() =>
        {
            if (!TryGetItem(item, out var current) || !TryGetLocation(item, out var source)) return Error(InventoryError.InvalidItem);
            if (!TryDefinition(current.DefinitionKey, out var definition)) return Error(InventoryError.MissingDefinition);
            if (count <= 0 || count >= current.Count || count > definition.MaxStack || definition.MaxStack == 1)
                return Error(InventoryError.InvalidQuantity);
            if (mReserved.ContainsKey(item)) return Error(InventoryError.Busy);
            if (mCarriers.GetTraitTypes(item).Count() != 1) return Error(InventoryError.UnsupportedTrait);
            if (current.Affixes.Count != 0 && !definition.PerUnitAffixes) return Error(InventoryError.IncompatibleStack);
            var failure = CheckPlacement((container, slot), current, definition, count);
            if (failure != InventoryError.None) return Error(failure);
            if (!Accepts(Container(source.Container), source.Slot, current.DefinitionKey, definition, current.Count - count))
                return Error(InventoryError.RuleRejected);
            var created = CreateItem(current.DefinitionKey, count, current.Bound, current.Durability, current.Affixes.ToArray());
            if (created == 0) return Error(InventoryError.WriteFailed);
            if (!SetCount(item, current.Count - count))
            {
                DestroyCarrier(created);
                return Error(InventoryError.WriteFailed);
            }
            PublishItem(created, current.DefinitionKey, (container, slot));
            Equipment(created, current.DefinitionKey, (container, slot), true);
            return Notify(InventoryChange.Split, created, item, count);
        });

        public InventoryResult Merge(int source, int target, int count) => Write(() =>
        {
            if (source == target || !TryGetItem(source, out var from) || !TryGetItem(target, out var to) ||
                !TryGetLocation(source, out var old) || !TryGetLocation(target, out var destination))
                return Error(InventoryError.InvalidItem);
            if (mReserved.ContainsKey(source) || mReserved.ContainsKey(target)) return Error(InventoryError.Busy);
            if (!TryDefinition(from.DefinitionKey, out var definition)) return Error(InventoryError.MissingDefinition);
            if (from.DefinitionKey != to.DefinitionKey || from.Bound != to.Bound || from.Durability != to.Durability ||
                (from.Affixes.Count > 0 && !definition.PerUnitAffixes) || !from.Affixes.SequenceEqual(to.Affixes))
                return Error(InventoryError.IncompatibleStack);
            if (mCarriers.GetTraitTypes(source).Count() != 1 || mCarriers.GetTraitTypes(target).Count() != 1)
                return Error(InventoryError.UnsupportedTrait);
            if (count <= 0 || count > from.Count) return Error(InventoryError.InvalidQuantity);
            if (count > definition.MaxStack - to.Count) return Error(InventoryError.CapacityExceeded);
            if (!Accepts(Container(destination.Container), destination.Slot, to.DefinitionKey, definition, to.Count + count) ||
                (count != from.Count && !Accepts(Container(old.Container), old.Slot, from.DefinitionKey, definition, from.Count - count)))
                return Error(InventoryError.RuleRejected);
            if (count == from.Count)
            {
                if (!SetCount(target, to.Count + count)) return Error(InventoryError.WriteFailed);
                if (!mCarriers.DestroyCarrier(source))
                {
                    Require(SetCount(target, to.Count));
                    return Error(InventoryError.WriteFailed);
                }
            }
            else if (!ApplyCounts(new[] { new CountChange(target, to.Count, to.Count + count),
                         new CountChange(source, from.Count, from.Count - count) }))
                return Error(InventoryError.WriteFailed);
            if (count == from.Count) Equipment(source, from.DefinitionKey, old, false);
            return Notify(InventoryChange.Merged, target, source, count);
        });

        public InventoryResult ReserveUse(int item, out UseReservation reservation, int count = 1)
        {
            UseReservation ticket = null;
            var result = Write(() =>
            {
                if (mReserved.ContainsKey(item)) return Error(InventoryError.Busy);
                if (!TryGetItem(item, out var current) || !TryGetLocation(item, out var location)) return Error(InventoryError.InvalidItem);
                if (!TryDefinition(current.DefinitionKey, out var definition)) return Error(InventoryError.MissingDefinition);
                if (!ValidKey(definition.UseEffect)) return Error(InventoryError.NotUsable);
                if (count <= 0 || count > current.Count) return Error(InventoryError.InvalidQuantity);
                if (count < current.Count && !Accepts(Container(location.Container), location.Slot,
                        current.DefinitionKey, definition, current.Count - count)) return Error(InventoryError.RuleRejected);
                ticket = new UseReservation(item, count, definition.UseEffect);
                mReserved.Add(item, ticket);
                return new InventoryResult(InventoryError.None, handle: item);
            });
            reservation = ticket;
            return result;
        }

        public InventoryResult ResolveUse(UseReservation reservation, bool succeeded) => Write(() =>
        {
            if (reservation == null || !mReserved.TryGetValue(reservation.Item, out var active) || active != reservation)
                return Error(InventoryError.InvalidItem);
            mReserved.Remove(active.Item);
            return succeeded ? RemoveCore(active.Item, active.Quantity, false, active.EffectKey, true)
                : new InventoryResult(InventoryError.None, handle: active.Item);
        });

        public InventoryResult Use(int item, int count = 1) => Write(() =>
        {
            if (!TryGetItem(item, out var current)) return Error(InventoryError.InvalidItem);
            if (!TryDefinition(current.DefinitionKey, out var definition)) return Error(InventoryError.MissingDefinition);
            if (!ValidKey(definition.UseEffect)) return Error(InventoryError.NotUsable);
            return RemoveCore(item, count, false, definition.UseEffect);
        });

        public InventoryResult Remove(int item, int count) => Write(() => RemoveCore(item, count, false));
        public InventoryResult DestroyItem(int item) => Write(() => RemoveCore(item, 0, true));

        private InventoryResult RemoveCore(int item, int count, bool destroy, string effect = null, bool confirmed = false)
        {
            if (mReserved.ContainsKey(item)) return Error(InventoryError.Busy);
            if (!TryGetItem(item, out var current) || !TryGetLocation(item, out var location)) return Error(InventoryError.InvalidItem);
            if (destroy) count = current.Count;
            if (count <= 0 || count > current.Count) return Error(InventoryError.InvalidQuantity);
            if (count == current.Count)
            {
                if (!mCarriers.DestroyCarrier(item)) return Error(InventoryError.WriteFailed);
            }
            else
            {
                if (!confirmed)
                {
                    if (!TryDefinition(current.DefinitionKey, out var definition)) return Error(InventoryError.MissingDefinition);
                    if (!Accepts(Container(location.Container), location.Slot, current.DefinitionKey, definition, current.Count - count))
                        return Error(InventoryError.RuleRejected);
                }
                if (!SetCount(item, current.Count - count)) return Error(InventoryError.WriteFailed);
            }
            if (count == current.Count) Equipment(item, current.DefinitionKey, location, false);
            if (effect != null)
            {
                ((IArchitectureLifecycleCoordinator)Architecture).SendProtectedEvent(new ItemUsed(item, current.DefinitionKey, effect, count, confirmed));
                return Notify(InventoryChange.Used, item, location.Container, count);
            }
            return Notify(destroy ? InventoryChange.Destroyed : InventoryChange.Removed, item, location.Container, count);
        }

        public InventoryResult DestroyContainer(int container, bool discardContents = false) => Write(() =>
        {
            if (Container(container) == null) return Error(InventoryError.InvalidContainer);
            var items = mContents.Get(container);
            if (mReserved.Count != 0 && items.Any(mReserved.ContainsKey)) return Error(InventoryError.Busy);
            if (!discardContents && items.Count != 0) return Error(InventoryError.ContainerNotEmpty);
            // 先清复合槽键，再一次性受理销毁序列。批次维持受理边界，不提供失败回滚。
            var oldSlots = new List<(int Item, (int Container, int Slot) Location)>();
            var unequipped = new List<EquipmentChanged>();
            var equipment = IsEquipment(container);
            var operations = new List<CarrierOperation>(items.Count + 1);
            foreach (var item in items)
            {
                if (mSlots.TryGet(item, out var location)) oldSlots.Add((item, location));
                if (equipment && TryGetItem(item, out var view))
                    unequipped.Add(new EquipmentChanged(item, view.DefinitionKey, container, location.Slot, false));
                operations.Add(CarrierOperation.DestroyCarrier(item));
            }
            operations.Add(CarrierOperation.DestroyCarrier(container));
            foreach (var entry in oldSlots) Require(mSlots.Unbind(entry.Item));
            var batch = mCarriers.Submit(operations);
            if (batch.State == CarrierBatchState.Executed && batch.Results.Count == operations.Count &&
                batch.Results.All(result => result.Success))
            {
                foreach (var e in unequipped) ((IArchitectureLifecycleCoordinator)Architecture).SendProtectedEvent(e);
                return Notify(InventoryChange.ContainerDestroyed, container, 0, items.Count);
            }

            // 宿主须采用非否决的销毁策略。意外拒绝时尽可能保留仍存活成员的槽位。
            if (mCarriers.IsCarrierValid(container))
                foreach (var entry in oldSlots)
                    if (mCarriers.IsCarrierValid(entry.Item)) Require(mSlots.Bind(entry.Item, entry.Location));
            Require(mCarriers.IsCarrierValid(container) && items.All(mCarriers.IsCarrierValid));
            return Error(InventoryError.WriteFailed);
        });

        #endregion

        #region 移动与交换

        public InventoryResult Move(int item, int container, int slot = -1) => Write(() =>
        {
            if (!TryGetItem(item, out var current) || !TryGetLocation(item, out var old)) return Error(InventoryError.InvalidItem);
            if (mReserved.ContainsKey(item)) return Error(InventoryError.Busy);
            var destination = (container, slot);
            if (old == destination) return Error(InventoryError.SamePosition);
            if (!TryDefinition(current.DefinitionKey, out var definition)) return Error(InventoryError.MissingDefinition);
            var failure = CheckPlacement(destination, current, definition, current.Count, old.Container == container ? item : 0);
            if (failure != InventoryError.None) return Error(failure);
            Detach(item, old);
            Attach(item, destination);
            Equipment(item, current.DefinitionKey, old, false);
            Equipment(item, current.DefinitionKey, destination, true);
            return Notify(InventoryChange.Moved, item, container, current.Count);
        });

        public InventoryResult Swap(int left, int right) => Write(() =>
        {
            if (!TryGetItem(left, out var first) || !TryGetItem(right, out var second) ||
                !TryGetLocation(left, out var from) || !TryGetLocation(right, out var to)) return Error(InventoryError.InvalidItem);
            if (mReserved.ContainsKey(left) || mReserved.ContainsKey(right)) return Error(InventoryError.Busy);
            if (from == to) return Error(InventoryError.SamePosition);
            if (!TryDefinition(first.DefinitionKey, out var firstDefinition) || !TryDefinition(second.DefinitionKey, out var secondDefinition))
                return Error(InventoryError.MissingDefinition);
            var failure = CheckPlacement(to, first, firstDefinition, first.Count, right);
            if (failure != InventoryError.None) return Error(failure);
            failure = CheckPlacement(from, second, secondDefinition, second.Count, left);
            if (failure != InventoryError.None) return Error(failure);
            Detach(left, from);
            Detach(right, to);
            Attach(left, to);
            Attach(right, from);
            Equipment(left, first.DefinitionKey, from, false);
            Equipment(right, second.DefinitionKey, to, false);
            Equipment(left, first.DefinitionKey, to, true);
            Equipment(right, second.DefinitionKey, from, true);
            return Notify(InventoryChange.Swapped, left, right, 0);
        });

        private InventoryError CheckPlacement((int Container, int Slot) location, ItemView item,
            ItemDefinition definition, int count, int leaving = 0)
        {
            var target = Container(location.Container);
            var failure = CheckPosition(target, location.Slot);
            if (failure != InventoryError.None) return failure;
            if (count > definition.MaxStack) return InventoryError.CapacityExceeded;
            if (location.Slot >= 0)
            {
                var occupant = GetSlotItem(location.Container, location.Slot);
                if (occupant != 0 && occupant != leaving) return InventoryError.SlotOccupied;
            }
            else
            {
                var members = mContents.Get(location.Container);
                if (members.Count - (leaving != 0 && members.Contains(leaving) ? 1 : 0) >= target.Capacity)
                    return InventoryError.CapacityExceeded;
            }
            return Accepts(target, location.Slot, item.DefinitionKey, definition, count) ? InventoryError.None : InventoryError.RuleRejected;
        }

        private static InventoryError CheckPosition(ContainerTrait target, int slot)
        {
            if (target == null) return InventoryError.InvalidContainer;
            return (target.Mode == ContainerMode.Unordered ? slot == -1 : slot >= 0 && slot < target.Capacity)
                ? InventoryError.None : InventoryError.InvalidSlot;
        }

        #endregion

        #region 容器快照

        public InventoryResult Serialize(int container, out string payload)
        {
            string json = null;
            var result = Write(() =>
            {
                var source = Container(container);
                if (source == null) return SnapshotError("Container", InventoryError.InvalidContainer);
                if (mCarriers.GetTraitTypes(container).Count() != 1)
                    return SnapshotError("Container", InventoryError.UnsupportedTrait);
                var members = GetItems(container);
                if (mReserved.Count != 0 && members.Any(mReserved.ContainsKey)) return SnapshotError("Items", InventoryError.Busy);
                var snapshot = new ContainerSnapshot
                {
                    SchemaVersion = ContainerSnapshot.CurrentVersion, Mode = source.Mode,
                    Capacity = source.Capacity, Rule = source.Rule,
                    Items = new ItemRecord[members.Count],
                    Slots = source.Mode == ContainerMode.FixedSlots ? new int[source.Capacity] : Array.Empty<int>()
                };
                Array.Fill(snapshot.Slots, -1);
                var index = 0;
                foreach (var id in members)
                {
                    if (!TryGetItem(id, out var item) || !TryGetLocation(id, out var location) ||
                        location.Container != container || CheckPosition(source, location.Slot) != InventoryError.None)
                        return SnapshotError($"Items[{index}]");
                    if (mCarriers.GetTraitTypes(id).Count() != 1)
                        return SnapshotError($"Items[{index}]", InventoryError.UnsupportedTrait);
                    if (location.Slot >= 0) snapshot.Slots[location.Slot] = index;
                    snapshot.Items[index++] = new ItemRecord
                        {
                        DefinitionKey = item.DefinitionKey, Count = item.Count, Bound = item.Bound,
                        HasDurability = item.Durability.HasValue, Durability = item.Durability.GetValueOrDefault(),
                        Affixes = item.Affixes.ToArray()
                    };
                }
                var validation = ValidateSnapshot(snapshot, out _, out _);
                if (validation.Succeeded) json = UnityEngine.JsonUtility.ToJson(snapshot);
                return validation;
            });
            payload = json;
            return result;
        }

        // 旧档按原始字段独立回编码，不能因新增字段而放松坏档校验。
#pragma warning disable CS0649
        [Serializable]
        private sealed class LegacySnapshot
        {
            public int SchemaVersion;
            public ContainerMode Mode;
            public int Capacity;
            public string Rule;
            public LegacyRecord[] Items;
            public int[] Slots;
        }

        [Serializable]
        private struct LegacyRecord
        {
            public string DefinitionKey;
            public int Count;
            public bool Bound;
        }
#pragma warning restore CS0649

        public InventoryResult Deserialize(string payload, out ContainerSnapshot snapshot)
        {
            snapshot = null;
            if (string.IsNullOrWhiteSpace(payload)) return SnapshotError("$");
            ContainerSnapshot parsed;
            try { parsed = UnityEngine.JsonUtility.FromJson<ContainerSnapshot>(payload); }
            catch (ArgumentException) { return SnapshotError("$"); }
            if (parsed == null) return SnapshotError("$");
            if (parsed.SchemaVersion == 1)
            {
                var legacy = UnityEngine.JsonUtility.FromJson<LegacySnapshot>(payload);
                if (UnityEngine.JsonUtility.ToJson(legacy) != payload) return SnapshotError("$");
            }
            else if (parsed.SchemaVersion != ContainerSnapshot.CurrentVersion)
                return SnapshotError("SchemaVersion", InventoryError.UnsupportedVersion);
            // 只接收本编码器的原文，避免 JsonUtility 静默补齐缺字段、忽略未知字段或截断数值。
            else if (UnityEngine.JsonUtility.ToJson(parsed) != payload) return SnapshotError("$");
            var result = Write(() => ValidateSnapshot(parsed, out _, out _));
            if (result.Succeeded) snapshot = parsed;
            return result;
        }

        public InventoryResult Restore(ContainerSnapshot snapshot) => Write(() =>
        {
            // DTO 归调用方持有。校验及提交用同一份副本，不受规则或 Core 回调修改原数组影响。
            if (snapshot == null) return SnapshotError("$");
            var copy = new ContainerSnapshot
            {
                SchemaVersion = snapshot.SchemaVersion, Mode = snapshot.Mode, Rule = snapshot.Rule,
                Capacity = snapshot.Capacity, Items = (ItemRecord[])snapshot.Items?.Clone(),
                Slots = (int[])snapshot.Slots?.Clone()
            };
            if (copy.Items != null)
                for (var i = 0; i < copy.Items.Length; i++)
                    copy.Items[i].Affixes = (ItemAffix[])copy.Items[i].Affixes?.Clone();
            var validation = ValidateSnapshot(copy, out var target, out var positions);
            if (!validation.Succeeded) return validation;

            var created = new List<int>(copy.Items.Length);
            var container = CreateCarrier(ContainerType, target);
            if (container == 0) return SnapshotError("Container", InventoryError.WriteFailed);
            foreach (var record in copy.Items)
            {
                var id = CreateItem(record.DefinitionKey, record.Count, record.Bound,
                    record.HasDurability ? record.Durability : (int?)null, record.Affixes);
                if (id == 0)
                {
                    DestroyUnpublished(created);
                    DestroyCarrier(container);
                    return SnapshotError($"Items[{created.Count}]", InventoryError.WriteFailed);
                }
                created.Add(id);
            }
            for (var i = 0; i < created.Count; i++)
                PublishItem(created[i], copy.Items[i].DefinitionKey, (container, positions[i]));
            if (IsEquipment(container))
                for (var i = 0; i < created.Count; i++)
                    Equipment(created[i], copy.Items[i].DefinitionKey, (container, positions[i]), true);
            return Notify(InventoryChange.ContainerRestored, container, 0, created.Count);
        });

        private InventoryResult ValidateSnapshot(ContainerSnapshot snapshot, out ContainerTrait target, out int[] positions)
        {
            target = null;
            positions = null;
            if (snapshot.SchemaVersion != 1 && snapshot.SchemaVersion != ContainerSnapshot.CurrentVersion)
                return SnapshotError("SchemaVersion", InventoryError.UnsupportedVersion);
            if (snapshot.Mode is not (ContainerMode.Unordered or ContainerMode.FixedSlots))
                return SnapshotError("Mode", InventoryError.InvalidContainer);
            if (snapshot.Items == null) return SnapshotError("Items");
            if (snapshot.Capacity <= 0 || snapshot.Items.Length > snapshot.Capacity)
                return SnapshotError("Capacity", InventoryError.CapacityExceeded);
            if (!ValidLayout(snapshot.Rule, snapshot.Mode, snapshot.Capacity))
                return SnapshotError("Rule", InventoryError.RuleRejected);
            var fixedSlots = snapshot.Mode == ContainerMode.FixedSlots;
            if (snapshot.Slots == null || snapshot.Slots.Length != (fixedSlots ? snapshot.Capacity : 0))
                return SnapshotError("Slots", InventoryError.InvalidSlot);
            positions = new int[snapshot.Items.Length];
            Array.Fill(positions, -1);
            for (var slot = 0; slot < snapshot.Slots.Length; slot++)
            {
                var index = snapshot.Slots[slot];
                if (index == -1) continue;
                if (index < 0 || index >= positions.Length || positions[index] != -1)
                    return SnapshotError($"Slots[{slot}]", InventoryError.InvalidSlot);
                positions[index] = slot;
            }
            target = new ContainerTrait { Mode = snapshot.Mode, Capacity = snapshot.Capacity, Rule = snapshot.Rule };
            for (var i = 0; i < snapshot.Items.Length; i++)
            {
                var record = snapshot.Items[i];
                if (fixedSlots && positions[i] == -1) return SnapshotError($"Items[{i}]", InventoryError.InvalidSlot);
                if (!TryDefinition(record.DefinitionKey, out var definition))
                    return SnapshotError($"Items[{i}].DefinitionKey", InventoryError.MissingDefinition);
                if (record.Count <= 0 || record.Count > definition.MaxStack)
                    return SnapshotError($"Items[{i}].Count", InventoryError.InvalidQuantity);
                if (snapshot.SchemaVersion == 1)
                {
                    if (record.HasDurability || record.Durability != 0 || record.Affixes?.Length > 0)
                        return SnapshotError($"Items[{i}]", InventoryError.InvalidDetails);
                    if (definition.MaxDurability > 0)
                    {
                        snapshot.Items[i].HasDurability = true;
                        snapshot.Items[i].Durability = definition.MaxDurability;
                    }
                }
                else if (!record.HasDurability && record.Durability != 0 ||
                    !ValidDetails(definition, record.HasDurability ? record.Durability : (int?)null, record.Affixes))
                    return SnapshotError($"Items[{i}]", InventoryError.InvalidDetails);
                if (!Accepts(target, positions[i], record.DefinitionKey, definition, record.Count))
                    return SnapshotError($"Items[{i}]", InventoryError.RuleRejected);
            }
            snapshot.SchemaVersion = ContainerSnapshot.CurrentVersion;
            return new InventoryResult(InventoryError.None);
        }

        private static InventoryResult SnapshotError(string path, InventoryError error = InventoryError.InvalidSnapshot) =>
            new(error, path: path);

        #endregion

        #region Core 写入与状态边界

        private InventoryResult Write(Func<InventoryResult> operation)
        {
            if (mWriting) return Error(InventoryError.Busy);
            if (mCarriers == null || Architecture.State != ArchitectureState.Initialized ||
                Architecture is not IArchitectureLifecycleCoordinator lifecycle || lifecycle.IsClosing || lifecycle.IsLifecycleTransitioning)
                return Error(InventoryError.Unavailable);
            mWriting = true;
            try
            {
                using var protection = lifecycle.ProtectExecution();
                return operation();
            }
            finally { mWriting = false; }
        }

        private InventoryResult Notify(InventoryChange change, int item, int other, int count)
        {
            ((IArchitectureLifecycleCoordinator)Architecture).SendProtectedEvent(new InventoryChanged(change, item, other, count));
            return new InventoryResult(InventoryError.None, count, item);
        }

        private bool TryDefinition(string key, out ItemDefinition definition)
        {
            definition = default;
            return ValidKey(key) && mDefinitions.TryGet(key, out definition) && definition.MaxStack > 0 && definition.MaxDurability >= 0;
        }

        private static bool ValidDetails(ItemDefinition definition, int? durability, ItemAffix[] affixes)
        {
            if (durability.HasValue != (definition.MaxDurability > 0) || durability < 0 || durability > definition.MaxDurability)
                return false;
            if (affixes != null)
                foreach (var affix in affixes)
                    if (!ValidKey(affix.Key)) return false;
            return true;
        }

        private static bool ValidKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            var separator = key.IndexOf(':');
            if (separator <= 0 || separator == key.Length - 1 || !DataPackId.TryParse(key.Substring(0, separator), out _)) return false;
            for (var i = separator + 1; i < key.Length; i++)
            {
                var category = CharUnicodeInfo.GetUnicodeCategory(key, i);
                if (key[i] == ':' || char.IsWhiteSpace(key[i]) || char.IsControl(key[i]) ||
                    category is UnicodeCategory.UppercaseLetter or UnicodeCategory.TitlecaseLetter) return false;
            }
            return true;
        }

        private bool ValidLayout(string rule, ContainerMode mode, int capacity) =>
            string.IsNullOrEmpty(rule) || (mEquipment.TryGetValue(rule, out var slots)
                ? mode == ContainerMode.FixedSlots && slots.Length == capacity : mRules.ContainsKey(rule));

        private bool IsEquipment(int container) => mEquipment.Count != 0 && mEquipment.ContainsKey(Container(container)?.Rule ?? "");

        private void Equipment(int item, string key, (int Container, int Slot) location, bool equipped)
        {
            if (location.Slot >= 0 && IsEquipment(location.Container))
                ((IArchitectureLifecycleCoordinator)Architecture).SendProtectedEvent(
                    new EquipmentChanged(item, key, location.Container, location.Slot, equipped));
        }

        private bool Accepts(ContainerTrait container, int slot, string key, ItemDefinition definition, int count)
        {
            if (container == null) return false;
            if (string.IsNullOrEmpty(container.Rule)) return true;
            if (mEquipment.TryGetValue(container.Rule, out var slots) &&
                (count != 1 || !definition.EquipmentSlots.Contains(slots[slot]))) return false;
            return !mRules.TryGetValue(container.Rule, out var rule) || rule(slot, key, definition, count);
        }

        private static bool Compatible(ItemView item, string key, bool bound) =>
            !item.HasDetails && item.Bound == bound && string.Equals(item.DefinitionKey, key, StringComparison.Ordinal);

        private ContainerTrait Container(int id) => mCarriers.GetTrait<ContainerTrait>(id);
        private int CreateItem(string key, int count, bool bound, int? durability = null, ItemAffix[] affixes = null) =>
            CreateCarrier(ItemType, new ItemTrait
            {
                Key = key, Count = count, Bound = bound, HasDurability = durability.HasValue,
                Durability = durability.GetValueOrDefault(), Affixes = affixes
            });

        private int CreateCarrier(string type, DataTrait trait)
        {
            var json = trait.ToJson();
            var id = mCarriers.CreateCarrier(type);
            if (id == 0) return 0;
            if (mCarriers.AddTrait(id, trait.GetType(), json)) return id;
            DestroyCarrier(id);
            return 0;
        }

        private void PublishItem(int item, string key, (int Container, int Slot) location)
        {
            Require(mByDefinition.Add(key, item));
            Attach(item, location);
        }

        private void Attach(int item, (int Container, int Slot) location)
        {
            Require(mContents.KeysOf(item).Count == 0);
            Require(mContents.Add(location.Container, item));
            if (location.Slot >= 0)
            {
                Require(mSlots.TryGetCarrier(location) == 0);
                Require(mSlots.Bind(item, location));
            }
        }

        private void Detach(int item, (int Container, int Slot) location)
        {
            if (location.Slot >= 0) Require(mSlots.Unbind(item));
            Require(mContents.Remove(location.Container, item));
        }

        private bool SetCount(int item, int count) => mCarriers.ModifyValue(item, typeof(ItemTrait), ItemTrait.CountKey,
            new[] { new CarrierModifier(CarrierModifierOperation.FinalOverride, count) });

        private bool ApplyCounts(IReadOnlyList<CountChange> changes)
        {
            for (var i = 0; i < changes.Count; i++)
            {
                if (SetCount(changes[i].Item, changes[i].After)) continue;
                for (var j = i - 1; j >= 0; j--) Require(SetCount(changes[j].Item, changes[j].Before));
                return false;
            }
            return true;
        }

        private void DestroyUnpublished(IEnumerable<int> items)
        {
            foreach (var item in items) DestroyCarrier(item);
        }

        private void DestroyCarrier(int id) => Require(mCarriers.DestroyCarrier(id));
        private static InventoryResult Error(InventoryError error) => new(error);
        private static void Require(bool condition)
        {
            if (!condition) throw new InvalidOperationException("An inventory commit invariant was violated.");
        }

        private readonly struct CountChange
        {
            internal CountChange(int item, int before, int after) => (Item, Before, After) = (item, before, after);
            internal readonly int Item;
            internal readonly int Before;
            internal readonly int After;
        }

        [Serializable]
        internal sealed class ItemTrait : DataTrait, ICarrierNumericTrait
        {
            internal const string CountKey = "count";
            public string Key;
            public int Count;
            public bool Bound;
            public bool HasDurability;
            public int Durability;
            public ItemAffix[] Affixes;

            public bool TryGetValue(string key, out double value)
            {
                value = key == CountKey ? Count : 0;
                return key == CountKey;
            }

            public bool TrySetValue(string key, double value)
            {
                if (key != CountKey || !(value >= 1 && value <= int.MaxValue) || value != Math.Truncate(value)) return false;
                Count = (int)value;
                return true;
            }
        }

        [Serializable]
        internal sealed class ContainerTrait : DataTrait
        {
            public ContainerMode Mode;
            public int Capacity;
            public string Rule;
        }

        #endregion
    }
}
