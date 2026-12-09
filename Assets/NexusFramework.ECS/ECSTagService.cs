using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using Unity.Entities;

namespace NexusFramework.ECS
{
    public sealed class ECSTagService : AbstractService, ITagService, IIdDomainConsumer, IComponentDependencies
    {
        private const string TagDomain = "core.tag";
        private static readonly IReadOnlyList<IdDomainDeclaration> Domains = Array.AsReadOnly(new[]
        {
            new IdDomainDeclaration(TagDomain, reuseReleasedIds: false, keyMode: IdDomainKeyMode.PlainText)
        });
        private static readonly IReadOnlyCollection<Type> Dependencies = Array.AsReadOnly(new[]
        {
            typeof(ECSRuntimeService), typeof(ICarrierService), typeof(IIDService)
        });

        private IIDService mIds;
        private IdDomainAccess mTagAccess;

        public ECSTagService(ECSRuntimeService runtime) => Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        internal ECSRuntimeService Runtime { get; }
        public IReadOnlyCollection<Type> RequiredContracts => Dependencies;

        IReadOnlyList<IdDomainDeclaration> IIdDomainConsumer.IdDomains => Domains;

        void IIdDomainConsumer.BindIdDomain(IIDService ids, IdDomainAccess access)
        {
            if (!ReferenceEquals(ids, Architecture.GetService<IIDService>()) || access.Domain != TagDomain ||
                access.IsPrefix || !access.Allows(ids, TagDomain))
                throw new InvalidOperationException("Invalid ECS tag domain authorization.");
            mIds = ids;
            mTagAccess = access;
        }

        protected override void OnInit() => Runtime.ValidateComposition(Architecture);

        protected override void OnDeinit()
        {
            ECSRuntimeService.RequireDeinitializing(this);
            mIds = null;
            mTagAccess = null;
        }

        public int InternTag(string key)
        {
            if (mIds == null || !Runtime.CanMutate || !TagKey.TryNormalize(key, out var normalized, out _)) return 0;
            for (var i = normalized.IndexOf('.'); i >= 0; i = normalized.IndexOf('.', i + 1))
                if (mIds.Intern(TagDomain, normalized.Substring(0, i), mTagAccess) <= 0) return 0;
            return mIds.Intern(TagDomain, normalized, mTagAccess);
        }

        public string GetTagKey(int tagId) => mIds != null && Runtime.CanAccess && mIds.TryGetKey(TagDomain, tagId, out var key)
            ? key : null;

        public bool TryGetTagId(string key, out int tagId)
        {
            tagId = 0;
            return mIds != null && Runtime.CanAccess && TagKey.TryNormalize(key, out var normalized, out _) &&
                mIds.TryGetId(TagDomain, normalized, out tagId);
        }

        public bool MatchesOrIsAncestor(int actualTagId, int queryTagId)
        {
            var actual = GetTagKey(actualTagId);
            var query = GetTagKey(queryTagId);
            return actual != null && query != null &&
                (string.Equals(actual, query, StringComparison.Ordinal) ||
                 (actual.Length > query.Length && actual[query.Length] == '.' && actual.StartsWith(query, StringComparison.Ordinal)));
        }

        #region ECS 挂载与有效标签

        private ECSCarrierService Carriers => (ECSCarrierService)Architecture.GetService<ICarrierService>();

        internal bool AddStoredTag(int carrierId, string key, Guid? source = null)
        {
            if (!Runtime.CanMutate || !Carriers.TryGetStoredEntity(carrierId, out var entity)) return false;
            var tagId = InternTag(key);
            return tagId != 0 && AddAttachment(Runtime.Entities, entity, tagId, source);
        }

        internal bool AddBattleTag(EntityManager entities, Entity root, int tagId, Entity source = default) =>
            Runtime.CanMutate && AddAttachment(entities, root, tagId, entitySource: source);

