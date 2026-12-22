using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public struct SingletonGameplayTagMap : IComponentData
    {
        public NativeHashMap<int, ComGameplayTag> Map;
    }

    public struct ComGameplayTag : IComponentData
    {
        public int Code;
        public NativeArray<int> Parents;
        public NativeArray<int> Children;
    }

    public static class SingletonGameplayTagMapExtension
    {
        public static bool IsTagAIncludeTagB(this SingletonGameplayTagMap map, int tagA, int tagB)
        {
            if (map.Map.ContainsKey(tagA) && map.Map.ContainsKey(tagB))
                return map.Map[tagA].HasTag(map.Map[tagB]);
            return false;
        }

        private static bool HasTag(this ComGameplayTag gTag, ComGameplayTag tag)
        {
            if (gTag.Code == tag.Code) return true;
            foreach (var pTag in gTag.Parents)
                if (pTag == tag.Code)
                    return true;
            return false;
        }

        public static bool AscEvaluateTagRequirement(this SingletonGameplayTagMap map, EntityManager entityManager, Entity asc,
            in TagRequirementData query)
        {
            bool passAll = !query.all.IsCreated || query.all.Length == 0 || map.AscHasAllTags(entityManager, asc, query.all);
            bool passAny = !query.any.IsCreated || query.any.Length == 0 || map.AscHasAnyTags(entityManager, asc, query.any);
            bool passNone = !query.none.IsCreated || query.none.Length == 0 || !map.AscHasAnyTags(entityManager, asc, query.none);
            return passAll && passAny && passNone;
        }

        public static bool AscHasAllTags(this SingletonGameplayTagMap map, EntityManager entityManager, Entity asc,
            NativeArray<int> tags)
        {
            if (tags.Length == 0) return true;

            var fixedTags = entityManager.GetBuffer<BFixedTag>(asc);
            var tempTags = entityManager.GetBuffer<BTemporaryTag>(asc);

            foreach (var tag in tags)
            {
                var hasTag = false;
                foreach (var fixedTag in fixedTags)
                    if (map.IsTagAIncludeTagB(fixedTag.tag, tag))
                    {
                        hasTag = true;
                        break;
                    }

                if (!hasTag)
                    foreach (var tempTag in tempTags)
                        if (map.IsTagAIncludeTagB(tempTag.tag, tag))
                        {
                            hasTag = true;
                            break;
                        }

                if (!hasTag) return false;
            }

            return true;
        }

        public static bool AscHasAnyTags(this SingletonGameplayTagMap map, EntityManager entityManager, Entity asc,
            NativeArray<int> tags)
        {
            if (tags.Length == 0) return true;

            var fixedTags = entityManager.GetBuffer<BFixedTag>(asc);
            var tempTags = entityManager.GetBuffer<BTemporaryTag>(asc);

            foreach (var tag in tags)
            {
                foreach (var fixedTag in fixedTags)
                    if (map.IsTagAIncludeTagB(fixedTag.tag, tag))
                        return true;

                foreach (var tempTag in tempTags)
                    if (map.IsTagAIncludeTagB(tempTag.tag, tag))
                        return true;
            }

            return false;
        }

        public static bool EffectEvaluateTagRequirement(this SingletonGameplayTagMap map, EntityManager entityManager,
            Entity gameplayEffect, in TagRequirementData query) =>
            map.EffectEvaluateTagRequirement(entityManager, gameplayEffect, query, null);

        internal static bool EffectEvaluateTagRequirement(this SingletonGameplayTagMap map, EntityManager entityManager,
            Entity gameplayEffect, in TagRequirementData query, BattleTags.Context context)
        {
            var assetTags = GetEffectAssetTags(entityManager, gameplayEffect);
            var grantedTags = GetEffectGrantedTags(entityManager, gameplayEffect);
            return MatchEffectTags(map, context, assetTags, grantedTags, query.all, requireAll: true) &&
                   MatchEffectTags(map, context, assetTags, grantedTags, query.any, requireAll: false) &&
                   (query.none.Length == 0 || !MatchEffectTags(map, context, assetTags, grantedTags, query.none, requireAll: false));
        }

        public static bool EffectHasAllTags(this SingletonGameplayTagMap map, EntityManager entityManager,
            Entity gameplayEffect, NativeArray<int> tags) =>
            tags.Length == 0 || MatchEffectTags(map, null, GetEffectAssetTags(entityManager, gameplayEffect),
                GetEffectGrantedTags(entityManager, gameplayEffect), tags, requireAll: true);

        public static bool EffectHasAnyTags(this SingletonGameplayTagMap map, EntityManager entityManager,
            Entity gameplayEffect, NativeArray<int> tags) =>
            tags.Length == 0 || MatchEffectTags(map, null, GetEffectAssetTags(entityManager, gameplayEffect),
                GetEffectGrantedTags(entityManager, gameplayEffect), tags, requireAll: false);

        private static NativeArray<int> GetEffectAssetTags(EntityManager entityManager, Entity effect) =>
            entityManager.HasComponent<CEffectAssetTags>(effect)
                ? entityManager.GetComponentData<CEffectAssetTags>(effect).tags : default;

        private static NativeArray<int> GetEffectGrantedTags(EntityManager entityManager, Entity effect) =>
            entityManager.HasComponent<CEffectGrantedTags>(effect)
                ? entityManager.GetComponentData<CEffectGrantedTags>(effect).tags : default;

        private static bool MatchEffectTags(in SingletonGameplayTagMap map, BattleTags.Context context,
            NativeArray<int> assetTags, NativeArray<int> grantedTags, NativeArray<int> query, bool requireAll)
        {
            if (query.Length == 0) return true;

            foreach (var tag in query)
            {
                var matches = ContainsMatchingTag(map, context, assetTags, tag) ||
                              ContainsMatchingTag(map, context, grantedTags, tag);
                if (matches != requireAll) return !requireAll;
            }

            return requireAll;
        }

        private static bool ContainsMatchingTag(in SingletonGameplayTagMap map, BattleTags.Context context,
            NativeArray<int> actualTags, int query)
        {
            if (!actualTags.IsCreated) return false;
            foreach (var actual in actualTags)
                if (context != null ? context.Matches(actual, query) : map.IsTagAIncludeTagB(actual, query))
                    return true;
            return false;
        }
    }
}
