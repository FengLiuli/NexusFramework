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

    /// <summary>按技能所属 World 构造逻辑和任务，静态注册仅供无宿主兼容路径使用。</summary>
    public static class AbilityLogicFactory
    {
        private static readonly Dictionary<string, Type> _logicTypes = new();
        private static readonly Dictionary<string, Type> _logicParamTypes = new();
        private static readonly Dictionary<string, Type> _taskParamTypes = new();
        private static readonly Dictionary<string, Type> _taskTypes = new();

        /// <summary>兼容未提供类型目录的旧 World，保留静态解析。</summary>
        public static void BindWorld(EntityManager manager, IArchitecture architecture,
            IAbilityConfigProvider configProvider, IGASEntityResolver targetResolver) =>
            BindWorld(manager, architecture, configProvider, targetResolver, null);

        /// <summary>将配置、表现对象与类型解析绑定到同一 World。</summary>
        internal static void BindWorld(EntityManager manager, IArchitecture architecture,
            IAbilityConfigProvider configProvider, IGASEntityResolver targetResolver, BattleTypeRegistry types)
        {
            var context = manager.CreateEntity();
            manager.AddComponentObject(context, new WorldContext(architecture, configProvider, targetResolver, types));
        }

        internal static WorldContext GetWorldContext(EntityManager manager)
        {
            if (manager.Equals(default(EntityManager))) return null;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<WorldContext>());
            return query.IsEmptyIgnoreFilter ? null : manager.GetComponentObject<WorldContext>(query.GetSingletonEntity());
        }

        /// <summary>引用宿主拥有的服务，实体销毁不替其他 World 释放目录。</summary>
        internal sealed class WorldContext : IComponentData
        {
            public readonly IArchitecture Architecture;
            public readonly IAbilityConfigProvider ConfigProvider;
            public readonly IGASEntityResolver TargetResolver;
            public readonly BattleTypeRegistry Types;

            public WorldContext() { }

            /// <summary>捕获本宿主唯一的配置、绑定与逻辑目录。</summary>
            public WorldContext(IArchitecture architecture, IAbilityConfigProvider configProvider,
                IGASEntityResolver targetResolver, BattleTypeRegistry types)
            {
                Architecture = architecture;
                ConfigProvider = configProvider;
                TargetResolver = targetResolver;
                Types = types;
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
            if (logic?.Types is { } types)
            {
                // 生产任务不能跳过失效片段后仍报告授予成功，由装配入口处理失败。
                var implementation = types.Tasks.GetLogicType(typeName);
                if (implementation == null) throw new InvalidOperationException($"Unknown ability task '{typeName}'.");
                return (AbilityTaskBase)Activator.CreateInstance(implementation, logic);
            }
            if (!_taskTypes.TryGetValue(typeName, out var type)) return null;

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

        /// <summary>按所属 World 查询技能实现，仅没有宿主目录的旧调用才使用静态表。</summary>
        public static AbilityLogicBase TryCreateAbilityLogic(string typeName, Entity ability, EntityManager manager)
        {
            var context = GetWorldContext(manager);
            var type = context?.Types == null ? GetAbilityLogicType(typeName) : context.Types.Abilities.GetLogicType(typeName);
            return CreateAbilityLogic(type, ability, manager, context?.Architecture);
        }

        /// <summary>按解析后的具体类型构造技能，优先注入宿主，兼容旧的实体管理器构造函数。</summary>
        internal static AbilityLogicBase CreateAbilityLogic(Type type, Entity ability, EntityManager manager, IArchitecture architecture)
        {
            if (type == null) return null;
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
