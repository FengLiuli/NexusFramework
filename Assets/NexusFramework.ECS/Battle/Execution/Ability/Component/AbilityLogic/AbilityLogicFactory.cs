using System;
using System.Collections.Generic;
using Unity.Entities;
using NexusFramework;

namespace NexusFramework.GAS.ECS
{
    public interface IAbilityWorldService : IService
    {
        EntityManager EntityManager { get; }
    }

    public interface IAbilityConfigProvider
    {
        GameplayEffectComponentConfig[] GetGameplayEffectConfig(int id);
        XParamTimeline GetTimelineAbilityParam(int id);
    }

    public static class AbilityLogicFactory
    {
        private static readonly Dictionary<string, Type> _logicTypes = new();
        private static readonly Dictionary<string, Type> _logicParamTypes = new();
        private static readonly Dictionary<string, Type> _taskParamTypes = new();
        private static readonly Dictionary<string, Type> _taskTypes = new();

        // 宿主每个 World 绑定一次；配置与目标解析随 World 生命周期释放。
        public static void BindWorld(EntityManager manager, IArchitecture architecture,
            IAbilityConfigProvider configProvider, IGASEntityResolver targetResolver)
        {
            var context = manager.CreateEntity();
            manager.AddComponentObject(context, new WorldContext(architecture, configProvider, targetResolver));
        }

        internal static WorldContext GetWorldContext(EntityManager manager)
        {
            if (manager.Equals(default(EntityManager))) return null;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<WorldContext>());
            return query.IsEmptyIgnoreFilter ? null : manager.GetComponentObject<WorldContext>(query.GetSingletonEntity());
        }

        internal sealed class WorldContext : IComponentData
        {
            public readonly IArchitecture Architecture;
            public readonly IAbilityConfigProvider ConfigProvider;
            public readonly IGASEntityResolver TargetResolver;

            public WorldContext() { }

            public WorldContext(IArchitecture architecture, IAbilityConfigProvider configProvider,
                IGASEntityResolver targetResolver)
            {
                Architecture = architecture;
                ConfigProvider = configProvider;
                TargetResolver = targetResolver;
            }
        }

        public static void Register(string typeName, Type logicType)
        {
            _logicTypes[typeName] = logicType;
        }

        public static Type GetAbilityLogicType(string typeName) =>
            _logicTypes.TryGetValue(typeName, out var type) ? type : null;

        public static void RegisterAbilityLogicParam(string typeName, Type paramType)
        {
            _logicParamTypes[typeName] = paramType;
        }

        public static Type GetAbilityLogicParamType(string typeName)
        {
            _logicParamTypes.TryGetValue(typeName, out var type);
            return type;
        }

        public static void RegisterAbilityTaskParam(string typeName, Type paramType)
        {
            _taskParamTypes[typeName] = paramType;
        }

        public static Type GetAbilityTaskParamType(string typeName)
        {
            _taskParamTypes.TryGetValue(typeName, out var type);
            return type;
        }

        public static void RegisterAbilityTask(string typeName, Type taskType)
        {
            _taskTypes[typeName] = taskType;
        }

        /// <summary>
        ///     按类型名创建时间轴任务。任务需要所属技能逻辑作为上下文。
        /// </summary>
        public static AbilityTaskBase TryCreateAbilityTask(string typeName, AbilityLogicBase logic)
        {
            if (!_taskTypes.TryGetValue(typeName, out var type))
                return null;

            try
            {
                return (AbilityTaskBase)Activator.CreateInstance(type, logic);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError(
                    $"[NF.GAS] 创建 AbilityTask '{typeName}' 失败：{e.Message}");
                return null;
            }
        }

        public static AbilityLogicBase TryCreateAbilityLogic(string typeName, Entity ability, EntityManager manager)
        {
            if (!_logicTypes.TryGetValue(typeName, out var type)) return null;
            var architecture = GetWorldContext(manager)?.Architecture;
            if (architecture != null)
            {
                var constructor = type.GetConstructor(new[] { typeof(Entity), typeof(IArchitecture) });
                if (constructor != null)
                    return (AbilityLogicBase)constructor.Invoke(new object[] { ability, architecture });
            }
            return (AbilityLogicBase)Activator.CreateInstance(type, ability, manager);
        }
    }
}
