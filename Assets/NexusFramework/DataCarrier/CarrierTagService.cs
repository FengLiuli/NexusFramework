using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.Identity;

namespace NexusFramework.DataCarrier
{
    /// <summary>
    ///     <see cref="ITagService"/> 的纯托管实现，维护 Tag 挂载与反向索引。
    /// </summary>
    public sealed class BaseTagService : AbstractService, ITagService, IIdDomainConsumer, IComponentDependencies
    {
        private readonly object lockObject = new();

        /// <summary>Tag 键与运行时槽位的双向映射，含祖先链推导。</summary>
        private TagRuntimeIndex tagIndex;

        /// <summary>正向索引：Carrier 持有的槽位集合；移除最后一个槽位后仍保留载体条目。</summary>
        private readonly Dictionary<int, HashSet<RuntimeTagSlot>> tagsByCarrier = new();

        /// <summary>反向索引：槽位被哪些 Carrier 持有。</summary>
        private readonly Dictionary<RuntimeTagSlot, HashSet<int>> carriersBySlot = new();

        public IReadOnlyCollection<Type> RequiredContracts { get; } =
            Array.AsReadOnly(new[] { typeof(ICarrierService), typeof(IIdService) });

        public void BindIdDomain(IIdService ids, IdDomainAccess access)
        {
            lock (lockObject)
            {
                if (tagIndex != null)
                    throw new InvalidOperationException("The tag ID domain is already bound.");

                tagIndex = new TagRuntimeIndex(ids, access);
            }
        }

        #region 生命周期

        protected override void OnInit() => ClearTagState();

        protected override void OnDeinit() => ClearTagState();

        private void ClearTagState()
        {
            lock (lockObject)
            {
                // 域映射归 ID 服务所有；这里只清理 Tag 挂载与祖先链。
                tagIndex?.ClearAncestors();
                tagsByCarrier.Clear();
                carriersBySlot.Clear();
            }
        }

        public bool IsCarrierKnown(int carrierId)
        {
            var carriers = Architecture?.GetService<ICarrierService>();
            return carriers != null && carriers.IsCarrierValid(carrierId);
        }

        public void OnCarrierDestroyed(int carrierId)
        {
            lock (lockObject)
            {
                if (!tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return;

                foreach (var slot in slots)
                    RemoveReverseEntry(carrierId, slot);

                tagsByCarrier.Remove(carrierId);
            }
        }

        #endregion

        #region ID 空间

        public int InternTag(string key)
        {
            if (!TagRuntimeIndex.TryNormalizeKey(key, out var normalized))
                return 0;

            lock (lockObject)
            {
                return tagIndex?.Intern(normalized).Value ?? 0;
            }
        }

        public string GetTagKey(int tagId)
        {
            if (tagId <= 0)
                return null;

            lock (lockObject)
            {
                return tagIndex != null && tagIndex.TryGetSlot(tagId, out var slot) ? tagIndex.GetKey(slot) : null;
            }
        }

        public bool TryGetTagId(string key, out int tagId)
        {
            tagId = 0;
            lock (lockObject)
            {
                if (tagIndex == null || !tagIndex.TryGetSlot(key, out var slot))
                    return false;

                tagId = slot.Value;
                return true;
            }
        }

        public bool MatchesOrIsAncestor(int actualTagId, int queryTagId)
        {
            if (actualTagId <= 0 || queryTagId <= 0)
                return false;

            if (actualTagId == queryTagId)
                return true;

            lock (lockObject)
            {
                if (tagIndex == null || !tagIndex.TryGetSlot(actualTagId, out var actualSlot) ||
                    !tagIndex.TryGetSlot(queryTagId, out var querySlot))
                    return false;

                return tagIndex.MatchesOrIsAncestor(actualSlot, querySlot);
            }
        }

        #endregion

        #region 写入

        public bool AddTag(int carrierId, string key)
        {
            if (AddTagInternal(carrierId, key, out var normalized) != AddOutcome.Added)
                return false;

            Architecture.SendEvent(new CarrierTagAddedEvent { Carrier = carrierId, Key = normalized });
            return true;
        }

        public bool RemoveTag(int carrierId, string key)
        {
            if (!RemoveTagInternal(carrierId, key, out var normalized))
                return false;

            Architecture.SendEvent(new CarrierTagRemovedEvent { Carrier = carrierId, Key = normalized });
            return true;
        }

        public int AddTags(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null)
                return 0;

            var added = new List<string>();
            foreach (var key in keys)
            {
                if (AddTagInternal(carrierId, key, out var normalized) == AddOutcome.Added)
                    added.Add(normalized);
            }

            foreach (var key in added)
                Architecture.SendEvent(new CarrierTagAddedEvent { Carrier = carrierId, Key = key });

            return added.Count;
        }

