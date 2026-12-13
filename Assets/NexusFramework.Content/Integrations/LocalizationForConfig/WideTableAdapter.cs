using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NexusFramework.Config;
using NexusFramework.Localization;

namespace NexusFramework.LocalizationForConfig
{
    /// <summary>宿主声明完整列集合。无语言的列仅供识别忽略项，不自动推断映射。</summary>
    public readonly struct TextColumn<TRow>
    {
        public readonly string Name, Language;
        public readonly Func<TRow, string> Read;
        public TextColumn(string name, string language = null, Func<TRow, string> read = null) =>
            (Name, Language, Read) = (name, language, read);
    }

    public sealed class WideTableResult
    {
        public string SourcePackId { get; internal set; }
        public string TableId { get; internal set; }
        public string TableName { get; internal set; }
        public int RowCount { get; internal set; }
        public bool Success => Error == null;
        public string Error { get; internal set; }
        public IReadOnlyDictionary<string, int> Counts { get; internal set; }
        public IReadOnlyList<string> IgnoredColumns { get; internal set; }
        public IReadOnlyList<string> Warnings { get; internal set; }
        public IReadOnlyList<TranslationCoverage> Coverage { get; internal set; }
        public IReadOnlyList<string> OrphanKeys { get; internal set; }
        public IReadOnlyList<string> PendingTargets { get; internal set; }
    }

    public readonly struct TranslationCoverage
    {
        public readonly string SourcePackId, TableId, Target, Language;
        public readonly int Provided, Total;
        public double Fraction => Total == 0 ? 0 : (double)Provided / Total;
        internal TranslationCoverage(string source, string table, string target, string language, int provided, int total) =>
            (SourcePackId, TableId, Target, Language, Provided, Total) = (source, table, target, language, provided, total);
    }

    public sealed class WideTableAdapter
    {
        private readonly ILocalizationRegistry mRegistry;
        private readonly Dictionary<string, Func<string, bool>> mTargets = new();
        private static readonly Regex Identifier = new(@"\A[_\p{L}\p{Nl}][_\p{L}\p{Nl}\p{Nd}\p{Pc}\p{Mn}\p{Mc}\p{Cf}]*\z");
        private static readonly HashSet<string> Keywords = new((
            "abstract as base bool break byte case catch char checked class const continue decimal default delegate do double " +
            "else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is " +
            "lock long namespace new null object operator out override params private protected public readonly ref return " +
            "sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked " +
            "unsafe ushort using virtual void volatile while").Split(' '));

        public WideTableAdapter(ILocalizationRegistry registry) => mRegistry = registry ?? throw new ArgumentNullException(nameof(registry));

        /// <summary>按目标绑定有效行视图；传空解除绑定。仅在生成本次报告时读取。</summary>
        public void BindTarget<TRow>(string target, ITableReader<TRow> view)
        {
            LocalizationRules.ValidatePack(target);
            if (view == null) mTargets.Remove(target);
            else mTargets[target] = view.Contains;
        }

