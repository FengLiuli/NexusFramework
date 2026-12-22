using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;

namespace NexusFramework.Config
{
    /// <summary>稳定的业务身份。两个表即使包含相同的行键，也不会共享定义。</summary>
    public readonly struct PresetKey : IEquatable<PresetKey>
    {
        public readonly string Table;
        public readonly string Row;

        public PresetKey(string table, string row)
        {
            if (!DataPackConventions.IsValidTableName(table)) throw new ArgumentException("Invalid table.", nameof(table));
            if (!IsValidRow(row)) throw new ArgumentException("A full row key is required.", nameof(row));
            Table = table;
            Row = row;
        }

        private static bool IsValidRow(string row)
        {
            int separator = row?.IndexOf(':') ?? -1;
            return separator > 0 && DataPackId.TryParse(row.Substring(0, separator), out var owner) &&
                DataPackConventions.TryGetRowOwner(row, owner, out _);
        }

        public static bool TryCreate(string table, string row, out PresetKey key)
        {
            key = default;
            if (!DataPackConventions.IsValidTableName(table) || !IsValidRow(row)) return false;
            key = new PresetKey(table, row);
            return true;
        }

        public bool Equals(PresetKey other) => Table == other.Table && Row == other.Row;
        public override bool Equals(object obj) => obj is PresetKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Table, Row);
        public override string ToString() => $"{Table}/{Row}";
    }

    public enum MissingPresetPolicy
    {
        RejectCatalog,
        OmitDependent
    }

    /// <summary>在合表后建立一个版本。每次构建新版本时使用新的构建器，避免保留已废除的行。</summary>
    public sealed class PresetBuilder
    {
        private readonly Dictionary<PresetKey, Dictionary<Type, string>> definitions = new();
        private readonly Dictionary<PresetKey, List<PresetKey>> dependents = new();

        /// <summary>按行投影一类 Trait。可以再次映射同一表以扩展或替换该类型。</summary>
        public void Map<TRow>(string table, ITableReader<TRow> reader, Func<TRow, string> keyOf,
            Func<TRow, IDataTrait> project)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader), $"Missing table '{table}'.");
            if (keyOf == null) throw new ArgumentNullException(nameof(keyOf));
            if (project == null) throw new ArgumentNullException(nameof(project));
            var rows = new List<TRow>(reader.Count);
            reader.CopyRowsTo(rows);
            foreach (var row in rows)
                Set(new PresetKey(table, keyOf(row)), project(row));
        }

        /// <summary>项目、Mod 与动态定义共用同一入口。登记时保存数据描述，后续修改输入不影响结果。</summary>
        public void Set(PresetKey key, IDataTrait trait)
        {
            if (key.Table == null) throw new ArgumentException("Missing preset key.", nameof(key));
            if (trait == null) throw new ArgumentNullException(nameof(trait));
            var data = trait.ToJson();
            if (string.IsNullOrEmpty(data)) throw new ArgumentException("Missing trait data.", nameof(trait));
            if (!definitions.TryGetValue(key, out var traits))
                definitions.Add(key, traits = new Dictionary<Type, string>());
            traits[trait.GetType()] = data;
        }

        /// <summary>只在组合阶段声明依赖。普通查询不触发修复或创建。</summary>
        public void Require(PresetKey from, PresetKey target)
        {
            if (from.Table == null || target.Table == null) throw new ArgumentException("Missing preset key.");
            if (!dependents.TryGetValue(target, out var list)) dependents.Add(target, list = new List<PresetKey>());
            list.Add(from);
        }

        public PresetCatalog Build(ICarrierService carriers, MissingPresetPolicy policy)
        {
            if (carriers == null) throw new ArgumentNullException(nameof(carriers));
            if (policy != MissingPresetPolicy.RejectCatalog && policy != MissingPresetPolicy.OmitDependent)
                throw new ArgumentOutOfRangeException(nameof(policy));

            var available = new HashSet<PresetKey>(definitions.Keys);
            var missing = new Queue<PresetKey>();
            foreach (var key in dependents.Keys)
                if (!available.Contains(key)) missing.Enqueue(key);
            while (missing.Count > 0)
            {
                var key = missing.Dequeue();
                if (!dependents.TryGetValue(key, out var list)) continue;
                foreach (var from in list)
                {
                    if (!available.Remove(from)) continue;
                    if (policy == MissingPresetPolicy.RejectCatalog)
                        throw new InvalidOperationException($"Preset '{from}' requires unavailable '{key}'.");
                    missing.Enqueue(from);
                }
            }

            var catalog = new PresetCatalog(carriers);
            try
            {
                // 表视图不承诺遍历顺序。同一组输入按完整键发布，插入行后仍须重新查键。
                var keys = new List<PresetKey>(available);
                keys.Sort((left, right) =>
                {
                    int table = string.CompareOrdinal(left.Table, right.Table);
                    return table != 0 ? table : string.CompareOrdinal(left.Row, right.Row);
                });
                foreach (var key in keys) catalog.Add(key, definitions[key]);
                return catalog;
            }
            catch
            {
                catalog.Dispose();
                throw;
            }
        }
    }

    /// <summary>目录拥有只读约定下的预设载体。释放目录不销毁已初始化的实例。</summary>
    public sealed class PresetCatalog : IDisposable
    {
        private readonly ICarrierService carriers;
        private readonly Dictionary<PresetKey, int> presets = new();
        private readonly Dictionary<int, PresetKey> keys = new();

        internal PresetCatalog(ICarrierService carriers) => this.carriers = carriers;

        public int Count => presets.Count;
        public bool TryGet(PresetKey key, out int carrier) => presets.TryGetValue(key, out carrier);
        public bool TryGetKey(int carrier, out PresetKey key) => keys.TryGetValue(carrier, out key);

        public T Read<T>(PresetKey key) where T : class, IDataTrait =>
            TryGet(key, out int carrier) ? carriers.GetTrait<T>(carrier) : null;

        internal void Add(PresetKey key, Dictionary<Type, string> traits)
        {
            int id = Create("config:preset", traits);
            if (id == 0) throw new InvalidOperationException($"Cannot build preset '{key}'.");
            presets.Add(key, id);
            keys.Add(id, key);
        }

        /// <summary>仅对可用预设调用映射。映射完成后才创建实例，挂载失败回收整个新载体。</summary>
        public bool TryCreate(PresetKey key, string type, Func<int, IEnumerable<IDataTrait>> initialize, out int id)
        {
            id = 0;
            if (initialize == null) throw new ArgumentNullException(nameof(initialize));
            if (!TryGet(key, out int preset)) return false;
            var mapped = initialize(preset);
            if (mapped == null) return false;
            var traits = new Dictionary<Type, string>();
            foreach (var trait in mapped)
            {
                if (trait == null) return false;
                var data = trait.ToJson();
                if (string.IsNullOrEmpty(data) || !traits.TryAdd(trait.GetType(), data)) return false;
            }
            if (traits.Count == 0 || !presets.ContainsKey(key)) return false;
            id = Create(type, traits);
            return id > 0;
        }

        private int Create(string type, Dictionary<Type, string> traits)
        {
            int id = carriers.CreateCarrier(type);
            if (id <= 0) return 0;
            bool complete = false;
            try
            {
                foreach (var entry in traits)
                    if (!carriers.AddTrait(id, entry.Key, entry.Value)) return 0;
                complete = true;
                return id;
            }
            finally
            {
                if (!complete) carriers.DestroyCarrier(id);
            }
        }

        public void Dispose()
        {
            var owned = new List<int>(keys.Keys);
            keys.Clear();
            presets.Clear();
            foreach (int id in owned) carriers.DestroyCarrier(id);
        }
    }
}