        public int RemoveTags(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null)
                return 0;

            var removed = new List<string>();
            foreach (var key in keys)
            {
                if (!RemoveTagInternal(carrierId, key, out var normalized))
                    continue;

                removed.Add(normalized);
            }

            foreach (var key in removed)
                Architecture.SendEvent(new CarrierTagRemovedEvent { Carrier = carrierId, Key = key });

            return removed.Count;
        }

        public int RestoreTags(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null)
                return 0;

            var restored = 0;
            foreach (var key in keys)
                if (AddTagInternal(carrierId, key, out _) != AddOutcome.Invalid)
                    restored++;

            return restored;
        }

        #endregion

        #region 查询

        public bool HasExactTag(int carrierId, string key)
        {
            lock (lockObject)
            {
                if (!tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return false;

                return tagIndex.TryGetSlot(key, out var slot) && slots.Contains(slot);
            }
        }

        public bool HasTag(int carrierId, string key)
        {
            lock (lockObject)
            {
                return tagsByCarrier.TryGetValue(carrierId, out var slots) && HasTagUnsafe(slots, key);
            }
        }

        public bool HasAllTags(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null)
                return false;

            lock (lockObject)
            {
                if (!tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return false;

                foreach (var key in keys)
                    if (!HasTagUnsafe(slots, key))
                        return false;

                return true;
            }
        }

        public bool HasAnyTag(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null)
                return false;

            lock (lockObject)
            {
                if (!tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return false;

                foreach (var key in keys)
                    if (HasTagUnsafe(slots, key))
                        return true;

                return false;
            }
        }

        public bool HasNoneTags(int carrierId, IEnumerable<string> keys)
        {
            return !HasAnyTag(carrierId, keys);
        }

        public IEnumerable<string> GetTags(int carrierId)
        {
            lock (lockObject)
            {
                if (!tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return Enumerable.Empty<string>();

                return slots.Select(slot => tagIndex.GetKey(slot)).ToList();
            }
        }

        public int GetTagCount(int carrierId)
        {
            lock (lockObject)
            {
                return tagsByCarrier.TryGetValue(carrierId, out var slots) ? slots.Count : 0;
            }
        }

        #endregion

        #region 反查

        public IEnumerable<int> FindCarriersWithTag(string key)
        {
            lock (lockObject)
            {
                if (tagIndex == null)
                    return Enumerable.Empty<int>();

                return FindCarriersWithTagUnsafe(key);
            }
        }

        public IEnumerable<int> FindCarriersWithTags(TagQuery query)
        {
            if (query == null || query.IsEmpty)
                return Enumerable.Empty<int>();

            lock (lockObject)
            {
                if (tagIndex == null)
                    return Enumerable.Empty<int>();

                HashSet<int> result = null;

                if (query.All.Count > 0)
                {
                    result = FindCarriersWithTagUnsafe(query.All[0]);
                    foreach (var key in query.All.Skip(1))
                        result.IntersectWith(FindCarriersWithTagUnsafe(key));
                }

                if (query.Any.Count > 0)
                {
                    var anyMatches = new HashSet<int>();
                    foreach (var key in query.Any)
                        anyMatches.UnionWith(FindCarriersWithTagUnsafe(key));

                    if (result == null)
                        result = anyMatches;
                    else
                        result.IntersectWith(anyMatches);
                }

                // 延续旧版默认组合：仅排除项的查询从曾成功挂载过 Tag 的载体开始。
                result ??= new HashSet<int>(tagsByCarrier.Keys);

                if (query.None.Count > 0)
                {
                    var excluded = new HashSet<int>();
                    foreach (var key in query.None)
                        excluded.UnionWith(FindCarriersWithTagUnsafe(key));

                    result.ExceptWith(excluded);
                }

                return result.ToList();
            }
        }

        #endregion

        #region 私有辅助

        private enum AddOutcome
        {
            /// <summary>键无效或 Carrier 不存在。</summary>
            Invalid,

            /// <summary>该 Carrier 已持有此 Tag。</summary>
            Duplicate,

            /// <summary>本次新增成功。</summary>
            Added
        }

        private AddOutcome AddTagInternal(int carrierId, string key, out string normalized)
        {
            if (!TagRuntimeIndex.TryNormalizeKey(key, out normalized))
                return AddOutcome.Invalid;

            lock (lockObject)
            {
                // 判活与挂载同在 Tag 锁内，避免销毁已完成清理后又写入挂载。
                if (tagIndex == null || !IsCarrierKnown(carrierId) || !tagIndex.TryIntern(normalized, out var slot))
                    return AddOutcome.Invalid;

                if (!tagsByCarrier.TryGetValue(carrierId, out var slots))
                {
                    slots = new HashSet<RuntimeTagSlot>();
                    tagsByCarrier[carrierId] = slots;
                }

                if (!slots.Add(slot))
                    return AddOutcome.Duplicate;

                AddReverseEntry(carrierId, slot);
                return AddOutcome.Added;
            }
        }

        private bool RemoveTagInternal(int carrierId, string key, out string normalized)
        {
            normalized = null;
            if (!TagRuntimeIndex.TryNormalizeKey(key, out var value))
                return false;

            lock (lockObject)
            {
                if (!tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return false;

                if (!tagIndex.TryGetSlot(value, out var slot) || !slots.Remove(slot))
                    return false;

                RemoveReverseEntry(carrierId, slot);
                normalized = value;
                return true;
            }
        }

        private void AddReverseEntry(int carrierId, RuntimeTagSlot slot)
        {
            if (!carriersBySlot.TryGetValue(slot, out var carriers))
            {
                carriers = new HashSet<int>();
                carriersBySlot[slot] = carriers;
            }

            carriers.Add(carrierId);
        }

        private void RemoveReverseEntry(int carrierId, RuntimeTagSlot slot)
        {
            if (!carriersBySlot.TryGetValue(slot, out var carriers))
                return;

            carriers.Remove(carrierId);
            if (carriers.Count == 0)
                carriersBySlot.Remove(slot);
        }

        private bool HasTagUnsafe(HashSet<RuntimeTagSlot> slots, string key)
        {
            if (!tagIndex.TryGetSlot(key, out var querySlot))
                return false;

            foreach (var actualSlot in slots)
                if (tagIndex.MatchesOrIsAncestor(actualSlot, querySlot))
                    return true;

            return false;
        }

        /// <summary>调用方必须已持有 <see cref="lockObject"/>。</summary>
        private HashSet<int> FindCarriersWithTagUnsafe(string key)
        {
            if (!tagIndex.TryGetSlot(key, out var querySlot))
                return new HashSet<int>();

            var result = new HashSet<int>();
            foreach (var kvp in carriersBySlot)
                if (tagIndex.MatchesOrIsAncestor(kvp.Key, querySlot))
                    result.UnionWith(kvp.Value);

            return result;
        }

        #endregion
    }
}
