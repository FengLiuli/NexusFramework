using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace NexusFramework.Localization
{
    public readonly struct LanguageChangedEvent
    {
        public readonly string OldLanguage, NewLanguage;
        public LanguageChangedEvent(string previous, string current) => (OldLanguage, NewLanguage) = (previous, current);
    }

    public readonly struct TextHit
    {
        public readonly string Text, Language, SourcePackId, TableId;
        internal TextHit(string text, string language, string source, string table) =>
            (Text, Language, SourcePackId, TableId) = (text, language, source, table);
    }

    public interface ILocalizationReader
    {
        string Language { get; }
        string DefaultLanguage { get; }
        event Action<LanguageChangedEvent> LanguageChanged;
        string Get(string key);
        bool TryGet(string key, out string text);
        bool Has(string key);
        string Format(string key, params object[] args);
        bool TryResolve(string key, out TextHit hit);
    }

    public interface ILocalizationRegistry
    {
        void ReplaceSource(string sourcePackId, IEnumerable<string> targets, int priority, string language,
            IReadOnlyDictionary<string, string> texts);
        void ReplaceTable(string sourcePackId, string tableId, IEnumerable<string> targets, int priority,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> columns);
        bool RemoveTable(string sourcePackId, string tableId);
        bool RemoveSource(string sourcePackId);
        void SetPackEnabled(string packId, bool enabled);
    }

    public static class LocalizationRules
    {
        private static readonly Regex Pack = new(@"\A(?:core|[a-z0-9_-]+(?:\.[a-z0-9_-]+)+)\z");
        private static readonly Regex Tag = new(@"\A([a-zA-Z]{2})(?:[-_]([a-zA-Z]{4}))?(?:[-_]([a-zA-Z]{2}|[0-9]{3}))?\z");
        // ISO 639-1，固定清单使标签验证不依赖宿主安装的区域设置。
        private static readonly HashSet<string> Languages = new((
            "aa ab ae af ak am an ar as av ay az ba be bg bh bi bm bn bo br bs ca ce ch co cr cs cu cv cy da de dv dz " +
            "ee el en eo es et eu fa ff fi fj fo fr fy ga gd gl gn gu gv ha he hi ho hr ht hu hy hz ia id ie ig ii ik " +
            "io is it iu ja jv ka kg ki kj kk kl km kn ko kr ks ku kv kw ky la lb lg li ln lo lt lu lv mg mh mi mk ml " +
            "mn mr ms mt my na nb nd ne ng nl nn no nr nv ny oc oj om or os pa pi pl ps pt qu rm rn ro ru rw sa sc sd " +
            "se sg si sk sl sm sn so sq sr ss st su sv sw ta te tg th ti tk tl tn to tr ts tt tw ty ug uk ur uz ve vi " +
            "vo wa wo xh yi yo za zh zu").Split(' '));

        public static string NormalizeLanguage(string tag)
        {
            var match = Tag.Match(tag ?? string.Empty);
            var language = match.Groups[1].Value.ToLowerInvariant();
            if (!match.Success || !Languages.Contains(language))
                throw new ArgumentException($"Unsupported language '{tag}'; expected language[-Script][-REGION].");
            var script = match.Groups[2].Value;
            if (script.Length != 0) language += "-" + char.ToUpperInvariant(script[0]) + script.Substring(1).ToLowerInvariant();
            var region = match.Groups[3].Value;
            return region.Length == 0 ? language : language + "-" + region.ToUpperInvariant();
        }

        public static void ValidatePack(string id)
        {
            if (id == null || id.Length > 64 || !Pack.IsMatch(id))
                throw new ArgumentException($"Invalid pack '{id}'; expected core or a dotted pack ID.");
        }

        public static void ValidateTable(string source, string table)
        {
            ValidatePack(source);
            if (table == null || !table.StartsWith(source + ":", StringComparison.Ordinal))
                throw new ArgumentException($"Invalid table '{table}'; expected '{source}:<table>'.");
            ValidateKey(table, new[] { source });
        }

        public static string ValidateKey(string key, string[] targets)
        {
            var split = key?.IndexOf(':') ?? -1;
            if (split <= 0 || split == key.Length - 1) throw InvalidKey(key);
            for (var i = split + 1; i < key.Length; i++)
            {
                var c = key[i];
                if (c < 128)
                {
                    if (c <= ' ' || c == 127 || c == ':' || c >= 'A' && c <= 'Z') throw InvalidKey(key);
                    continue;
                }
                var category = CharUnicodeInfo.GetUnicodeCategory(key, i);
                if (char.IsWhiteSpace(c) || char.IsControl(c) || category == UnicodeCategory.UppercaseLetter ||
                    category == UnicodeCategory.TitlecaseLetter) throw InvalidKey(key);
            }
            foreach (var target in targets)
                if (target.Length == split && string.CompareOrdinal(key, 0, target, 0, split) == 0) return target;
            throw new ArgumentException($"Unexpected key '{key}'; expected targets: {string.Join(", ", targets)}.");
        }

        private static ArgumentException InvalidKey(string key) => new($"Invalid key '{key}'; expected lowercase pack:local-key.");
    }

    /// <summary>主线程目录。注册时复制输入，按优先级稳定排序；构建完成后才替换可见视图。</summary>
    public sealed class LocalizationCatalog : ILocalizationReader, ILocalizationRegistry
    {
        // 同序宽表只验证和索引一次完整键，各语言仅保留独立文本数组。
        private sealed class RowIndex
        {
            private readonly (int Hash, int Row)[] mSlots;
            public readonly string[] Keys, Owners;
            public readonly HashSet<string> Targets = new();

            public RowIndex(string[] keys, string[] allowed)
            {
                Keys = keys;
                Owners = new string[keys.Length];
                // 快照不删除行，行号加一保留零为空槽；最多半满保证未命中探测能停下。
                var capacity = 1;
                while (capacity / 2 < keys.Length) capacity = checked(capacity * 2);
                mSlots = new (int, int)[capacity];
                for (var i = 0; i < keys.Length; i++)
                {
                    Owners[i] = LocalizationRules.ValidateKey(keys[i], allowed);
                    Targets.Add(Owners[i]);
                    var slot = FindSlot(keys[i], out var hash);
                    if (mSlots[slot].Row != 0) throw new ArgumentException($"DuplicateKey '{keys[i]}'.");
                    mSlots[slot] = (hash, i + 1);
                }
            }

            private int FindSlot(string key, out int hash)
            {
                if (key == null) throw new ArgumentNullException(nameof(key));
                hash = key.GetHashCode();
                var slot = hash & (mSlots.Length - 1);
                while (mSlots[slot].Row != 0 && (mSlots[slot].Hash != hash || Keys[mSlots[slot].Row - 1] != key))
                    if (++slot == mSlots.Length) slot = 0;
                return slot;
            }

            public bool TryGetPosition(string key, out int index)
            {
                index = mSlots[FindSlot(key, out _)].Row - 1;
                return index >= 0;
            }
        }

        private sealed class Layer
        {
            public string Source, Table, Language;
            public int Priority;
            public RowIndex Rows;
            public string[] Values;
        }

        private sealed class View
        {
            public Layer Single;
            public Dictionary<string, (Layer Origin, string Text)> Merged;
        }

        private List<Layer> mLayers = new();
        private HashSet<string> mDisabled = new();
        private Dictionary<string, View> mViews = new();
        private View[] mChain = Array.Empty<View>();
        private readonly HashSet<(string Key, string Language)> mMissing = new();
        public string Language { get; private set; }
        public string DefaultLanguage { get; private set; }
        public event Action<LanguageChangedEvent> LanguageChanged;

        public LocalizationCatalog(string gameDefault = null, string baseDefault = null)
        {
            Language = DefaultLanguage = LocalizationRules.NormalizeLanguage(gameDefault ?? baseDefault ?? "en");
        }

        #region 注册与撤销
        public void ReplaceSource(string sourcePackId, IEnumerable<string> targets, int priority, string language,
            IReadOnlyDictionary<string, string> texts) => Replace(sourcePackId, null, targets, priority,
                new Dictionary<string, IReadOnlyDictionary<string, string>> { [language] = texts });

        public void ReplaceTable(string sourcePackId, string tableId, IEnumerable<string> targets, int priority,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> columns)
        {
            LocalizationRules.ValidateTable(sourcePackId, tableId);
            Replace(sourcePackId, tableId, targets, priority, columns);
        }

        private void Replace(string source, string table, IEnumerable<string> targets, int priority,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> columns)
        {
            LocalizationRules.ValidatePack(source);
            var allowed = targets.ToArray();
            if (allowed.Length == 0) throw new ArgumentException("Expected at least one target.");
            foreach (var id in allowed) LocalizationRules.ValidatePack(id);
            if (columns == null || columns.Count == 0) throw new ArgumentException("Expected at least one language.");
            var pending = new List<Layer>();
            var languages = new HashSet<string>();
            foreach (var column in columns)
            {
                var language = LocalizationRules.NormalizeLanguage(column.Key);
                if (!languages.Add(language)) throw new ArgumentException($"Duplicate language '{language}'.");
                if (column.Value == null) throw new ArgumentException($"Missing entries for '{language}'.");
                var values = new string[column.Value.Count];
                var shared = pending.Count == 0 ? null : pending[0].Rows;
                var keys = shared?.Keys.Length == values.Length ? null : new string[values.Length];
                var index = 0;
                foreach (var pair in column.Value)
                {
                    // 不能假设各语言字典等长、枚举顺序相同；首次分歧时复制已匹配前缀。
                    if (keys == null && shared.Keys[index] != pair.Key)
                    {
                        keys = new string[values.Length];
                        Array.Copy(shared.Keys, keys, index);
                    }
                    if (keys != null) keys[index] = pair.Key;
                    values[index++] = pair.Value;
                }
                if (index != values.Length) throw new ArgumentException($"Inconsistent entry count for '{language}'.");
                var rows = keys == null ? shared : new RowIndex(keys, allowed);
                pending.Add(new Layer { Source = source, Table = table, Priority = priority, Language = language, Rows = rows, Values = values });
            }

            var next = new List<Layer>(mLayers);
            next.RemoveAll(layer => layer.Source == source && (table == null ? languages.Contains(layer.Language) : layer.Table == table));
            if (table != null)
                foreach (var other in next)
                {
                    if (other.Source != source) continue;
                    foreach (var layer in pending)
                    {
                        if (other.Table == null && other.Language != layer.Language) continue;
                        foreach (var key in layer.Rows.Keys)
                            if (other.Rows.TryGetPosition(key, out _))
                                throw new ArgumentException($"DuplicateKey '{key}' in '{table}'; already owned by '{other.Table ?? source}'.");
                    }
                }
            next.AddRange(pending);
            Publish(next.OrderBy(layer => layer.Priority).ToList(), mDisabled);
        }

        public bool RemoveTable(string sourcePackId, string tableId)
        {
            LocalizationRules.ValidateTable(sourcePackId, tableId);
            return Remove(layer => layer.Source == sourcePackId && layer.Table == tableId);
        }

        public bool RemoveSource(string sourcePackId)
        {
            LocalizationRules.ValidatePack(sourcePackId);
            return Remove(layer => layer.Source == sourcePackId);
        }

        private bool Remove(Predicate<Layer> matches)
        {
            var next = new List<Layer>(mLayers);
            if (next.RemoveAll(matches) == 0) return false;
            Publish(next, mDisabled);
            return true;
        }

        public void SetPackEnabled(string packId, bool enabled)
        {
            LocalizationRules.ValidatePack(packId);
            var disabled = new HashSet<string>(mDisabled);
            if (!(enabled ? disabled.Remove(packId) : disabled.Add(packId))) return;
            // 未加载的包也要记住禁用状态，但不能因此重建无关语言索引。
            if (mLayers.Any(layer => layer.Source == packId || layer.Rows.Targets.Contains(packId)))
                Publish(mLayers, disabled);
            else mDisabled = disabled;
        }
        #endregion

        #region 预合并与语言链
        private void Publish(List<Layer> layers, HashSet<string> disabled)
        {
            // 完整键已经编码目标；各目标的字典合放在同语言索引，热路径无需拆串。
            var views = new Dictionary<string, View>();
            foreach (var group in layers.Where(item => !disabled.Contains(item.Source) &&
                         !item.Rows.Targets.IsSubsetOf(disabled)).GroupBy(item => item.Language))
            {
                var first = group.First();
                if (group.Count() == 1 && !first.Rows.Targets.Overlaps(disabled))
                {
                    views.Add(group.Key, new View { Single = first });
                    continue;
                }
                var merged = new Dictionary<string, (Layer, string)>(first.Values.Length, StringComparer.Ordinal);
                foreach (var layer in group)
                {
                    var filter = layer.Rows.Targets.Overlaps(disabled);
                    for (var i = 0; i < layer.Values.Length; i++)
                    {
                        var text = layer.Values[i];
                        if (string.IsNullOrEmpty(text) || filter && disabled.Contains(layer.Rows.Owners[i])) continue;
                        merged[layer.Rows.Keys[i]] = (layer, text);
                    }
                }
                views.Add(group.Key, new View { Merged = merged });
            }
            mLayers = layers;
            mDisabled = disabled;
            mViews = views;
            RebuildChain();
        }

        private void RebuildChain()
        {
            var chain = new List<View>();
            var tag = Language;
            while (true)
            {
                if (mViews.TryGetValue(tag, out var view)) chain.Add(view);
                var index = tag.LastIndexOf('-');
                if (index < 0) break;
                tag = tag.Substring(0, index);
            }
            if (mViews.TryGetValue(DefaultLanguage, out var fallback) && !chain.Contains(fallback)) chain.Add(fallback);
            mChain = chain.ToArray();
        }

        public void SetLanguage(string tag)
        {
            var normalized = LocalizationRules.NormalizeLanguage(tag);
            if (normalized == Language) return;
            var previous = Language;
            Language = normalized;
            RebuildChain();
            LanguageChanged?.Invoke(new LanguageChangedEvent(previous, Language));
        }

        public void SetDefaultLanguage(string tag)
        {
            DefaultLanguage = LocalizationRules.NormalizeLanguage(tag);
            RebuildChain();
        }
        #endregion

        #region 查询
        public bool TryResolve(string key, out TextHit hit)
        {
            var layer = Find(key, out var text);
            if (layer == null)
            {
                hit = default;
                return false;
            }
            hit = new TextHit(text, layer.Language, layer.Source, layer.Table);
            return true;
        }

        private Layer Find(string key, out string text)
        {
            foreach (var view in mChain)
            {
                var layer = view.Single;
                if (layer != null)
                {
                    if (layer.Rows.TryGetPosition(key, out var index) && !string.IsNullOrEmpty(text = layer.Values[index]))
                        return layer;
                }
                else if (view.Merged.TryGetValue(key, out var hit))
                {
                    text = hit.Text;
                    return hit.Origin;
                }
            }
            text = null;
            return null;
        }

        public bool TryGet(string key, out string text) => Find(key, out text) != null;
        public bool Has(string key) => TryGet(key, out _);
        /// <summary>返回命中文本；未命中时记录缺失并返回原键。</summary>
        public string Get(string key) => TryGet(key, out var text) ? text : RecordMissing(key);

        /// <summary>仅格式化命中的翻译；缺失键原样返回，不作为模板处理。</summary>
        public string Format(string key, params object[] args) =>
            TryGet(key, out var text) ? string.Format(text, args) : RecordMissing(key);

        /// <summary>按查询时的语言去重记录缺失，并将原键交给调用方回退。</summary>
        private string RecordMissing(string key)
        {
            mMissing.Add((key, Language));
            return key;
        }

        public (string Key, string Language)[] DrainMissing()
        {
            var report = mMissing.ToArray();
            mMissing.Clear();
            return report;
        }
        #endregion
    }
}
