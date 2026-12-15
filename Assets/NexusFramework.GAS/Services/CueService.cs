using System;
using System.Linq;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;

namespace NexusFramework.GAS.Services
{
    /// <summary>拥有本宿主的表现与战斗逻辑类型目录；运行时解析不依赖其他架构的启动顺序。</summary>
    public class CueService : AbstractService
    {
        public BattleTypeRegistry Types { get; private set; } = new();
        public CueHelper.Registry CueTypes => Types.Cues;
        private bool _closed;

        /// <summary>初始化本宿主的类型目录；扫描失败也要释放已注册的名称。</summary>
        protected override void OnInit()
        {
            if (_closed) Types = new BattleTypeRegistry();
            _closed = false;
            try { ScanAndRegisterAll(); }
            catch
            {
                OnDeinit();
                throw;
            }
        }

        /// <summary>仅释放本宿主的目录；不改变其他 World 的解析结果。</summary>
        protected override void OnDeinit()
        {
            Types.Dispose();
            _closed = true;
        }

        /// <summary>手动注册单个 Cue 类型。</summary>
        public void RegisterCueType(string typeName, Type logicType, Type paramType) => CueTypes.Register(typeName, logicType, paramType);

        /// <summary>手动注册单个 Cue 类型（泛型版本）。</summary>
        public void RegisterCueType<T>(string typeName, Type paramType) where T : GameplayCueBase =>
            RegisterCueType(typeName, typeof(T), paramType);

        /// <summary>扫描框架和宿主程序集，自动登记闭合泛型配对。短名有歧义时只保留全名。</summary>
        public void ScanAndRegisterAll()
        {
            var assemblies = new[] { typeof(BattleRuntime).Assembly, typeof(CueService).Assembly, Architecture.GetType().Assembly };
            var candidates = assemblies.Distinct().SelectMany(assembly => assembly.GetTypes())
                .Where(type => !type.IsAbstract && !type.ContainsGenericParameters).ToArray();
            RegisterCategory(typeof(GameplayCueBase<>), RegisterCueType);
            RegisterCategory(typeof(ModMagnitudeCalculationBase<>), Types.Mmcs.Register);
            RegisterCategory(typeof(AbilityLogicBase<>), Types.Abilities.Register);
            RegisterCategory(typeof(AbilityTaskBase<>), Types.Tasks.Register);
            RegisterCategory(typeof(TargetCatcherBase<>), Types.Catchers.Register);

            // 同一个程序集中可以有不同命名空间的同名类型；不能让遍历顺序决定短名含义。
            void RegisterCategory(Type definition, Action<string, Type, Type> register)
            {
                var pairs = candidates.Select(type => (Logic: type, Param: InferParamType(type, definition)))
                    .Where(pair => pair.Param != null && !pair.Param.IsAbstract);
                foreach (var group in pairs.GroupBy(pair => pair.Logic.Name))
                {
                    var unique = group.Count() == 1;
                    foreach (var pair in group)
                    {
                        register(pair.Logic.FullName, pair.Logic, pair.Param);
                        if (unique) register(pair.Logic.Name, pair.Logic, pair.Param);
                        if (definition == typeof(ModMagnitudeCalculationBase<>))
                            GeneralGasChoiceHelper.RegisterMmcType(pair.Logic);
                    }
                }
            }
        }

        /// <summary>沿继承链取得当前逻辑类别的泛型实参；无泛型声明的类型只支持手动配对。</summary>
        private static Type InferParamType(Type subType, Type genericBaseDef)
        {
            for (var current = subType.BaseType; current != null; current = current.BaseType)
                if (current.IsGenericType && current.GetGenericTypeDefinition() == genericBaseDef)
                    return current.GetGenericArguments()[0];
            return null;
        }
    }
}