        private static bool AddAttachment(EntityManager entities, Entity root, int tagId,
            Guid? source = null, Entity entitySource = default)
        {
            var buffer = entities.HasBuffer<TagAttachment>(root)
                ? entities.GetBuffer<TagAttachment>(root) : entities.AddBuffer<TagAttachment>(root);
            if (FindAttachment(buffer, tagId, source, entitySource) >= 0) return false;
            buffer.Add(new TagAttachment
            {
                TagId = tagId,
                Source = source.GetValueOrDefault(),
                EntitySource = entitySource,
                IsFixed = !source.HasValue && entitySource == Entity.Null ? (byte)1 : (byte)0
            });
            return true;
        }

        internal bool RemoveStoredTag(int carrierId, string key, Guid? source = null)
        {
            if (!Runtime.CanMutate || !Carriers.TryGetStoredEntity(carrierId, out var entity) ||
                !TryGetTagId(key, out var tagId)) return false;
            var entities = Runtime.Entities;
            if (!entities.HasBuffer<TagAttachment>(entity)) return false;
            var buffer = entities.GetBuffer<TagAttachment>(entity);
            var index = FindAttachment(buffer, tagId, source);
            if (index < 0) return false;
            buffer.RemoveAtSwapBack(index);
            if (buffer.Length == 0) entities.RemoveComponent<TagAttachment>(entity);
            return true;
        }

        internal bool HasStoredTag(int carrierId, string key, bool exact = false) =>
            TryGetTagId(key, out var tagId) && Matches(GetEffectiveTagIds(carrierId), tagId, exact);

        internal string[] CopyStoredTags(int carrierId)
        {
            var ids = GetEffectiveTagIds(carrierId);
            var keys = new string[ids.Count];
            var i = 0;
            foreach (var tagId in ids) keys[i++] = GetTagKey(tagId);
            Array.Sort(keys, StringComparer.Ordinal);
            return keys;
        }

        internal int[] FindStoredCarriersWithTags(TagQuery query)
        {
            if (query == null || query.IsEmpty || !Runtime.CanAccess) return Array.Empty<int>();
            var all = ResolveTagIds(query.All);
            var any = ResolveTagIds(query.Any);
            var none = ResolveTagIds(query.None);
            var result = new List<int>();
            foreach (var id in Carriers.GetStoredCarrierIds())
            {
                var effective = GetEffectiveTagIds(id);
                if (Array.TrueForAll(all, tag => Matches(effective, tag)) &&
                    (any.Length == 0 || Array.Exists(any, tag => Matches(effective, tag))) &&
                    !Array.Exists(none, tag => Matches(effective, tag))) result.Add(id);
            }
            return result.ToArray();
        }

        private int[] ResolveTagIds(IReadOnlyList<string> keys)
        {
            var ids = new int[keys.Count];
            for (var i = 0; i < keys.Count; i++) TryGetTagId(keys[i], out ids[i]);
            return ids;
        }

        private bool Matches(HashSet<int> effective, int tagId, bool exact = false)
        {
            if (tagId == 0) return false;
            if (exact) return effective.Contains(tagId);
            foreach (var actual in effective)
                if (MatchesOrIsAncestor(actual, tagId)) return true;
            return false;
        }

        private HashSet<int> GetEffectiveTagIds(int carrierId)
        {
            var ids = new HashSet<int>();
            if (!Runtime.CanAccess || !Carriers.TryGetStoredEntity(carrierId, out var entity) ||
                !Runtime.Entities.HasBuffer<TagAttachment>(entity)) return ids;
            var buffer = Runtime.Entities.GetBuffer<TagAttachment>(entity, isReadOnly: true);
            for (var i = 0; i < buffer.Length; i++) ids.Add(buffer[i].TagId);
            return ids;
        }

        internal bool HasBattleTag(EntityManager entities, Entity root, int tagId, Entity source)
        {
            if (!entities.Exists(root) || !entities.HasBuffer<TagAttachment>(root)) return false;
            var buffer = entities.GetBuffer<TagAttachment>(root, isReadOnly: true);
            foreach (var attachment in buffer)
                if ((source == Entity.Null || attachment.EntitySource == source) &&
                    MatchesOrIsAncestor(attachment.TagId, tagId)) return true;
            return false;
        }

