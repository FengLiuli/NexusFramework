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
    /// <summary>装配 GAS 宿主，将预设解析为提交给执行适配层的请求。</summary>
    public abstract partial class GASArchitecture : Architecture
    {
        private readonly Dictionary<int, BattleAttributeSet> _configuredAttributeSets = new();
        private readonly CueService _cueService = new();

        /// <summary>加载器、技能工厂与时间轴共享本宿主目录，不跨架构解析名称。</summary>
        public BattleTypeRegistry BattleTypes => _cueService.Types;

        protected GASArchitecture() { }
        protected GASArchitecture(byte id) : base(id) { }
        public override string ArchitectureType => "GAS";
        /// <summary>为默认 JSON 路径绑定本宿主的类型目录。</summary>
        protected virtual IConfigLoader CreateConfigLoader() => new JsonConfigLoader(BattleTypes);
        protected virtual float BattleFixedStep => Time.fixedDeltaTime;

        /// <summary>注册生产服务和绑定同一类型目录的配置加载器。</summary>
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
            RegisterService(_cueService);
            RegisterUtility(CreateConfigLoader());
        }

        /// <summary>安装启动时的标签、属性定义与战斗执行器，成功后锁定两项目录。</summary>
        protected override void OnInitialized()
        {
            var config = GetModel<ConfigModel>();
            var tags = new Dictionary<int, string>();
            foreach (var node in config.GetTagHierarchy().Tags ?? System.Array.Empty<TagNode>())
                if (node.Code > 0 && TagKey.TryNormalize(node.Name, out var key, out _)) tags.Add(node.Code, key);
            var battle = Battle;
            battle.Install(BattleFixedStep, config, tags, BattleTypes);
            foreach (var entry in config.GetAttributeSetDefinitions())
            {
                if (entry.Value.Attributes == null) continue;
                var set = new BattleAttributeSet(entry.Value.AttrSetCode, DescribeAttributes(entry.Value.Attributes));
                if (!battle.RegisterAttributeSet(set.Set, set.Attributes))
                    throw new System.InvalidOperationException($"Invalid or duplicate GAS attribute set code {set.Set} (config ID {entry.Key}).");
                _configuredAttributeSets.Add(entry.Key, set);
            }
            config.SealStartupDefinitions();
        }

        public bool TryBeginFrame() => GetService<ECSRuntimeService>()?.TryBeginFrame() == true;
        public void EndFrame(float elapsedSeconds) => GetService<ECSRuntimeService>().EndFrame(elapsedSeconds);

        /// <summary>以指定 ASC 配置排入创建；解析失败时不创建 Carrier。</summary>
        public CarrierBatchResult RequestCreateGASCarrier(string typeName, int ascId = 0, GameObject go = null) =>
            Battle.CreateConfigured(typeName, DescribeAsc(ascId), go);

        /// <summary>以指定 ASC 配置启用已有根；解析失败时不修改该根。</summary>
        public CarrierBatchResult RequestEnableGASCarrier(CarrierTarget target, int ascId = 0, GameObject go = null) =>
            Battle.EnableConfigured(target, DescribeAsc(ascId), go);

        public CarrierBatchResult RequestDestroyGASCarrier(CarrierTarget target) =>
            GetService<ICarrierService>().Submit(new[] { CarrierOperation.DestroyCarrier(target) });

        public CarrierBatchResult RequestGrantAbility(int carrierId, int abilityCode) =>
            Battle.GrantAbility(carrierId, abilityCode, GetModel<ConfigModel>().GetAbilityConfig(abilityCode));

        /// <summary>取得本次授予的身份。仅在授予回执成功后使用，跨宿主或已撤销的授予不会命中其他副本。</summary>
        public CarrierBatchResult RequestGrantAbility(int carrierId, int abilityCode, out AbilityGrant grant) =>
            Battle.GrantAbility(carrierId, abilityCode, GetModel<ConfigModel>().GetAbilityConfig(abilityCode), out grant);
        public CarrierBatchResult RequestActivateAbility(AbilityGrant grant, XParam parameter = null) =>
            Battle.ActivateAbility(grant, parameter);
        public CarrierBatchResult RequestEndAbility(AbilityGrant grant) => Battle.EndAbility(grant);
        public CarrierBatchResult RequestCancelAbility(AbilityGrant grant) => Battle.CancelAbility(grant);
        public CarrierBatchResult RequestRemoveAbility(AbilityGrant grant) => Battle.RemoveAbility(grant);
        public CarrierBatchResult RequestRemoveAllAbilities(int carrierId, int abilityCode) =>
            Battle.RemoveAllAbilities(carrierId, abilityCode);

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

        /// <summary>解析角色配置；未知非零编号或缺失引用不能生成角色定义。</summary>
        private BattleActorDefinition DescribeAsc(int ascId)
        {
            var model = GetModel<ConfigModel>();
            var config = model.GetAscConfig(ascId);
            // 表格可显式定义 0；只有缺省的 0 才表示无配置的一级角色。
            if (!config.HasValue) return ascId == 0 ? new BattleActorDefinition(1) : null;
            var asc = config.Value;
            var sets = new List<BattleAttributeSet>();
            foreach (var setId in asc.AttrSetIds ?? System.Array.Empty<int>())
            {
                if (!_configuredAttributeSets.TryGetValue(setId, out var set)) return null;
                sets.Add(set);
            }
            var abilities = new Dictionary<int, AbilityComponentConfig[]>();
            foreach (var id in asc.AbilityIds ?? System.Array.Empty<int>())
            {
                if (model.GetAbilityConfig(id) is not { Length: > 0 } entries) return null;
                abilities.TryAdd(id, entries);
            }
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
