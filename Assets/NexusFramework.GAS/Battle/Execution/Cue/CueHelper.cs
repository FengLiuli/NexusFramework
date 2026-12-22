using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace NexusFramework.GAS.ECS
{
    public static class CueHelper
    {
        private static readonly HashSet<Registry> Registries = new();
        private static readonly Registry Global = new();

        public sealed class Registry : IDisposable
        {
            internal readonly Dictionary<string, (Type Logic, Type Param)> Entries = new();
            private bool _disposed;

            public void Register(string name, Type logic, Type param)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(Registry));
                if (string.IsNullOrEmpty(name)) throw new ArgumentException("A cue name is required.", nameof(name));
                if (logic == null) throw new ArgumentNullException(nameof(logic));
                if (param == null) throw new ArgumentNullException(nameof(param));
                if (Entries.TryGetValue(name, out var existing) && existing != (logic, param))
                    throw new InvalidOperationException($"Conflicting cue registration for '{name}': {existing.Logic} ({existing.Param}) vs {logic} ({param}).");
                Entries[name] = (logic, param);
                Registries.Add(this);
            }

            public Type GetCueType(string name) =>
                name != null && Entries.TryGetValue(name, out var entry) ? entry.Logic : null;

            public Type GetCueLogicParamType(string name) =>
                name != null && Entries.TryGetValue(name, out var entry) ? entry.Param : null;

            public Type GetCueLogicParamType(Type logic) => UniqueParameter(Entries.Values, logic);

            public List<string> GetCueTypeNames() => Entries.Keys.ToList();

            public void Dispose()
            {
                Registries.Remove(this);
                Entries.Clear();
                _disposed = true;
            }
        }

        // 老入口没有宿主信息，逻辑和参数必须共同唯一，不能按注册顺序挑选。
        private static (Type Logic, Type Param) Resolve(string name)
        {
            if (string.IsNullOrEmpty(name)) return default;
            (Type Logic, Type Param) result = default;
            foreach (var registry in Registries)
            {
                if (!registry.Entries.TryGetValue(name, out var entry)) continue;
                if (result.Logic != null && result != entry) return default;
                result = entry;
            }
            return result;
        }

        public static void RegisterCue(string sType, Type logicType, Type cueParamType) =>
            Global.Register(sType, logicType, cueParamType);

        public static void RegisterCue<T>(string sType, Type cueParam) where T : GameplayCueBase
        {
            RegisterCue(sType, typeof(T), cueParam);
        }

        public static Type GetCueType(string sType) => Resolve(sType).Logic;

        public static int GetCueTypeCode(string sType)
        {
            return 0; // TODO: [NF.GAS] Implement cue type code lookup via config
        }

        public static List<string> GetCueTypeNames()
        {
            return Registries.SelectMany(r => r.Entries.Keys).Distinct()
                .Where(name => Resolve(name).Logic != null).ToList();
        }

        public static Type GetCueLogicParamType(string cueType) => Resolve(cueType).Param;

        public static Type GetCueLogicParamType(Type cueType) =>
            UniqueParameter(Registries.SelectMany(r => r.Entries.Values), cueType);

        private static Type UniqueParameter(IEnumerable<(Type Logic, Type Param)> entries, Type cueType)
        {
            Type param = null;
            foreach (var entry in entries)
            {
                if (entry.Logic != cueType) continue;
                // 别名指定了不同参数时，只有按注册名查询才无歧义。
                if (param != null && param != entry.Param) return null;
                param = entry.Param;
            }
            return param;
        }

        public static Type GetCueLogicParamType(int cueTypeCode)
        {
            return null; // TODO: [NF.GAS] Implement via config index
        }

        public static XParam CreateCueParameter(string type, List<object> paramData = null)
        {
            var cueParamConfigType = GetCueLogicParamType(type);
            if (cueParamConfigType == null) return null;
            var cueParamEditor = (XParam)Activator.CreateInstance(cueParamConfigType);
#if UNITY_EDITOR
            if (paramData != null) cueParamEditor.DecodeExcelData(paramData);
#endif
            return cueParamEditor;
        }

        public static GameplayCueBase TryCreateCue(Type type, XParam param, IGASEntityResolver resolver = null)
        {
            GameplayCueBase instance = null;
            try
            {
                if (Activator.CreateInstance(type) is GameplayCueBase cue)
                {
                    instance = cue;
                    if (resolver != null) cue.SetEntityResolver(resolver);
                    cue.InitParameters(param);
                    return cue;
                }
            }
            catch (MissingMethodException e) when (instance == null)
            {
                Debug.LogError($"[NF.GAS] 创建Cue失败: {type?.FullName}. Error: {e.Message}");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[NF.GAS] Cue {type?.FullName} initialization failed: {e.GetBaseException().Message}");
                try { instance?.OnDestroy(Time.time); }
                catch (System.Exception cleanup)
                {
                    Debug.LogWarning($"[NF.GAS] Cue {type?.FullName}.OnDestroy failed: {cleanup.GetBaseException().Message}");
                }
            }
            return null;
        }

        public static GameplayCueBase TryCreateCue(string cueType, XParam param, IGASEntityResolver resolver = null)
        {
            var logic = GetCueType(cueType);
            return logic == null ? null : TryCreateCue(logic, param, resolver);
        }

        public static MCCue InitInstantCueFromEffect(MCCue cue, Entity cueEntity, Entity ge)
        {
            cue.cue.SetSourceEntity(ge, CueSourceType.GameplayEffect);
            cue.cue.SetCueEntity(cueEntity);
            return cue;
        }

        /// <summary>
        ///     按配置创建一个 Cue 实体并挂到目标 ASC 上。
        ///     创建后需由调用方决定何时 <see cref="PlayCue"/>／<see cref="StopCue"/>。
        /// </summary>
        /// <param name="config">ECS 侧的 Cue 配置。注意与 <c>Config.GameplayCueConfig</c>（IConfigLoader 用的结构体）同名不同物。</param>
        /// <param name="source">表现来源实体（GE 或技能），供 Cue 逻辑溯源。</param>
        public static Entity CreateCueEntity(EntityManager entityManager, GameplayCueConfig config,
            Entity targetAsc, Entity source = default, IGASEntityResolver resolver = null)
        {
            if (config?.CueType == null)
            {
                Debug.LogError("[NF.GAS] CreateCueEntity: CueType 为空");
                return Entity.Null;
            }

            resolver ??= AbilityLogicFactory.GetWorldContext(entityManager)?.TargetResolver;
            var cueLogic = TryCreateCue(config.CueType, config.Param, resolver);
            if (cueLogic == null) return Entity.Null;

            var entity = entityManager.CreateEntity();

            entityManager.AddComponent<ECCuePlayable>(entity);
            entityManager.SetComponentEnabled<ECCuePlayable>(entity, false);

            entityManager.AddComponent<ECCuePlaying>(entity);
            entityManager.SetComponentEnabled<ECCuePlaying>(entity, false);

            entityManager.AddComponent<ECKillCue>(entity);
            entityManager.SetComponentEnabled<ECKillCue>(entity, false);

            entityManager.AddComponent<MCCue>(entity);

            cueLogic.BindWorld(entityManager);
            var cue = new MCCue(cueLogic);
            cue.cue.SetCueEntity(entity);
            cue.cue.SetSourceEntity(source, CueSourceType.GameplayEffect);
            cue.cue.AddToTargetAsc(targetAsc);
            entityManager.SetComponentData(entity, cue);

            return entity;
        }

        public static void StopCue(EntityManager entityManager, Entity cueEntity)
        {
            if (entityManager.IsComponentEnabled<ECCuePlaying>(cueEntity))
                entityManager.SetComponentEnabled<ECCuePlayable>(cueEntity, false);
        }

        public static void PlayCue(EntityManager entityManager, Entity cueEntity)
        {
            if (!entityManager.IsComponentEnabled<ECCuePlaying>(cueEntity))
                entityManager.SetComponentEnabled<ECCuePlayable>(cueEntity, true);
        }

        private static bool EvaluateAscTagRequirement(EntityManager entityManager, Entity asc,
            in TagRequirementData requirement, BattleTags.Context context)
        {
            if (context != null) return BattleTags.EvaluateRequirement(entityManager, asc, requirement, context, default);

            // 未安装生产 Tag 上下文的宿主保留原来的固定 Tag 精确匹配。
            bool passAll = !requirement.all.IsCreated || requirement.all.Length == 0 || HasAllTags(entityManager, asc, requirement.all);
            bool passAny = !requirement.any.IsCreated || requirement.any.Length == 0 || HasAnyTags(entityManager, asc, requirement.any);
            bool passNone = !requirement.none.IsCreated || requirement.none.Length == 0 || !HasAnyTags(entityManager, asc, requirement.none);
            return passAll && passAny && passNone;
        }

        private static bool HasAllTags(EntityManager entityManager, Entity asc, NativeArray<int> requiredTags)
        {
            if (!entityManager.HasBuffer<BFixedTag>(asc)) return false;
            var fixedTags = entityManager.GetBuffer<BFixedTag>(asc);
            foreach (var reqTag in requiredTags)
            {
                bool found = false;
                for (int i = 0; i < fixedTags.Length; i++)
                    if (fixedTags[i].tag == reqTag) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }

        private static bool HasAnyTags(EntityManager entityManager, Entity asc, NativeArray<int> tags)
        {
            if (!entityManager.HasBuffer<BFixedTag>(asc)) return false;
            var fixedTags = entityManager.GetBuffer<BFixedTag>(asc);
            foreach (var tag in tags)
                for (int i = 0; i < fixedTags.Length; i++)
                    if (fixedTags[i].tag == tag)
                        return true;
            return false;
        }

        public static void TryPlayCueOnAsc(EntityManager entityManager, Entity targetAsc, Entity cueEntity, Entity sourceGE)
        {
            var hasRequiredTags = entityManager.HasComponent<CPlayRequiredTags>(cueEntity);
            var hasImmunityTags = entityManager.HasComponent<CPlayImmunitedTags>(cueEntity);
            var context = hasRequiredTags || hasImmunityTags ? BattleTags.GetFor(entityManager) : null;
            if (hasRequiredTags)
            {
                var requiredTags = entityManager.GetComponentData<CPlayRequiredTags>(cueEntity);
                if (!EvaluateAscTagRequirement(entityManager, targetAsc, requiredTags.requirement, context)) return;
            }
            if (hasImmunityTags)
            {
                var immunityTags = entityManager.GetComponentData<CPlayImmunitedTags>(cueEntity);
                if (!EvaluateAscTagRequirement(entityManager, targetAsc, immunityTags.requirement, context)) return;
            }

            var cueLogic = entityManager.GetComponentData<MCCue>(cueEntity);
            cueLogic.cue.SetCueEntity(cueEntity);
            if (!cueLogic.cue.TryReset()) return;
            cueLogic.cue.SetSourceEntity(sourceGE, CueSourceType.GameplayEffect);
            cueLogic.cue.AddToTargetAsc(targetAsc);
            cueLogic.cue.Play(true);
        }
    }
}
