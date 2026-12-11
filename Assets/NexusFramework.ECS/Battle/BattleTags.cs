using System;
using System.Collections.Generic;
using NexusFramework.ECS;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    internal static class BattleTags
    {
        internal static void Install(EntityManager manager, ECSTagService tagService, IReadOnlyDictionary<int, string> codes)
        {
            if (tagService == null) throw new ArgumentNullException(nameof(tagService));
            if (codes == null) throw new ArgumentNullException(nameof(codes));
            if (!manager.Equals(tagService.Runtime.Entities) || GetFor(manager) != null)
                throw new InvalidOperationException("Battle tags must be installed once in the tag service's world.");

            var ids = new Dictionary<int, int>(codes.Count);
            foreach (var pair in codes)
            {
                var tagId = tagService.InternTag(pair.Value);
                if (tagId <= 0) throw new ArgumentException($"Invalid tag key for battle tag code {pair.Key}.", nameof(codes));
                ids.Add(pair.Key, tagId);
            }

            manager.AddComponentObject(manager.CreateEntity(), new Context(tagService, ids));
        }

        internal static bool AddFixed(EntityManager manager, Entity root, int code) =>
            GetFor(manager)?.Add(manager, root, code) ?? false;

        internal static void CollectChanged(EntityManager manager, HashSet<int> changed)
        {
            var context = GetFor(manager);
            if (context == null) return;
            changed.UnionWith(context.Changed);
            context.Changed.Clear();
        }

        internal static Context GetFor(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<Context>());
            return query.IsEmptyIgnoreFilter ? null : manager.GetComponentObject<Context>(query.GetSingletonEntity());
        }

        internal static bool EvaluateRequirement(EntityManager manager, Entity target, in TagRequirementData requirement,
            Context context, in SingletonGameplayTagMap legacyMap)
        {
            // 仅未安装生产上下文的宿主使用旧 Map 和 ASC 缓冲。
            if (context == null) return legacyMap.AscEvaluateTagRequirement(manager, target, requirement);

            if (requirement.all.IsCreated)
                foreach (var code in requirement.all)
                    if (!context.Has(manager, target, code)) return false;

            if (requirement.any.IsCreated && requirement.any.Length > 0)
            {
                var matched = false;
                foreach (var code in requirement.any)
                {
                    if (!context.Has(manager, target, code)) continue;
                    matched = true;
                    break;
                }
                if (!matched) return false;
            }

            if (requirement.none.IsCreated)
                foreach (var code in requirement.none)
                    if (context.Has(manager, target, code)) return false;

            return true;
        }

        internal sealed class Context : IComponentData
        {
            private readonly ECSTagService _tags;
            private readonly Dictionary<int, int> _ids;
            internal readonly HashSet<int> Changed = new();

            public Context() { }

            internal Context(ECSTagService tags, Dictionary<int, int> ids) => (_tags, _ids) = (tags, ids);

            internal bool Add(EntityManager manager, Entity root, int code, Entity source = default)
            {
                if (!_ids.TryGetValue(code, out var tagId) || !manager.HasComponent<ECSCarrierService.CarrierRoot>(root) ||
                    !_tags.AddBattleTag(manager, root, tagId, source)) return false;
                MarkChanged(manager, root);
                return true;
            }

            internal bool Has(EntityManager manager, Entity root, int code, Entity source = default) =>
                _ids.TryGetValue(code, out var tagId) && _tags.HasBattleTag(manager, root, tagId, source);

            internal bool Matches(int actual, int query) => _ids.TryGetValue(actual, out var actualId) &&
                _ids.TryGetValue(query, out var queryId) && _tags.MatchesOrIsAncestor(actualId, queryId);

            internal void RemoveSource(EntityManager manager, Entity root, Entity source)
            {
                if (_tags.RemoveBattleTagSource(manager, root, source)) MarkChanged(manager, root);
            }

            private void MarkChanged(EntityManager manager, Entity root) =>
                Changed.Add(manager.GetComponentData<ECSCarrierService.CarrierRoot>(root).Id);
        }
    }
}
