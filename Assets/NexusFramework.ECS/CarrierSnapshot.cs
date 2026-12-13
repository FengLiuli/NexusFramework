using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using NexusFramework.DataCarrier;
using Unity.Entities;

namespace NexusFramework.ECS
{
    internal sealed class CarrierSnapshot
    {
        private static readonly object Member = new object();
        private static readonly PagedSnapshotTable<object> EmptyBucket = new();
        internal static readonly CarrierSnapshot Empty = new(0, 0, new PagedSnapshotTable<SnapshotRow>(),
            new Dictionary<int, PagedSnapshotTable<object>>(), new Dictionary<Type, PagedSnapshotTable<object>>(),
            new Dictionary<string, PagedSnapshotTable<object>>(StringComparer.Ordinal));

        private readonly PagedSnapshotTable<SnapshotRow> mRows;
        private readonly Dictionary<int, PagedSnapshotTable<object>> mTypes;
        private readonly Dictionary<Type, PagedSnapshotTable<object>> mTraits;
        private readonly Dictionary<string, PagedSnapshotTable<object>> mTags;

        private CarrierSnapshot(long frame, int traitCount, PagedSnapshotTable<SnapshotRow> rows,
            Dictionary<int, PagedSnapshotTable<object>> types, Dictionary<Type, PagedSnapshotTable<object>> traits,
            Dictionary<string, PagedSnapshotTable<object>> tags)
        {
            Frame = frame;
            TraitCount = traitCount;
            mRows = rows;
            mTypes = types;
            mTraits = traits;
            mTags = tags;
        }

        internal long Frame { get; }
        internal int CarrierCount => mRows.Count;
        internal int TraitCount { get; }
        internal bool TryGet(int id, out SnapshotRow row) => mRows.TryGetValue(id, out row);
        internal int[] AllIds() => mRows.Entries().Select(row => row.Key).ToArray();
        internal int CountByType(int typeId) => Bucket(mTypes, typeId).Count;
        internal int[] ByType(int typeId) => Bucket(mTypes, typeId).Entries().Select(row => row.Key).ToArray();

        internal int[] ByTraits(Type[] types)
        {
            if (types == null || types.Length == 0) return Array.Empty<int>();
            var required = types.Select(type => Bucket(mTraits, type)).ToArray();
            return SmallestBucket(required).Entries().Select(row => row.Key)
                .Where(id => required.All(bucket => bucket.TryGetValue(id, out _))).ToArray();
        }

        internal int[] ByTags(TagQuery query)
        {
            if (query == null || query.IsEmpty) return Array.Empty<int>();
            var required = query.All.Select(tag => Bucket(mTags, tag)).ToArray();
            var optional = query.Any.Select(tag => Bucket(mTags, tag)).ToArray();
            var excluded = query.None.Select(tag => Bucket(mTags, tag)).ToArray();

            IEnumerable<int> candidates;
            if (required.Length != 0)
                candidates = SmallestBucket(required).Entries().Select(row => row.Key);
            else if (optional.Length != 0)
                candidates = optional.SelectMany(bucket => bucket.Entries()).Select(row => row.Key).Distinct().OrderBy(id => id);
            else
                candidates = mRows.Entries().Select(row => row.Key);

            return candidates.Where(id => required.All(bucket => bucket.TryGetValue(id, out _)) &&
                (optional.Length == 0 || optional.Any(bucket => bucket.TryGetValue(id, out _))) &&
                !excluded.Any(bucket => bucket.TryGetValue(id, out _))).ToArray();
        }

