using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using Unity.Entities;
using UnityEngine;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.GAS.ECS
{
    public readonly struct BattleAttributeDefinition
    {
        public BattleAttributeDefinition(int code, float initial, float? min = null, float? max = null) =>
            (Code, Initial, Min, Max, Field) = (code, initial, min, max, BattleAttributes.GetFieldKey(code));
        public BattleAttributeDefinition(string field, int code, float initial, float? min = null, float? max = null) =>
            (Field, Code, Initial, Min, Max) = (field, code, initial, min, max);
        public string Field { get; }
        public int Code { get; }
        public float Initial { get; }
        public float? Min { get; }
        public float? Max { get; }
    }

    public sealed class BattleAttributeSet
    {
        public BattleAttributeSet(int set, IReadOnlyList<BattleAttributeDefinition> attributes)
        {
            Set = set;
            Attributes = Array.AsReadOnly(attributes.ToArray());
        }
        public int Set { get; }
        public IReadOnlyList<BattleAttributeDefinition> Attributes { get; }
    }

    /// <summary>角色的装配输入，不持有调用者可修改的技能或标签数组。</summary>
    public sealed class BattleActorDefinition
    {
        /// <summary>复制角色的初始定义；不可用的技能保留为空并由请求预检拒绝。</summary>
        public BattleActorDefinition(int level, IEnumerable<BattleAttributeSet> sets = null, IEnumerable<int> tags = null,
            IReadOnlyDictionary<int, AbilityComponentConfig[]> abilities = null)
        {
            Level = level;
            Sets = sets?.ToArray() ?? Array.Empty<BattleAttributeSet>();
            Tags = tags?.Distinct().ToArray() ?? Array.Empty<int>();
            Abilities = abilities?.Select(entry => (entry.Key, BattleDefinitionCopy.Ability(entry.Value))).ToArray()
                ?? Array.Empty<(int, AbilityComponentConfig[])>();
        }
        internal int Level { get; }
        internal bool LegacyLevel { get; private set; } = true;
        public static BattleActorDefinition FromTraits(IEnumerable<BattleAttributeSet> traits,
            IEnumerable<int> tags, IReadOnlyDictionary<int, AbilityComponentConfig[]> abilities) =>
            new BattleActorDefinition(1, traits, tags, abilities) { LegacyLevel = false };
        internal BattleAttributeSet[] Sets { get; }
        internal int[] Tags { get; }
        internal (int Code, AbilityComponentConfig[] Configuration)[] Abilities { get; }

        /// <summary>每次提交独立绑定本次的技能引用，防止复用模板时串改在途命令。</summary>
        internal BattleActorDefinition ForSubmission() => Abilities.Length == 0 ? this :
            new BattleActorDefinition(Level, Sets, Tags, Abilities.ToDictionary(a => a.Code, a => a.Configuration))
                { LegacyLevel = LegacyLevel };

        /// <summary>在分配 Carrier 之前排除空技能、重复属性集和无效初值。</summary>
        internal bool IsValid => Level > 0 && Sets.All(set => set != null && ValidSet(set.Attributes)) &&
            Sets.Select(set => set.Set).Distinct().Count() == Sets.Length &&
            Abilities.All(ability => ability.Configuration is { Length: > 0 } && ability.Configuration.All(entry => entry != null));

        internal static bool ValidSet(IReadOnlyList<BattleAttributeDefinition> fields) => BattleAttributes.Validate(fields);
    }

    public sealed partial class BattleRuntime
    {
        /// <summary>为本次提交复制并解析初始技能，全部通过后才排入创建和启用操作。</summary>
        public CarrierBatchResult CreateConfigured(string typeKey, BattleActorDefinition definition, GameObject presentation = null)
        {
            definition = definition?.ForSubmission();
            if (!CanEnable(definition)) return CarrierBatchResult.Rejected;
            var pending = new CarrierPendingReference();
            return _runtime.SubmitExtension(new EnableCommand(pending, definition, presentation), CarrierOperation.CreateCarrier(typeKey, pending));
        }

        /// <summary>为已有根排入启用命令；拒绝未能绑定到本宿主的初始技能和引用。</summary>
        public CarrierBatchResult EnableConfigured(CarrierTarget target, BattleActorDefinition definition, GameObject presentation = null)
        {
            definition = definition?.ForSubmission();
            return CanEnable(definition) ? _runtime.SubmitExtension(new EnableCommand(target, definition, presentation)) : CarrierBatchResult.Rejected;
        }

        /// <summary>在排队前检查角色结构及本 World 已安装的属性集与标签代码。</summary>
        private bool CanEnable(BattleActorDefinition definition) => definition?.IsValid == true && _execution != null &&
            definition.Sets.All(_execution.CanAttachSet) && definition.Tags.All(_execution.HasTagCode) &&
            definition.Abilities.All(ability => _execution.CanGrant(ability.Configuration));

        public CarrierBatchResult AttachAttributes(CarrierTarget target, int set, IReadOnlyList<BattleAttributeDefinition> attributes)
        {
            if (attributes == null) return CarrierBatchResult.Rejected;
            var definition = new BattleAttributeSet(set, attributes);
            return BattleActorDefinition.ValidSet(definition.Attributes) && _execution?.CanAttachSet(definition) == true
                ? _runtime.SubmitExtension(new AttributesCommand(target, definition)) : CarrierBatchResult.Rejected;
        }

        public bool RegisterAttributeSet(int set, IReadOnlyList<BattleAttributeDefinition> attributes)
        {
            if (_execution == null || !BattleAttributes.Validate(attributes)) return false;
            return _execution.RegisterAttributeSet(set, attributes);
        }

        public bool RegisterTrait<T>(int group, IReadOnlyList<BattleAttributeDefinition> fields,
            Func<IReadOnlyDictionary<string, double>, T> read) where T : class, IDataTrait =>
            _execution != null && read != null && BattleAttributes.Validate(fields)
            && _execution.RegisterTrait(group, fields, read);

        public bool TryGetAttribute(int carrierId, int set, int code, out float value)
        {
            value = default;
            if (_execution == null || !_execution.TryGetAttributeValue(carrierId, set, code, out var current)) return false;
            value = (float)current;
            return true;
        }

        private sealed class AttributesCommand : CarrierExtensionCommand
        {
            internal readonly BattleAttributeSet Set;
            internal AttributesCommand(CarrierTarget target, BattleAttributeSet set) : base(target) => Set = set;
        }

        private sealed partial class Execution
        {
            private readonly Dictionary<int, ECSCarrierService.AttributeSetDefinition> _attributeSets = new();
            private readonly Dictionary<int, Dictionary<int, string>> _traitKeys = new();

            internal bool RegisterTrait<T>(int group, IReadOnlyList<BattleAttributeDefinition> fields,
                Func<IReadOnlyDictionary<string, double>, T> read) where T : class, IDataTrait
            {
                if (_attributeSets.ContainsKey(group)) return false;
                var defaults = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var field in fields)
                    if (string.IsNullOrWhiteSpace(field.Field) || !defaults.TryAdd(field.Field, field.Initial)) return false;
                if (!Carriers.RegisterAttributeSet(defaults, read) ||
                    !Carriers.TryGetTraitFields(typeof(T), out var definition)) return false;
                _attributeSets.Add(group, definition);
                _traitKeys.Add(group, fields.ToDictionary(f => f.Code, f => f.Field));
                return true;
            }

            private string FieldKey(int group, int code) =>
                _traitKeys.TryGetValue(group, out var keys)
                    ? keys.TryGetValue(code, out var key) ? key : null
                    : BattleAttributes.GetFieldKey(code);
            private ECSCarrierService Carriers => (ECSCarrierService)_architecture.GetService<ICarrierService>();

            internal bool RegisterAttributeSet(int set, IReadOnlyList<BattleAttributeDefinition> attributes)
            {
                if (_attributeSets.ContainsKey(set)) return false;
                var key = BattleAttributes.GetSetKey(set);
                var defaults = attributes.ToDictionary(field => BattleAttributes.GetFieldKey(field.Code), field => (double)field.Initial);
                if (!Carriers.RegisterAttributeSet(key, defaults) || !Carriers.TryGetAttributeSet(key, out var definition))
                    return false;
                _attributeSets.Add(set, definition);
                return true;
            }

            internal bool CanAttachSet(BattleAttributeSet set) =>
                _attributeSets.TryGetValue(set.Set, out var definition) &&
                (definition.TraitType == null || set.Attributes.Count == definition.FieldKeys.Count) &&
                set.Attributes.All(field => field.Field == FieldKey(set.Set, field.Code) &&
                    definition.TryGetSlot(field.Field, out _));

            internal bool TryGetAttributeValue(int carrierId, int set, int code, out double value)
            {
                value = default;
                return _attributeSets.TryGetValue(set, out var definition) &&
                    Carriers.TryGetAttributeValue(carrierId, definition, FieldKey(set, code), out value);
            }

            /// <summary>先构造全部初始技能，再安装根状态；失败只回收本次启用尚未交付的实体。</summary>
            private Status EnableActor(EntityManager manager, Entity root, EnableCommand command)
            {
                if (manager.HasBuffer<BGameplayEffect>(root) || manager.HasBuffer<BAbility>(root)) return Status.Conflict;
                var definition = command.Definition;
                var pending = new Entity[definition.Abilities.Length];
                var count = 0;
                try
                {
                    foreach (var ability in definition.Abilities)
                    {
                        if (!TryBuildAbility(manager, root, ability.Configuration, out pending[count], ability.Code))
                            return Status.ValidationFailed;
                        count++;
                    }
                    if (!BattleAttributes.Attach(manager, root, Carriers, _attributeSets, definition.Sets))
                        return Status.ValidationFailed;
                if (definition.LegacyLevel)
                    manager.AddComponentData(root, new CAscBasicData { Level = definition.Level });
                    manager.AddBuffer<BGameplayEffect>(root);
                    var links = manager.AddBuffer<BAbility>(root);
                    foreach (var ability in pending) links.Add(new BAbility { Ability = ability });
                    // 从此由根的级联销毁路径负责清理技能和原型。
                    count = 0;
                    foreach (var tag in definition.Tags) BattleTags.AddFixed(manager, root, tag);
                    if (command.Presentation != null) _presentation.BindGameObject(root, command.Presentation);
                    return Status.Succeeded;
                }
                finally
                {
                    for (var i = 0; i < count; i++) DiscardAbility(manager, pending[i]);
                }
            }
        }
    }
}