        public WideTableResult Register<TRow>(string sourcePackId, string tableId, string tableName,
            IEnumerable<string> targets, int priority, ITableReader<TRow> view, Func<TRow, string> keyOf,
            params TextColumn<TRow>[] columns)
        {
            var warnings = new List<string>();
            var ignored = new List<string>();
            var counts = new Dictionary<string, int>();
            var coverage = new List<TranslationCoverage>();
            var orphans = new List<string>();
            var pending = new List<string>();
            var result = new WideTableResult
            {
                SourcePackId = sourcePackId, TableId = tableId, TableName = tableName,
                Counts = counts, Warnings = warnings, IgnoredColumns = ignored, Coverage = coverage,
                OrphanKeys = orphans, PendingTargets = pending
            };
            var groups = new Dictionary<string, List<string>>();
            var context = "schema";
            try
            {
                LocalizationRules.ValidateTable(sourcePackId, tableId);
                if (string.IsNullOrWhiteSpace(tableName) || view == null || keyOf == null || columns == null)
                    throw new ArgumentException("Expected a table name, view, ID selector and columns.");
                var allowed = targets.ToArray();
                foreach (var target in allowed) LocalizationRules.ValidatePack(target);
                var rows = new List<TRow>();
                view.CopyRowsTo(rows);
                result.RowCount = rows.Count;
                var names = new HashSet<string> { "ID", "is_void" };
                var data = new Dictionary<string, IReadOnlyDictionary<string, string>>();
                var mapped = new List<(TextColumn<TRow> Column, string Language, Dictionary<string, string> Entries)>();
                foreach (var column in columns)
                {
                    context = $"column '{column.Name}'";
                    if (column.Name == null || !Identifier.IsMatch(column.Name) || Keywords.Contains(column.Name) || !names.Add(column.Name))
                        throw new ArgumentException("Expected a unique, non-reserved C# column identifier.");
                    if (column.Language == null)
                    {
                        ignored.Add(column.Name);
                        if (Regex.IsMatch(column.Name, @"\A[a-zA-Z]{2}(?:_[a-zA-Z]{4})?(?:_(?:[a-zA-Z]{2}|[0-9]{3}))?\z"))
                            warnings.Add($"{tableName}: unmapped language column '{column.Name}' ignored.");
                        continue;
                    }
                    var language = LocalizationRules.NormalizeLanguage(column.Language);
                    if (column.Read == null || data.ContainsKey(language))
                        throw new ArgumentException($"Expected a reader and unique language '{language}'.");
                    var entries = new Dictionary<string, string>(rows.Count, StringComparer.Ordinal);
                    data.Add(language, entries);
                    mapped.Add((column, language, entries));
                    counts.Add(language, 0);
                }
                if (mapped.Count == 0) throw new ArgumentException("Expected at least one mapped language column.");

                var keys = new HashSet<string>();
                foreach (var row in rows)
                {
                    context = "ID";
                    var key = keyOf(row);
                    var target = LocalizationRules.ValidateKey(key, allowed);
                    if (!keys.Add(key)) throw new ArgumentException($"DuplicateKey '{key}'; expected a unique ID.");
                    if (!groups.TryGetValue(target, out var group)) groups.Add(target, group = new List<string>());
                    group.Add(key);
                    foreach (var item in mapped)
                    {
                        context = $"key '{key}', column '{item.Column.Name}'";
                        var text = item.Column.Read(row);
                        item.Entries.Add(key, text);
                        if (!string.IsNullOrEmpty(text)) counts[item.Language]++;
                    }
                }
                context = "registration";
                mRegistry.ReplaceTable(sourcePackId, tableId, allowed, priority, data);
                foreach (var group in groups)
                    foreach (var item in mapped)
                        coverage.Add(new TranslationCoverage(sourcePackId, tableId, group.Key, item.Language,
                            group.Value.Count(key => !string.IsNullOrEmpty(item.Entries[key])), group.Value.Count));
            }
            catch (Exception ex)
            {
                result.Error = $"{tableName} ({tableId}), {context}: {ex.Message}";
                return result;
            }

            // 目标检查与提交解耦。缺视图或读取失败均不将该组误报为孤儿。
            foreach (var group in groups)
            {
                if (!mTargets.TryGetValue(group.Key, out var contains))
                {
                    pending.Add(group.Key);
                    continue;
                }
                try
                {
                    var missing = group.Value.Where(key => !contains(key)).ToArray();
                    orphans.AddRange(missing);
                    if (missing.Length != 0) warnings.Add($"{tableName}: {missing.Length} orphan keys in '{group.Key}'.");
                }
                catch (Exception ex)
                {
                    pending.Add(group.Key);
                    warnings.Add($"{tableName}: target '{group.Key}' unavailable: {ex.Message}");
                }
            }
            return result;
        }
    }
}
