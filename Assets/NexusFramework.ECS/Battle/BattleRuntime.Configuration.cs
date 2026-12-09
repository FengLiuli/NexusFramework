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
            (Code, Initial, Min, Max) = (code, initial, min, max);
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

    public sealed class BattleActorDefinition
    {
        public BattleActorDefinition(int level, IEnumerable<BattleAttributeSet> sets = null, IEnumerable<int> tags = null,
            IReadOnlyDictionary<int, AbilityComponentConfig[]> abilities = null)
        {
            Level = level;
            Sets = sets?.ToArray() ?? Array.Empty<BattleAttributeSet>();
            Tags = tags?.Distinct().ToArray() ?? Array.Empty<int>();
            Abilities = abilities?.Select(entry => (entry.Key, (AbilityComponentConfig[])entry.Value.Clone())).ToArray()
                ?? Array.Empty<(int, AbilityComponentConfig[])>();
        }
        internal int Level { get; }
        internal BattleAttributeSet[] Sets { get; }
        internal int[] Tags { get; }
        internal (int Code, AbilityComponentConfig[] Configuration)[] Abilities { get; }

        internal bool IsValid => Level > 0 && Sets.All(set => set != null && ValidSet(set.Attributes)) &&
            Sets.Select(set => set.Set).Distinct().Count() == Sets.Length &&
            Abilities.All(ability => ability.Configuration.Length > 0 && ability.Configuration.All(entry => entry != null));

        internal static bool ValidSet(IReadOnlyList<BattleAttributeDefinition> fields) => BattleAttributes.Validate(fields);
    }

    public sealed partial class BattleRuntime
    {
        public CarrierBatchResult CreateConfigured(string typeKey, BattleActorDefinition definition, GameObject presentation = null)
        {
            if (!CanEnable(definition)) return CarrierBatchResult.Rejected;
            var pending = new CarrierPendingReference();
            return _runtime.SubmitExtension(new EnableCommand(pending, definition, presentation), CarrierOperation.CreateCarrier(typeKey, pending));
        }

        public CarrierBatchResult EnableConfigured(CarrierTarget target, BattleActorDefinition definition, GameObject presentation = null) =>
            CanEnable(definition) ? _runtime.SubmitExtension(new EnableCommand(target, definition, presentation)) : CarrierBatchResult.Rejected;

        private bool CanEnable(BattleActorDefinition definition) => definition?.IsValid == true && _execution != null &&
            definition.Sets.All(_execution.CanAttachSet);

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
                set.Attributes.All(field => definition.TryGetSlot(BattleAttributes.GetFieldKey(field.Code), out _));

            internal bool TryGetAttributeValue(int carrierId, int set, int code, out double value)
            {
                value = default;
                return _attributeSets.TryGetValue(set, out var definition) &&
                    Carriers.TryGetAttributeValue(carrierId, definition, BattleAttributes.GetFieldKey(code), out value);
            }

            private Status EnableActor(EntityManager manager, Entity root, EnableCommand command)
            {
                if (manager.HasComponent<CAscBasicData>(root)) return Status.Conflict;
                var definition = command.Definition;
                if (!BattleAttributes.Attach(manager, root, Carriers, _attributeSets, definition.Sets))
                    return Status.ValidationFailed;
                manager.AddComponentData(root, new CAscBasicData { Level = definition.Level });
                manager.AddBuffer<BAbility>(root);
                manager.AddBuffer<BGameplayEffect>(root);
                foreach (var tag in definition.Tags) BattleTags.AddFixed(manager, root, tag);
                foreach (var ability in definition.Abilities)
                    CreateAbility(manager, root, new AbilityCommand(command.Target, AbilityAction.Grant, ability.Code, ability.Configuration));
                if (command.Presentation != null) _presentation.BindGameObject(root, command.Presentation);
                return Status.Succeeded;
            }
        }
    }
}
