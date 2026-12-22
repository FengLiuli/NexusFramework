using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace NexusFramework.GAS.ECS
{
    /// <summary>仅复制战斗配置与参数的数据图；类型和 Unity 资源仍由其原所有者管理。</summary>
    public static class BattleDefinitionCopy
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private static readonly MethodInfo CloneObject = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>取得独立的技能配置与全部嵌套参数，保留空值供调用者判定。</summary>
        public static AbilityComponentConfig[] Ability(IReadOnlyList<AbilityComponentConfig> entries)
        {
            if (entries == null) return null;
            var copy = new AbilityComponentConfig[entries.Count];
            for (var i = 0; i < entries.Count; i++) copy[i] = (AbilityComponentConfig)CopyData(entries[i], 0);
            return copy;
        }

        /// <summary>取得独立的效果配置，包括修饰器、Cue、子效果和授予的技能。</summary>
        public static GameplayEffectComponentConfig[] Effect(GameplayEffectComponentConfig[] entries) =>
            (GameplayEffectComponentConfig[])CopyData(entries, 0);

        /// <summary>复制实际参数子类，不依赖编辑器专用的 Excel 编解码。</summary>
        public static XParam Parameter(XParam parameter) => (XParam)CopyData(parameter, 0);

        /// <summary>复制时间轴定义、轨道、片段及其多态任务参数。</summary>
        public static XParamTimeline Timeline(XParamTimeline timeline) => (XParamTimeline)CopyData(timeline, 0);

        /// <summary>递归复制数据字段；拒绝不可复制的外部状态，避免把可变引用带进 World。</summary>
        private static object CopyData(object source, int depth)
        {
            if (source == null || source is string or Type or UnityEngine.Object or BoundAbilityDefinitions) return source;
            if (depth > 64) throw new ArgumentException("A battle definition is cyclic or too deep.");
            var type = source.GetType();
            if (type.IsPrimitive || type.IsEnum || source is decimal or UnityEngine.Vector2 or UnityEngine.Vector3 or UnityEngine.LayerMask)
                return source;
            if (source is Array array)
            {
                if (array.Rank != 1) throw new ArgumentException("Expected a one-dimensional battle data array.");
                var clone = (Array)array.Clone();
                if (array.Length == 0 || type.GetElementType().IsPrimitive) return clone;
                for (var i = 0; i < array.Length; i++) clone.SetValue(CopyData(array.GetValue(i), depth + 1), i);
                return clone;
            }
            if (source is IList list && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var clone = (IList)Activator.CreateInstance(type);
                foreach (var item in list) clone.Add(CopyData(item, depth + 1));
                return clone;
            }
            if (source is AbilityConfig ability)
                return new AbilityConfig((AbilityComponentConfig[])CopyData(ability.ComponentConfigs, depth + 1));
            if (source is not (AbilityComponentConfig or GameplayEffectComponentConfig or XParam or Track or TaskClipData or
                GameplayCueConfig or MMCConfig or ModifierSetting or GrantedAbility))
                throw new ArgumentException($"Unsupported battle data field type: {type.FullName}.");

            // 不构造项目对象，不执行 setter。只替换可能持有其他对象的数据字段。
            var result = CloneObject.Invoke(source, null);
            for (var cursor = type; cursor != null && cursor != typeof(object); cursor = cursor.BaseType)
            foreach (var field in cursor.GetFields(Fields))
            {
                if (field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType == typeof(string)) continue;
                var value = field.GetValue(source);
                var copy = CopyData(value, depth + 1);
                if (!ReferenceEquals(value, copy)) field.SetValue(result, copy);
            }
            return result;
        }
    }
}
