using System;
using System.Collections.Generic;
using NexusFramework.Config;

namespace NexusFramework.Inventory
{
    public readonly struct ItemDefinition
    {
        public ItemDefinition(int maxStack, string category, int maxDurability = 0, string useEffect = null,
            string[] equipmentSlots = null, string nameKey = null, string descriptionKey = null,
            string iconKey = null, string[] tags = null, bool perUnitAffixes = false)
        {
            PerUnitAffixes = perUnitAffixes;
            MaxStack = maxStack;
            Category = category;
            MaxDurability = maxDurability;
            UseEffect = useEffect;
            EquipmentSlots = Array.AsReadOnly((string[])equipmentSlots?.Clone() ?? Array.Empty<string>());
            NameKey = nameKey;
            DescriptionKey = descriptionKey;
            IconKey = iconKey;
            Tags = Array.AsReadOnly((string[])tags?.Clone() ?? Array.Empty<string>());
        }
        public bool PerUnitAffixes { get; }
        public int MaxDurability { get; }
        public string UseEffect { get; }
        public IReadOnlyList<string> EquipmentSlots { get; }
        public string NameKey { get; }
        public string DescriptionKey { get; }
        public string IconKey { get; }
        public IReadOnlyList<string> Tags { get; }
        public int MaxStack { get; }
        public string Category { get; }
    }

    public interface IItemDefinitionProvider
    {
        bool TryGet(string key, out ItemDefinition definition);
    }

    public sealed class ConfigItemDefinitionProvider<TRow> : IItemDefinitionProvider
    {
        private readonly ITableReader<TRow> mTable;
        private readonly Func<TRow, ItemDefinition> mMap;

        public ConfigItemDefinitionProvider(ITableReader<TRow> table, Func<TRow, ItemDefinition> map)
        {
            mTable = table;
            mMap = map ?? throw new ArgumentNullException(nameof(map));
        }

        public bool TryGet(string key, out ItemDefinition definition)
        {
            definition = default;
            if (mTable == null || !mTable.TryGet(key, out var row)) return false;
            definition = mMap(row);
            return true;
        }
    }

    public enum ContainerMode { Unordered, FixedSlots }
    public enum InventoryError
    {
        None, Unavailable, Busy, InvalidItem, InvalidContainer, InvalidSlot, InvalidQuantity,
        MissingDefinition, CapacityExceeded, SlotOccupied, RuleRejected, IncompatibleStack,
        ContainerNotEmpty, SamePosition, WriteFailed, InvalidSnapshot, UnsupportedVersion, UnsupportedTrait, NotUsable, InvalidDetails
    }

    public enum InventoryChange { Added, Removed, Split, Merged, Moved, Swapped, Destroyed, ContainerDestroyed, ContainerRestored, Used }

    [Serializable]
    public struct ItemAffix
    {
        public string Key;
        public int Value;
    }

    [Serializable]
    public struct ItemRecord
    {
        public string DefinitionKey;
        public int Count;
        public bool Bound;
        public bool HasDurability;
        public int Durability;
        public ItemAffix[] Affixes;
    }

    [Serializable]
    public sealed class ContainerSnapshot
    {
        public const int CurrentVersion = 2;
        public int SchemaVersion;
        public ContainerMode Mode;
        public int Capacity;
        public string Rule;
        public ItemRecord[] Items;
        // 无序容器为空数组；固定槽存记录下标，空槽为 -1。
        public int[] Slots;
    }

    public interface IItemSnapshotSerializer
    {
        InventoryResult Serialize(int container, out string payload);
        InventoryResult Deserialize(string payload, out ContainerSnapshot snapshot);
    }

