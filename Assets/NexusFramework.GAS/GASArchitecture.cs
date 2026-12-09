using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NexusFramework.GAS.Services;
using NexusFramework.Identity;
using UnityEngine;

namespace NexusFramework.GAS
{
    public abstract class GASArchitecture : Architecture
    {
        private readonly Dictionary<int, BattleAttributeSet> _configuredAttributeSets = new();

        protected GASArchitecture() { }
        protected GASArchitecture(byte id) : base(id) { }
        public override string ArchitectureType => "GAS";
        protected virtual IConfigLoader CreateConfigLoader() => new JsonConfigLoader();
        protected virtual float BattleFixedStep => Time.fixedDeltaTime;

        protected override void RegisterComponents()
        {
            var runtime = new ECSRuntimeService();
            var battle = new BattleRuntime(runtime);
            RegisterModel<IIDModel>(new IDModel());
            RegisterUtility<IMMCUtility>(new MMCUtility());
            RegisterService<IIDService>(new IDService());
            RegisterService(runtime);
            RegisterService<ICarrierService>(new ECSCarrierService(runtime));
            RegisterService<ITagService>(new ECSTagService(runtime));
            RegisterService(battle);
            RegisterService<IAbilityWorldService>(battle);
            RegisterModel(new ConfigModel());
            RegisterService(new CueService());
            RegisterUtility(CreateConfigLoader());
        }

        protected override void OnInitialized()
        {
            var config = GetModel<ConfigModel>();
            var tags = new Dictionary<int, string>();
            foreach (var node in config.GetTagHierarchy().Tags ?? System.Array.Empty<TagNode>())
                if (node.Code > 0 && TagKey.TryNormalize(node.Name, out var key, out _)) tags.Add(node.Code, key);
            var battle = Battle;
            battle.Install(BattleFixedStep, config, tags);
            foreach (var entry in config.GetAttributeSetDefinitions())
            {
                if (entry.Value.Attributes == null) continue;
                var set = new BattleAttributeSet(entry.Value.AttrSetCode, DescribeAttributes(entry.Value.Attributes));
                if (!battle.RegisterAttributeSet(set.Set, set.Attributes))
                    throw new System.InvalidOperationException($"Invalid or duplicate GAS attribute set code {set.Set} (config ID {entry.Key}).");
                _configuredAttributeSets.Add(entry.Key, set);
            }
        }

        public bool TryBeginFrame() => GetService<ECSRuntimeService>()?.TryBeginFrame() == true;
        public void EndFrame(float elapsedSeconds) => GetService<ECSRuntimeService>().EndFrame(elapsedSeconds);

        public CarrierBatchResult RequestCreateGASCarrier(string typeName, int ascId = 0, GameObject go = null) =>
            Battle.CreateConfigured(typeName, DescribeAsc(ascId), go);

        public CarrierBatchResult RequestEnableGASCarrier(CarrierTarget target, int ascId = 0, GameObject go = null) =>
            Battle.EnableConfigured(target, DescribeAsc(ascId), go);

        public CarrierBatchResult RequestDestroyGASCarrier(CarrierTarget target) =>
            GetService<ICarrierService>().Submit(new[] { CarrierOperation.DestroyCarrier(target) });

        public CarrierBatchResult RequestGrantAbility(int carrierId, int abilityCode) =>
            Battle.GrantAbility(carrierId, abilityCode, GetModel<ConfigModel>().GetAbilityConfig(abilityCode));

        public CarrierBatchResult RequestActivateAbility(int carrierId, int abilityCode, XParam parameter = null) =>
            Battle.ActivateAbility(carrierId, abilityCode, parameter);
        public CarrierBatchResult RequestEndAbility(int carrierId, int abilityCode) => Battle.EndAbility(carrierId, abilityCode);
        public CarrierBatchResult RequestCancelAbility(int carrierId, int abilityCode) => Battle.CancelAbility(carrierId, abilityCode);
        public CarrierBatchResult RequestRemoveAbility(int carrierId, int abilityCode) => Battle.RemoveAbility(carrierId, abilityCode);

        public CarrierBatchResult RequestApplyEffect(int configId, int target, int source = 0) =>
            Battle.ApplyEffect(target, GetModel<ConfigModel>().GetGameplayEffectConfig(configId), source == 0 ? (CarrierTarget?)null : source);

        public CarrierBatchResult RequestAttributeSet(int carrierId, int set, IReadOnlyList<BattleAttributeDefinition> attributes) =>
            Battle.AttachAttributes(carrierId, set, attributes);

        public bool TryGetAttribute(int carrierId, int set, int code, out float value) =>
            Battle.TryGetAttribute(carrierId, set, code, out value);

        public bool TryGetGASLevel(int carrierId, out int level) => Battle.TryGetLevel(carrierId, out level);

        private BattleRuntime Battle => GetService<BattleRuntime>();

        private BattleActorDefinition DescribeAsc(int ascId)
        {
            var model = GetModel<ConfigModel>();
            var config = model.GetAscConfig(ascId);
            if (!config.HasValue) return new BattleActorDefinition(1);
            var asc = config.Value;
            var sets = new List<BattleAttributeSet>();
            foreach (var setId in asc.AttrSetIds ?? System.Array.Empty<int>())
                if (_configuredAttributeSets.TryGetValue(setId, out var set)) sets.Add(set);
            var abilities = new Dictionary<int, AbilityComponentConfig[]>();
            foreach (var id in asc.AbilityIds ?? System.Array.Empty<int>())
                if (model.GetAbilityConfig(id) is { Length: > 0 } entries) abilities.TryAdd(id, entries);
            return new BattleActorDefinition(asc.Level, sets, asc.Tags, abilities);
        }

        private static BattleAttributeDefinition[] DescribeAttributes(AttrInitDef[] fields)
        {
            var attributes = new BattleAttributeDefinition[fields.Length];
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                attributes[i] = new BattleAttributeDefinition(field.Code, field.InitValue,
                    field.UseMinValue ? field.MinValue : (float?)null, field.UseMaxValue ? field.MaxValue : (float?)null);
            }
            return attributes;
        }
    }
}
