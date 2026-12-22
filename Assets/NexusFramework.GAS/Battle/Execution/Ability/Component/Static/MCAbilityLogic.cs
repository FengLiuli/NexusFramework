using System;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public class MCAbilityLogic : IComponentData
    {
        public AbilityLogicBase logic;

        public MCAbilityLogic(AbilityLogicBase logic)
        {
            this.logic = logic;
        }

        public MCAbilityLogic()
        {
        }
    }

    /// <summary>显式声明的技能逻辑必须能完整构造；纯数据技能不放这个组件。</summary>
    public sealed class MCConfAbilityLogic : AbilityComponentConfig
    {
        public string AbilityLogicType;
        public XParam Param;
        internal BoundAbilityDefinitions Definitions;
        private Type _legacyLogic;
        private Type _legacyParam;

        /// <summary>无宿主加载器在解析当下显式取得兼容配对，执行时不再读取全局状态。</summary>
        public static MCConfAbilityLogic FromLegacy(string key, XParam parameter) => new()
        {
            AbilityLogicType = key,
            Param = parameter,
            _legacyLogic = AbilityLogicFactory.GetAbilityLogicType(key),
            _legacyParam = AbilityLogicFactory.GetAbilityLogicParamType(key)
        };

        /// <summary>宿主自己的映射优先；仅兼容加载器可携带已显式捕获的旧类型。</summary>
        internal Type ResolveType(BattleTypeRegistry types) => types == null
            ? _legacyLogic ?? AbilityLogicFactory.GetAbilityLogicType(AbilityLogicType)
            : types.Abilities.GetLogicType(AbilityLogicType) ?? _legacyLogic;

        /// <summary>检查配置参数与泛型约束、构造签名及时间轴引用，不在预检阶段创建实体。</summary>
        internal bool CanLoad(IAbilityConfigProvider provider, bool hasArchitecture, BattleTypeRegistry types)
        {
            if (string.IsNullOrWhiteSpace(AbilityLogicType) || Param == null) return false;
            var type = ResolveType(types);
            if (type == null || type.IsAbstract || type.ContainsGenericParameters ||
                !typeof(AbilityLogicBase).IsAssignableFrom(type)) return false;
            if (type.GetConstructor(new[] { typeof(Entity), typeof(EntityManager) }) == null &&
                (!hasArchitecture || type.GetConstructor(new[] { typeof(Entity), typeof(IArchitecture) }) == null)) return false;
            var registered = types == null
                ? _legacyParam ?? AbilityLogicFactory.GetAbilityLogicParamType(AbilityLogicType)
                : types.Abilities.GetParamType(AbilityLogicType) ?? _legacyParam;
            return (registered == null || registered.IsInstanceOfType(Param)) && Accepts(type, Param, provider);
        }

        /// <summary>检查逻辑实际接受的输入；非泛型技能可以在激活时接收与配置不同的操作参数。</summary>
        internal static bool Accepts(Type type, XParam parameter, IAbilityConfigProvider provider)
        {
            for (var parent = type; parent != null; parent = parent.BaseType)
                if (parent.IsGenericType && parent.GetGenericTypeDefinition() == typeof(AbilityLogicBase<>) &&
                    !parent.GetGenericArguments()[0].IsInstanceOfType(parameter)) return false;
            if (!typeof(ALTimeline).IsAssignableFrom(type)) return true;
            return parameter is XParamALTimelineID timeline && timeline.ID > 0 &&
                provider?.GetTimelineAbilityParam(timeline.ID) is { LifeTime: > 0 };
        }

        /// <summary>只在构造和参数注入都成功后挂载逻辑；失败由外层回收尚未链接的实体。</summary>
        internal bool TryLoad(EntityManager manager, Entity ability)
        {
            var context = AbilityLogicFactory.GetWorldContext(manager);
            if (!CanLoad(Definitions ?? context?.ConfigProvider, context?.Architecture != null, context?.Types)) return false;
            AbilityLogicBase logic;
            try
            {
                logic = AbilityLogicFactory.CreateAbilityLogic(ResolveType(context?.Types), ability, manager, context?.Architecture);
                if (logic == null) return false;
                logic.BoundDefinitions = Definitions;
                logic.SetParam(Param);
            }
            catch (Exception exception)
            {
                // 自定义构造与参数回调不属于 ECS 结构写入，失败不能让整帧中断。
                UnityEngine.Debug.LogWarning($"[NF.GAS] Ability '{AbilityLogicType}' initialization failed: {exception.GetBaseException().Message}");
                return false;
            }
            manager.AddComponentObject(ability, new MCAbilityLogic(logic));
            return true;
        }

        /// <summary>直接装配的兼容入口；无回执可返回时以异常告知调用者配置无效。</summary>
        public override void LoadToGameplayAbilityEntity(EntityManager entityManager, Entity ability)
        {
            if (!TryLoad(entityManager, ability))
                throw new InvalidOperationException($"Cannot load ability logic '{AbilityLogicType}'.");
        }
    }
}
