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
        #region 装配与域授权

        private const string TagDomain = "core.tag";
        private static readonly IReadOnlyList<IdDomainDeclaration> Domains = Array.AsReadOnly(new[]
        {
            new IdDomainDeclaration(TagDomain, reuseReleasedIds: false, keyMode: IdDomainKeyMode.PlainText)
        });
        private readonly object lockObject = new();

        private BaseTagModel model;
        private IIDService idService;
        private IdDomainAccess tagAccess;
        private Dictionary<int, HashSet<int>> tagsByCarrier => model.TagsByCarrier;
        private Dictionary<int, HashSet<int>> carriersBySlot => model.CarriersBySlot;

        public IReadOnlyCollection<Type> RequiredContracts { get; } =
            Array.AsReadOnly(new[] { typeof(ICarrierService), typeof(IIDService), typeof(ITagModel) });

        IReadOnlyList<IdDomainDeclaration> IIdDomainConsumer.IdDomains => Domains;

        void IIdDomainConsumer.BindIdDomain(IIDService ids, IdDomainAccess access)
        {
            if (ids == null || !ReferenceEquals(Architecture?.GetService<IIDService>(), ids) ||
                access == null || !access.Allows(ids, TagDomain) || access.Domain != TagDomain)
                throw new ArgumentException("Invalid tag domain access.", nameof(access));
            lock (lockObject)
            {
                if (model != null || tagAccess?.Allows(ids, TagDomain) == true)
                    throw new InvalidOperationException("The tag ID domain is already bound.");

                tagAccess = access;
            }
        }

        #endregion

        #region 生命周期

        protected override void OnInit()
        {
            lock (lockObject)
            {
                if (!ReferenceEquals(Architecture.GetService<ITagService>(), this))
                    throw new InvalidOperationException("BaseTagService must be the registered ITagService to own ITagModel.");
                var ids = Architecture.GetService<IIDService>();
                if (tagAccess?.Allows(ids, TagDomain) != true)
                    throw new InvalidOperationException("The tag ID domain is not bound.");
                model = Architecture.GetModel<ITagModel>() as BaseTagModel
                    ?? throw new InvalidOperationException("BaseTagService requires BaseTagModel registered as ITagModel.");
                idService = ids;
                ClearTagState();
            }
        }

        protected override void OnDeinit()
        {
            lock (lockObject)
            {
                if (model == null) return;
                ClearTagState();
                idService = null;
                tagAccess = null;
                model = null;
            }
        }

        private void ClearTagState()
        {
            // 域映射归 ID 服务所有；这里只清理 Tag 挂载与祖先链。
            model.AncestorsBySlot.Clear();
            tagsByCarrier.Clear();
            carriersBySlot.Clear();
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
                if (model == null || !tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return;

                foreach (var slot in slots)
                    model.RemoveReverseEntry(carrierId, slot);

                tagsByCarrier.Remove(carrierId);
            }
        }

        #endregion

        #region ID 与层级

        public int InternTag(string key)
        {
            if (!TagKey.TryNormalize(key, out var normalized, out _)) return 0;
            lock (lockObject)
                return model == null ? 0 : InternNormalizedUnsafe(normalized);
        }

        public string GetTagKey(int tagId)
        {
            if (tagId <= 0) return null;
            lock (lockObject)
                return model != null && idService.TryGetKey(TagDomain, tagId, out var key) ? key : null;
        }

        public bool TryGetTagId(string key, out int tagId)
        {
            lock (lockObject)
                return TryGetSlotUnsafe(key, out tagId);
        }

        public bool MatchesOrIsAncestor(int actualTagId, int queryTagId)
        {
            if (actualTagId <= 0 || queryTagId <= 0) return false;
            if (actualTagId == queryTagId) return true;

            lock (lockObject)
                return model != null && idService.IsAlive(TagDomain, actualTagId) &&
                    idService.IsAlive(TagDomain, queryTagId) && MatchesUnsafe(actualTagId, queryTagId);
        }

        private int InternNormalizedUnsafe(string key)
        {
            var id = idService.Intern(TagDomain, key, tagAccess);
            if (id <= 0 || model.AncestorsBySlot.ContainsKey(id)) return id;

            var segments = key.Split('.');
            var ancestors = new List<int>(segments.Length - 1);
            for (var i = 1; i < segments.Length; i++)
            {
                var ancestor = idService.Intern(TagDomain, string.Join(".", segments, 0, i), tagAccess);
                if (ancestor <= 0) continue;
                if (!model.AncestorsBySlot.ContainsKey(ancestor))
                    model.AncestorsBySlot.Add(ancestor, ancestors.ToArray());
                ancestors.Add(ancestor);
            }
            model.AncestorsBySlot[id] = ancestors.ToArray();
            return id;
        }

        private bool TryGetSlotUnsafe(string key, out int slot)
        {
            slot = 0;
            if (model == null || !TagKey.TryNormalize(key, out var normalized, out _) ||
                !idService.TryGetId(TagDomain, normalized, out var found)) return false;
            slot = found;
            return true;
        }

        private bool MatchesUnsafe(int actual, int query) => actual == query ||
            model.AncestorsBySlot.TryGetValue(actual, out var ancestors) && Array.IndexOf(ancestors, query) >= 0;

        #endregion

        #region 写入

        public bool AddTag(int carrierId, string key)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return false;
            using (scope) return AddTagInExecution(carrierId, key);
        }

        internal bool AddTagInExecution(int carrierId, string key)
        {
            if (AddTagInternal(carrierId, key, out var normalized) != AddOutcome.Added)
                return false;

            SendWriteNotification(new CarrierTagAddedEvent { Carrier = carrierId, Key = normalized });
            return true;
        }

        public bool RemoveTag(int carrierId, string key)
        {
            if (!NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope)) return false;
            using var execution = scope;
            if (!RemoveTagInternal(carrierId, key, out var normalized))
                return false;

            SendWriteNotification(new CarrierTagRemovedEvent { Carrier = carrierId, Key = normalized });
            return true;
        }

        public int AddTags(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null || !NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope))
                return 0;
            using var execution = scope;

            var added = new List<string>();
            foreach (var key in keys)
            {
                if (AddTagInternal(carrierId, key, out var normalized) == AddOutcome.Added)
                    added.Add(normalized);
            }

            foreach (var key in added)
                SendWriteNotification(new CarrierTagAddedEvent { Carrier = carrierId, Key = key });

            return added.Count;
        }

        public int RemoveTags(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null || !NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope))
                return 0;
            using var execution = scope;

            var removed = new List<string>();
            foreach (var key in keys)
            {
                if (!RemoveTagInternal(carrierId, key, out var normalized))
                    continue;

                removed.Add(normalized);
            }

            foreach (var key in removed)
                SendWriteNotification(new CarrierTagRemovedEvent { Carrier = carrierId, Key = key });

            return removed.Count;
        }

        public int RestoreTags(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null || !NexusFramework.Architecture.TryEnterCoreExecution(Architecture, out var scope))
                return 0;
            using (scope) return RestoreTagsInExecution(carrierId, keys);
        }

        internal int RestoreTagsInExecution(int carrierId, IEnumerable<string> keys)
        {
            var restored = 0;
            foreach (var key in keys)
                if (AddTagInternal(carrierId, key, out _) != AddOutcome.Invalid)
                    restored++;

            return restored;
        }

        private void SendWriteNotification<T>(T notification) where T : struct =>
            NexusFramework.Architecture.SendAcceptedCoreNotification(Architecture, notification);

        #endregion

        #region 查询

        public bool HasExactTag(int carrierId, string key)
        {
            lock (lockObject)
            {
                if (model == null || !tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return false;

                return TryGetSlotUnsafe(key, out var slot) && slots.Contains(slot);
            }
        }

        public bool HasTag(int carrierId, string key)
        {
            lock (lockObject)
            {
                return model != null && tagsByCarrier.TryGetValue(carrierId, out var slots) && HasTagUnsafe(slots, key);
            }
        }

        public bool HasAllTags(int carrierId, IEnumerable<string> keys)
        {
            if (keys == null)
                return false;

            lock (lockObject)
            {
                if (model == null || !tagsByCarrier.TryGetValue(carrierId, out var slots))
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
                if (model == null || !tagsByCarrier.TryGetValue(carrierId, out var slots))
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
                if (model == null || !tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return Enumerable.Empty<string>();

                var keys = new List<string>(slots.Count);
                foreach (var slot in slots)
                {
                    if (!idService.TryGetKey(TagDomain, slot, out var key))
                        throw new ArgumentException("Runtime tag slot does not belong to this tag domain.", nameof(slot));
                    keys.Add(key);
                }
                return keys;
            }
        }

        public int GetTagCount(int carrierId)
        {
            lock (lockObject)
            {
                return model != null && tagsByCarrier.TryGetValue(carrierId, out var slots) ? slots.Count : 0;
            }
        }

        #endregion

        #region 反查

        public IEnumerable<int> FindCarriersWithTag(string key)
        {
            lock (lockObject)
            {
                if (model == null)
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
                if (model == null)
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

                foreach (var key in query.None)
                    result.ExceptWith(FindCarriersWithTagUnsafe(key));

                return result.ToList();
            }
        }

        #endregion

        #region 挂载与查询辅助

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
            if (!TagKey.TryNormalize(key, out normalized, out _))
                return AddOutcome.Invalid;

            lock (lockObject)
            {
                // 判活与挂载同在 Tag 锁内，避免销毁已完成清理后又写入挂载。
                if (model == null || !IsCarrierKnown(carrierId)) return AddOutcome.Invalid;
                var slot = InternNormalizedUnsafe(normalized);
                if (slot <= 0) return AddOutcome.Invalid;

                if (!tagsByCarrier.TryGetValue(carrierId, out var slots))
                {
                    slots = new HashSet<int>();
                    tagsByCarrier[carrierId] = slots;
                }

                if (!slots.Add(slot))
                    return AddOutcome.Duplicate;

                model.AddReverseEntry(carrierId, slot);
                return AddOutcome.Added;
            }
        }

        private bool RemoveTagInternal(int carrierId, string key, out string normalized)
        {
            normalized = null;
            if (!TagKey.TryNormalize(key, out var value, out _))
                return false;

            lock (lockObject)
            {
                if (model == null || !tagsByCarrier.TryGetValue(carrierId, out var slots))
                    return false;

                if (!idService.TryGetId(TagDomain, value, out var slot) || !slots.Remove(slot))
                    return false;

                model.RemoveReverseEntry(carrierId, slot);
                normalized = value;
                return true;
            }
        }

        private bool HasTagUnsafe(HashSet<int> slots, string key)
        {
            if (!TryGetSlotUnsafe(key, out var querySlot))
                return false;

            foreach (var actualSlot in slots)
                if (MatchesUnsafe(actualSlot, querySlot))
                    return true;

            return false;
        }

        /// <summary>调用方必须已持有 <see cref="lockObject"/>。</summary>
        private HashSet<int> FindCarriersWithTagUnsafe(string key)
        {
            if (!TryGetSlotUnsafe(key, out var querySlot))
                return new HashSet<int>();

            var result = new HashSet<int>();
            foreach (var kvp in carriersBySlot)
                if (MatchesUnsafe(kvp.Key, querySlot))
                    result.UnionWith(kvp.Value);

            return result;
        }

        #endregion
    }
}
