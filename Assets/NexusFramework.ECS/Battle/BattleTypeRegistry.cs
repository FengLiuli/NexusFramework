using System;
using System.Collections.Generic;

namespace NexusFramework.GAS.ECS
{
    /// <summary>单一宿主的战斗类型目录；按类别将逻辑与参数作为不可拆分的一对注册。</summary>
    public sealed class BattleTypeRegistry : IDisposable
    {
        public CueHelper.Registry Cues { get; } = new();
        public Pairs Abilities { get; } = new(typeof(AbilityLogicBase), typeof(AbilityLogicBase<>));
        public Pairs Tasks { get; } = new(typeof(AbilityTaskBase), typeof(AbilityTaskBase<>));
        public Pairs Mmcs { get; } = new(typeof(ModMagnitudeCalculationBase), typeof(ModMagnitudeCalculationBase<>));
        public Pairs Catchers { get; } = new(typeof(TargetCatcherBase), typeof(TargetCatcherBase<>));

        /// <summary>只释放本宿主的目录；持有旧目录的加载器不能在关停后重新注册。</summary>
        public void Dispose()
        {
            Cues.Dispose();
            Abilities.Close();
            Tasks.Close();
            Mmcs.Close();
            Catchers.Close();
        }

        /// <summary>同类别采用精确键，拒绝异值覆盖，调用者不能分开登记逻辑和参数。</summary>
        public sealed class Pairs
        {
            private readonly Type _baseType;
            private readonly Type _generic;
            private readonly Dictionary<string, (Type Logic, Type Param)> _entries = new(StringComparer.Ordinal);
            private bool _closed;

            /// <summary>固定当前分类的基础类型和强类型参数契约。</summary>
            internal Pairs(Type baseType, Type generic) => (_baseType, _generic) = (baseType, generic);

            /// <summary>登记一个完整配对；重复同值幂等，冲突或类型不符时原记录不变。</summary>
            public void Register(string key, Type logic, Type param)
            {
                if (_closed) throw new ObjectDisposedException(nameof(BattleTypeRegistry));
                if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A battle type key is required.", nameof(key));
                if (_entries.TryGetValue(key, out var previous))
                {
                    if (previous != (logic, param)) throw new InvalidOperationException($"Conflicting {_baseType.Name} registration for '{key}'.");
                    return;
                }
                if (logic == null || logic.IsAbstract || logic.ContainsGenericParameters || !_baseType.IsAssignableFrom(logic))
                    throw new ArgumentException($"Invalid {_baseType.Name} implementation for '{key}'.", nameof(logic));
                if (param == null || param.IsAbstract || param.ContainsGenericParameters || !typeof(XParam).IsAssignableFrom(param))
                    throw new ArgumentException($"Invalid battle parameter for '{key}'.", nameof(param));
                for (var parent = logic; parent != null; parent = parent.BaseType)
                    if (parent.IsGenericType && parent.GetGenericTypeDefinition() == _generic &&
                        !parent.GetGenericArguments()[0].IsAssignableFrom(param))
                        throw new ArgumentException($"Incompatible battle parameter for '{key}'.", nameof(param));
                _entries.Add(key, (logic, param));
            }

            /// <summary>只查询本宿主已登记的逻辑，不回退静态表。</summary>
            public Type GetLogicType(string key) => key != null && _entries.TryGetValue(key, out var pair) ? pair.Logic : null;

            /// <summary>按同一键查询配套的参数类型，缺失返回空引用。</summary>
            public Type GetParamType(string key) => key != null && _entries.TryGetValue(key, out var pair) ? pair.Param : null;

            /// <summary>清空本分类并永久关闭写入。</summary>
            internal void Close()
            {
                _entries.Clear();
                _closed = true;
            }
        }
    }
}