    public readonly struct InventoryResult
    {
        internal InventoryResult(InventoryError error, int affectedQuantity = 0, int handle = 0, string path = null) =>
            (Error, AffectedQuantity, Handle, ErrorPath) = (error, affectedQuantity, handle, path);
        public string ErrorPath { get; }
        public bool Succeeded => Error == InventoryError.None;
        public InventoryError Error { get; }
        public int AffectedQuantity { get; }
        // 获得取第一个受影响堆；创建/拆分取新句柄，移除/销毁可能返回已失效句柄。
        public int Handle { get; }
    }

    public readonly struct InventoryChanged
    {
        internal InventoryChanged(InventoryChange change, int handle, int other, int quantity) =>
            (Change, Handle, Other, Quantity) = (change, handle, other, quantity);
        public InventoryChange Change { get; }
        public int Handle { get; }
        public int Other { get; }
        public int Quantity { get; }
    }

    public readonly struct EquipmentChanged
    {
        internal EquipmentChanged(int item, string key, int container, int slot, bool equipped) =>
            (Item, DefinitionKey, Container, Slot, Equipped) = (item, key, container, slot, equipped);
        public int Item { get; }
        public string DefinitionKey { get; }
        public int Container { get; }
        public int Slot { get; }
        public bool Equipped { get; }
    }

    public sealed class UseReservation
    {
        internal UseReservation(int item, int count, string effect) => (Item, Quantity, EffectKey) = (item, count, effect);
        public int Item { get; }
        public int Quantity { get; }
        public string EffectKey { get; }
    }

    public readonly struct ItemUsed
    {
        internal ItemUsed(int item, string key, string effect, int quantity, bool confirmed) =>
            (Item, DefinitionKey, EffectKey, Quantity, Confirmed) = (item, key, effect, quantity, confirmed);
        public bool Confirmed { get; }
        public int Item { get; }
        public string DefinitionKey { get; }
        public string EffectKey { get; }
        public int Quantity { get; }
    }

    public readonly struct ItemView
    {
        internal ItemView(string definitionKey, int count, bool bound, int? durability, ItemAffix[] affixes)
        {
            (DefinitionKey, Count, Bound, Durability) = (definitionKey, count, bound, durability);
            Affixes = affixes ?? Array.Empty<ItemAffix>();
        }
        public int? Durability { get; }
        public IReadOnlyList<ItemAffix> Affixes { get; }
        internal bool HasDetails => Durability.HasValue || Affixes.Count != 0;
        public string DefinitionKey { get; }
        public int Count { get; }
        public bool Bound { get; }
    }

    /// <summary>只读约束；不得写 Core 或修改本次操作使用的定义。</summary>
    public delegate bool ContainerRule(int slot, string key, ItemDefinition definition, int count);

    public interface IInventoryService : IService, IItemSnapshotSerializer
    {
        InventoryResult Restore(ContainerSnapshot snapshot);
        InventoryResult CreateContainer(ContainerMode mode, int capacity, string rule = null);
        InventoryResult Add(int container, string definitionKey, int count, bool bound = false, int slot = -1,
            int? durability = null, ItemAffix[] affixes = null);
        InventoryResult Use(int item, int count = 1);
        InventoryResult ReserveUse(int item, out UseReservation reservation, int count = 1);
        InventoryResult ResolveUse(UseReservation reservation, bool succeeded);
        InventoryResult Remove(int item, int count);
        InventoryResult Split(int item, int count, int container, int slot = -1);
        InventoryResult Merge(int source, int target, int count);
        InventoryResult Move(int item, int container, int slot = -1);
        InventoryResult Swap(int left, int right);
        InventoryResult DestroyItem(int item);
        InventoryResult DestroyContainer(int container, bool discardContents = false);
        bool TryGetItem(int item, out ItemView view);
        bool TryGetLocation(int item, out (int Container, int Slot) location);
        int GetSlotItem(int container, int slot);
        int CopyItems(int container, List<int> buffer);
        int CopyByDefinition(string definitionKey, List<int> buffer);
        IReadOnlyCollection<int> GetItems(int container);
        IReadOnlyCollection<int> GetByDefinition(string definitionKey);
    }
}
