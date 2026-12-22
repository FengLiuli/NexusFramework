using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace NexusFramework.DataCarrier
{
    public sealed partial class BaseCarrierService
    {
        // 同一次字段扫描服务于数值与存档。旧 Trait 的手工回调始终独占引用处理。
        private sealed class TraitLayout
        {
            public readonly Dictionary<string, NumericSlot> Numbers = new(StringComparer.Ordinal);
            public readonly FieldInfo[] References;

            public TraitLayout(Type type)
            {
                List<FieldInfo> references = null;
                bool automatic = !typeof(IIdRefTrait).IsAssignableFrom(type);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.DeclaredOnly |
                                           BindingFlags.Public | BindingFlags.NonPublic;
                for (var current = type; current != null && current != typeof(object); current = current.BaseType)
                {
                    foreach (var field in current.GetFields(flags))
                    {
                        if (field.IsInitOnly || field.IsNotSerialized ||
                            (!field.IsPublic && !field.IsDefined(typeof(SerializeField)))) continue;
                        if (field.FieldType == typeof(NumericData))
                            Numbers.Add(field.Name, new NumericSlot(field));
                        else if (automatic && typeof(IIdRefField).IsAssignableFrom(field.FieldType))
                            (references ??= new List<FieldInfo>()).Add(field);
                    }
                }
                References = references?.ToArray() ?? Array.Empty<FieldInfo>();
            }
        }

        private readonly Dictionary<Type, TraitLayout> traitLayouts = new();

        private TraitLayout Layout(Type type)
        {
            if (!traitLayouts.TryGetValue(type, out var layout))
                traitLayouts.Add(type, layout = new TraitLayout(type));
            return layout;
        }

        private IdRefSerializationData[] CaptureIdFields(IDataTrait copy, FieldInfo[] fields)
        {
            var saved = new IdRefSerializationData[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                var value = (IIdRefField)field.GetValue(copy);
                var domain = value.Domain;
                string key = null;
                if (value.Id != 0 && !ids.TryGetKey(domain, value.Id, out key))
                    Debug.LogWarning($"[Carrier] Cannot save {field.Name} in '{domain}' #{value.Id}: missing key.");
                saved[i] = new IdRefSerializationData { field = field.Name, domain = domain, key = key };
                value.Id = 0;
                field.SetValue(copy, value);
            }
            return saved;
        }

        private void RestoreIdFields(IDataTrait trait, IdRefSerializationData[] saved)
        {
            var fields = Layout(trait.GetType()).References;
            if (fields.Length == 0) return;

            // 只信任当前类型声明的域。字段缺失或重复时绝不沿用正文中的旧整数。
            var byName = new Dictionary<string, IdRefSerializationData>(StringComparer.Ordinal);
            foreach (var entry in saved ?? Array.Empty<IdRefSerializationData>())
            {
                if (string.IsNullOrEmpty(entry?.field)) continue;
                if (!byName.TryAdd(entry.field, entry)) byName[entry.field] = null;
            }
            foreach (var field in fields)
            {
                var value = (IIdRefField)field.GetValue(trait);
                value.Id = 0;
                if (!byName.TryGetValue(field.Name, out var entry) || entry == null ||
                    string.IsNullOrWhiteSpace(value.Domain) || entry.domain != value.Domain)
                {
                    Debug.LogWarning($"[Carrier] Invalid reference for {trait.GetType().Name}.{field.Name} " +
                                     $"in '{value.Domain}': missing, duplicate or wrong domain. Restored as 0.");
                }
                else if (!string.IsNullOrEmpty(entry.key))
                {
                    if (ids.TryGetId(value.Domain, entry.key, out int id))
                        value.Id = id;
                    else
                        Debug.LogWarning($"[Carrier] Cannot resolve {field.Name} key '{value.Domain}:{entry.key}'. Restored as 0.");
                }
                field.SetValue(trait, value);
            }
        }
    }
}