        internal bool RemoveBattleTagSource(EntityManager entities, Entity root, Entity source)
        {
            // 关闭时 Runtime 已停止公开访问，仍需通过拥有该根实体的 World 回收战斗来源。
            if (source == Entity.Null || !entities.Exists(root) || !entities.HasBuffer<TagAttachment>(root)) return false;
            var buffer = entities.GetBuffer<TagAttachment>(root);
            var removed = false;
            for (var i = buffer.Length - 1; i >= 0; i--)
            {
                if (buffer[i].EntitySource != source) continue;
                buffer.RemoveAtSwapBack(i);
                removed = true;
            }
            if (removed && buffer.Length == 0) entities.RemoveComponent<TagAttachment>(root);
            return removed;
        }

        private static int FindAttachment(DynamicBuffer<TagAttachment> buffer, int tagId, Guid? source,
            Entity entitySource = default)
        {
            for (var i = 0; i < buffer.Length; i++)
            {
                var attachment = buffer[i];
                if (attachment.TagId != tagId || attachment.EntitySource != entitySource) continue;
                if (entitySource != Entity.Null || (source.HasValue
                        ? attachment.IsFixed == 0 && attachment.Source == source.Value
                        : attachment.IsFixed != 0)) return i;
            }
            return -1;
        }

        private struct TagAttachment : IBufferElementData
        {
            public int TagId;
            public Guid Source;
            public Entity EntitySource;
            public byte IsFixed;
        }

        #endregion

        public void OnCarrierDestroyed(int carrierId) { }
        public bool IsCarrierKnown(int carrierId) => Runtime.Published.TryGet(carrierId, out _);
        public bool AddTag(int carrierId, string key) => false;
        public bool RemoveTag(int carrierId, string key) => false;
        public int AddTags(int carrierId, IEnumerable<string> keys) => 0;
        public int RemoveTags(int carrierId, IEnumerable<string> keys) => 0;
        public int RestoreTags(int carrierId, IEnumerable<string> keys) => 0;
        public bool HasExactTag(int carrierId, string key) => Runtime.Published.TryGet(carrierId, out var row) && MatchesRow(row, key, exact: true);
        public bool HasTag(int carrierId, string key) => Runtime.Published.TryGet(carrierId, out var row) && MatchesRow(row, key);
        public bool HasAllTags(int carrierId, IEnumerable<string> keys) => keys != null && Runtime.Published.TryGet(carrierId, out var row) && keys.All(key => MatchesRow(row, key));
        public bool HasAnyTag(int carrierId, IEnumerable<string> keys) => keys != null && Runtime.Published.TryGet(carrierId, out var row) && keys.Any(key => MatchesRow(row, key));
        public bool HasNoneTags(int carrierId, IEnumerable<string> keys) => keys != null && Runtime.Published.TryGet(carrierId, out var row) && !keys.Any(key => MatchesRow(row, key));
        public IEnumerable<string> GetTags(int carrierId) => Runtime.Published.TryGet(carrierId, out var row) ? row.Tags.ToArray() : Array.Empty<string>();
        public int GetTagCount(int carrierId) => Runtime.Published.TryGet(carrierId, out var row) ? row.Tags.Count : 0;
        public IEnumerable<int> FindCarriersWithTag(string key) => TagKey.TryNormalize(key, out var normalized, out _)
            ? Runtime.Published.ByTags(new TagQuery(all: new[] { normalized })) : Array.Empty<int>();
        public IEnumerable<int> FindCarriersWithTags(TagQuery query) => Runtime.Published.ByTags(query);

        private static bool MatchesRow(SnapshotRow row, string key, bool exact = false)
        {
            if (!TagKey.TryNormalize(key, out var normalized, out _)) return false;
            var keys = exact ? row.Tags : row.TagLineage;
            foreach (var tag in keys)
                if (string.Equals(tag, normalized, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
