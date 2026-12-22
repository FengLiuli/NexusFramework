using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;

namespace NexusFramework.GAS
{
    /// <summary>按对象种类解析预设。由项目或可选 Config 桥接实现。</summary>
    public interface IGameplayPresetCatalog
    {
        bool TryGet(string typeName, string row, out GameplayPreset preset);
    }

    /// <summary>图鉴只定义起始字段和引用。提交时按宿主已注册的规则生成每个对象的独立输入。</summary>
    public sealed class GameplayPreset
    {
        internal readonly Dictionary<Type, IReadOnlyDictionary<string, double>> Values = new();
        internal readonly int[] Abilities;
        internal readonly int[] Tags;

        public GameplayPreset(IEnumerable<int> abilities = null, IEnumerable<int> tags = null)
        {
            Abilities = abilities?.ToArray() ?? Array.Empty<int>();
            Tags = tags?.ToArray() ?? Array.Empty<int>();
        }

        public GameplayPreset With<T>(IReadOnlyDictionary<string, double> fields) where T : class, IDataTrait
        {
            if (fields == null) throw new ArgumentNullException(nameof(fields));
            Values.Add(typeof(T), fields.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal));
            return this;
        }
    }

    public abstract partial class GASArchitecture
    {
        private readonly Dictionary<Type, BattleAttributeSet> _boundTraits = new();

        /// <summary>把现有配方中的组码和字段码绑定到普通 Trait。应在宿主完成基础装配后调用。</summary>
        public bool RegisterGameplayTrait<T>(int group, IReadOnlyList<BattleAttributeDefinition> fields,
            Func<IReadOnlyDictionary<string, double>, T> read) where T : class, IDataTrait
        {
            if (fields == null || _boundTraits.ContainsKey(typeof(T)) || !Battle.RegisterTrait(group, fields, read))
                return false;
            _boundTraits.Add(typeof(T), new BattleAttributeSet(group, fields));
            return true;
        }

        public CarrierBatchResult RequestCreateFromPreset(IGameplayPresetCatalog catalog, string typeName, string row)
        {
            var store = GetService<ICarrierService>();
            if (string.IsNullOrWhiteSpace(typeName) || !store.IsTypeRegistered(typeName)) return CarrierBatchResult.Rejected;
            var definition = ResolvePreset(catalog, typeName, row);
            return definition == null ? CarrierBatchResult.Rejected : Battle.CreateConfigured(typeName, definition);
        }

        /// <summary>原对象的类型决定查询哪个图鉴。已挂载的 Trait 保留当前数值和身份。</summary>
        public CarrierBatchResult RequestAttachFromPreset(IGameplayPresetCatalog catalog, int carrierId, string row)
        {
            var store = GetService<ICarrierService>();
            if (!store.IsCarrierValid(carrierId)) return CarrierBatchResult.Rejected;
            var typeName = store.GetTypeName(store.GetCarrierTypeId(carrierId));
            var definition = ResolvePreset(catalog, typeName, row);
            return definition == null ? CarrierBatchResult.Rejected : Battle.EnableConfigured(carrierId, definition);
        }

        private BattleActorDefinition ResolvePreset(IGameplayPresetCatalog catalog, string typeName, string row)
        {
            if (catalog == null || string.IsNullOrWhiteSpace(row) ||
                !catalog.TryGet(typeName, row, out var preset) || preset == null) return null;
            var traits = new List<BattleAttributeSet>();
            foreach (var pair in preset.Values)
            {
                if (!_boundTraits.TryGetValue(pair.Key, out var mapping) || mapping.Attributes.Count != pair.Value.Count)
                    return null;
                var fields = new List<BattleAttributeDefinition>();
                foreach (var schema in mapping.Attributes)
                {
                    if (!pair.Value.TryGetValue(schema.Field, out var raw) || double.IsNaN(raw) ||
                        raw < -float.MaxValue || raw > float.MaxValue || raw < schema.Min || raw > schema.Max)
                        return null;
                    fields.Add(new BattleAttributeDefinition(schema.Field, schema.Code, (float)raw, schema.Min, schema.Max));
                }
                traits.Add(new BattleAttributeSet(mapping.Set, fields));
            }
            var abilities = new Dictionary<int, AbilityComponentConfig[]>();
            var config = GetModel<ConfigModel>();
            foreach (var id in preset.Abilities)
            {
                var entries = config.GetAbilityConfig(id);
                if (entries == null || entries.Length == 0 || !abilities.TryAdd(id, entries)) return null;
            }
            return BattleActorDefinition.FromTraits(traits, preset.Tags, abilities);
        }
    }
}