        internal CarrierSnapshot Apply(long frame, IReadOnlyDictionary<int, SnapshotRow> changes, List<SnapshotEvent> events)
        {
            if (changes.Count == 0) return new CarrierSnapshot(frame, TraitCount, mRows, mTypes, mTraits, mTags);
            var rows = mRows.Edit();
            var types = new BucketEdits<int>(mTypes);
            var traits = new BucketEdits<Type>(mTraits);
            var tags = new BucketEdits<string>(mTags);
            var traitCount = TraitCount;
            foreach (var change in changes.OrderBy(pair => pair.Key))
            {
                var id = change.Key;
                var current = change.Value;
                mRows.TryGetValue(id, out var previous);
                rows.Set(id, current);
                if (previous?.TypeId != current?.TypeId)
                {
                    if (previous != null) types.Set(previous.TypeId, id, false);
                    if (current != null) types.Set(current.TypeId, id, true);
                }

                traitCount += (current?.Traits.Count ?? 0) - (previous?.Traits.Count ?? 0);
                if (previous != null)
                    foreach (var type in previous.Traits.Keys)
                        if (current == null || !current.Traits.ContainsKey(type)) traits.Set(type, id, false);
                if (current != null)
                    foreach (var type in current.Traits.Keys)
                        if (previous == null || !previous.Traits.ContainsKey(type)) traits.Set(type, id, true);

                DiffTags(previous?.TagLineage, current?.TagLineage, (tag, added) => tags.Set(tag, id, added));
                if (current != null)
                    DiffTags(previous?.Tags, current.Tags, (tag, added) => events.Add(new SnapshotEvent(id,
                        added ? SnapshotEventKind.TagAdded : SnapshotEventKind.TagRemoved, tag)));
                else if (previous != null)
                    events.Add(new SnapshotEvent(id, SnapshotEventKind.Destroyed));
            }
            return new CarrierSnapshot(frame, traitCount, rows.Build(), types.Build(), traits.Build(), tags.Build());
        }

        private static void DiffTags(IReadOnlyList<string> previous, IReadOnlyList<string> current, Action<string, bool> change)
        {
            previous ??= Array.Empty<string>();
            current ??= Array.Empty<string>();
            var before = 0;
            var after = 0;
            while (before < previous.Count || after < current.Count)
            {
                var order = before == previous.Count ? 1 : after == current.Count ? -1 :
                    StringComparer.Ordinal.Compare(previous[before], current[after]);
                if (order < 0) change(previous[before++], false);
                else if (order > 0) change(current[after++], true);
                else { before++; after++; }
            }
        }

        private static PagedSnapshotTable<object> SmallestBucket(PagedSnapshotTable<object>[] buckets)
        {
            var smallest = buckets[0];
            for (var i = 1; i < buckets.Length; i++)
                if (buckets[i].Count < smallest.Count) smallest = buckets[i];
            return smallest;
        }

        private static PagedSnapshotTable<object> Bucket<TKey>(Dictionary<TKey, PagedSnapshotTable<object>> buckets, TKey key) =>
            key is not null && buckets.TryGetValue(key, out var bucket) ? bucket : EmptyBucket;

        private sealed class BucketEdits<TKey>
        {
            private readonly Dictionary<TKey, PagedSnapshotTable<object>> mOriginal;
            private readonly Dictionary<TKey, PagedSnapshotTable<object>.Builder> mBuilders;

            internal BucketEdits(Dictionary<TKey, PagedSnapshotTable<object>> original)
            {
                mOriginal = original;
                mBuilders = new Dictionary<TKey, PagedSnapshotTable<object>.Builder>(original.Comparer);
            }

            internal void Set(TKey key, int id, bool present)
            {
                if (!mBuilders.TryGetValue(key, out var edit))
                {
                    edit = Bucket(mOriginal, key).Edit();
                    mBuilders.Add(key, edit);
                }
                edit.Set(id, present ? Member : null);
            }

            internal Dictionary<TKey, PagedSnapshotTable<object>> Build()
            {
                if (mBuilders.Count == 0) return mOriginal;
                var buckets = new Dictionary<TKey, PagedSnapshotTable<object>>(mOriginal, mOriginal.Comparer);
                foreach (var pair in mBuilders)
                {
                    var bucket = pair.Value.Build();
                    if (bucket.Count == 0) buckets.Remove(pair.Key);
                    else buckets[pair.Key] = bucket;
                }
                return buckets;
            }
        }
    }

