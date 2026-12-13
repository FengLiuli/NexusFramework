using System;
using System.Linq;
using NexusFramework;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;

namespace NexusFramework.GAS.Services
{
    public class CueService : AbstractService
    {
        public CueHelper.Registry CueTypes { get; private set; } = new();
        private bool _closed;

        protected override void OnInit()
        {
            if (_closed) CueTypes = new CueHelper.Registry();
            _closed = false;
            try
            {
                ScanAndRegisterAll();
            }
            catch
            {
                OnDeinit();
                throw;
            }
        }

        protected override void OnDeinit()
        {
            CueTypes.Dispose();
            _closed = true;
        }

        /// <summary>手动注册单个 Cue 类型</summary>
        public void RegisterCueType(string typeName, Type logicType, Type paramType)
        {
            CueTypes.Register(typeName, logicType, paramType);
        }

        /// <summary>手动注册单个 Cue 类型（泛型版本）</summary>
        public void RegisterCueType<T>(string typeName, Type paramType) where T : GameplayCueBase
        {
            RegisterCueType(typeName, typeof(T), paramType);
        }

        /// <summary>自动扫描 Architecture 所在程序集中所有 GameplayCueBase / ModMagnitudeCalculationBase 子类并注册</summary>
        public void ScanAndRegisterAll()
        {
            var assemblies = new[] { typeof(BattleRuntime).Assembly, typeof(CueService).Assembly, Architecture.GetType().Assembly };
            foreach (var type in assemblies.Distinct().SelectMany(assembly => assembly.GetTypes()))
            {
                if (type.IsAbstract) continue;

                if (typeof(GameplayCueBase).IsAssignableFrom(type))
                {
                    var paramType = InferParamType(type, typeof(GameplayCueBase<>));
                    if (paramType != null) RegisterCueType(type.Name, type, paramType);
                }

                if (typeof(ModMagnitudeCalculationBase).IsAssignableFrom(type))
                {
                    GeneralGasChoiceHelper.RegisterMmcType(type);
                    var paramType = InferParamType(type, typeof(ModMagnitudeCalculationBase<>));
                    if (paramType != null)
                        GasMmcHelper.RegisterMmc(type.Name, type, paramType);
                }
            }
        }

        private static Type InferParamType(Type subType, Type genericBaseDef)
        {
            var baseType = subType.BaseType;
            while (baseType != null)
            {
                if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == genericBaseDef)
                    return baseType.GetGenericArguments()[0];
                baseType = baseType.BaseType;
            }
            return null;
        }
    }
}