    internal sealed class SnapshotRow
    {
        private static readonly IReadOnlyDictionary<Type, SnapshotTrait> EmptyTraits =
            new ReadOnlyDictionary<Type, SnapshotTrait>(new Dictionary<Type, SnapshotTrait>());
        private readonly string[] mExactTags;
        private readonly string[] mTagLineage;

        internal SnapshotRow(Entity entity, int typeId, Dictionary<Type, SnapshotTrait> traits, string[] tags, int? battleLevel = null,
            Dictionary<int, Dictionary<string, double>> keyedAttributes = null, ECSCarrierService.ReferenceView reference = null)
        {
            Reference = reference;
            Entity = entity;
            TypeId = typeId;
            BattleLevel = battleLevel;
            mKeyedAttributes = keyedAttributes;
            Traits = traits.Count == 0 ? EmptyTraits : new ReadOnlyDictionary<Type, SnapshotTrait>(new Dictionary<Type, SnapshotTrait>(traits));
            if (tags.Length == 0)
            {
                mExactTags = mTagLineage = Array.Empty<string>();
                Tags = TagLineage = Array.Empty<string>();
                return;
            }

            mExactTags = tags.Distinct(StringComparer.Ordinal).OrderBy(tag => tag, StringComparer.Ordinal).ToArray();
            var lineage = new HashSet<string>(mExactTags, StringComparer.Ordinal);
            foreach (var tag in mExactTags)
                for (var dot = tag.LastIndexOf('.'); dot > 0; dot = tag.LastIndexOf('.', dot - 1))
                    if (!lineage.Add(tag.Substring(0, dot))) break;
            mTagLineage = lineage.OrderBy(tag => tag, StringComparer.Ordinal).ToArray();
            Tags = Array.AsReadOnly(mExactTags);
            TagLineage = Array.AsReadOnly(mTagLineage);
        }

        internal Entity Entity { get; }
        internal int TypeId { get; }
        internal int? BattleLevel { get; }
        internal ECSCarrierService.ReferenceView Reference { get; }
        private readonly Dictionary<int, Dictionary<string, double>> mKeyedAttributes;

        internal bool TryGetAttributeValue(int setId, string fieldKey, out double value)
        {
            value = default;
            return mKeyedAttributes != null && mKeyedAttributes.TryGetValue(setId, out var fields) &&
                fields.TryGetValue(fieldKey, out value);
        }
        internal IReadOnlyDictionary<Type, SnapshotTrait> Traits { get; }
        internal IReadOnlyList<string> Tags { get; }
        internal IReadOnlyList<string> TagLineage { get; }
        internal bool HasTag(string key, bool exact) => TagKey.TryNormalize(key, out var normalized, out _) &&
            Array.BinarySearch(exact ? mExactTags : mTagLineage, normalized, StringComparer.Ordinal) >= 0;
    }

    internal sealed class SnapshotTrait
    {
        private static readonly IReadOnlyDictionary<string, double> EmptyValues =
            new ReadOnlyDictionary<string, double>(new Dictionary<string, double>(StringComparer.Ordinal));
        private readonly Type mType;
        private readonly string mData;

        internal SnapshotTrait(IReadOnlyDictionary<string, double> values, IDataTrait dto)
        {
            Values = values == null || values.Count == 0 ? EmptyValues : new ReadOnlyDictionary<string, double>(
                values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
            mType = dto.GetType();
            mData = dto.ToJson();
        }

        internal IReadOnlyDictionary<string, double> Values { get; }

        internal IDataTrait CreateDto()
        {
            var dto = (IDataTrait)Activator.CreateInstance(mType, nonPublic: true);
            dto.FromJson(mData);
            return dto;
        }
    }

    internal enum SnapshotEventKind { Destroyed, TagAdded, TagRemoved }

    internal readonly struct SnapshotEvent
    {
        internal SnapshotEvent(int carrierId, SnapshotEventKind kind, string key = null) => (CarrierId, Kind, Key) = (carrierId, kind, key);
        internal int CarrierId { get; }
        internal string Key { get; }
        internal SnapshotEventKind Kind { get; }
    }
}
