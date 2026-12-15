///////////////////////////////////
//// This is a generated file. ////
////     Do not modify it.     ////
///////////////////////////////////

using System;
using System.Collections.Generic;
using System.Linq;
using cfg;
using NexusFramework.GAS.ECS;
using UnityEngine;
using NexusFramework.GAS.Models;
using Track = NexusFramework.GAS.ECS.Track;
using TaskClipData = NexusFramework.GAS.ECS.TaskClipData;
using XParamTimeline = NexusFramework.GAS.ECS.XParamTimeline;
using XParam = NexusFramework.GAS.ECS.XParam;

namespace NexusFramework.GAS.Config
{
    /// <summary>
    /// 由 LubanConfigLoaderGenerator 自动生成。
    /// 将 Luban 表格数据转换为 GAS 运行时配置。
    /// </summary>
    public class LubanConfigLoader : IConfigLoader
    {
        private readonly BattleTypeRegistry _types;
        /// <summary>无宿主兼容入口，使用显式静态注册。</summary>
        public LubanConfigLoader() { }
        /// <summary>只从指定宿主的配对目录转换表格和多态参数。</summary>
        public LubanConfigLoader(BattleTypeRegistry types) => _types = types ?? throw new ArgumentNullException(nameof(types));

        public bool Initialized { get; set; }
        void ICanInit.Init() => Initialized = true;
        void ICanInit.Deinit() => Initialized = false;

        private cfg.Tables _tables;
        public cfg.Tables Tables => _tables;

        /// <summary>
        /// 初始化并加载所有 Luban 表格。
        /// loader: Func<string, JSONNode>，接收表名返回 JSON 数据。
        /// </summary>
        public void LoadTables(Func<string, Luban.SimpleJSON.JSONNode> loader)
        {
            if (_tables != null) return;
            _tables = new cfg.Tables(loader);
        }

        #if UNITY_EDITOR
        /// <summary>
        /// Editor 下从本地 JSON 文件加载表格（通过 GASSettingAsset.TableOutputPath）
        /// </summary>
        public void LoadTablesForEditor(string jsonDir)
        {
            _tables = new cfg.Tables(file =>
                Luban.SimpleJSON.JSON.Parse(System.IO.File.ReadAllText($"{jsonDir}/{file}.json")));
        }
        #endif

        /// <summary>
        /// 初始化表格 + 注册配置查询委托。
        /// </summary>
        public void Init(Func<string, Luban.SimpleJSON.JSONNode> loader)
        {
            LoadTables(loader);
        }

        // =========================================================
        // IConfigLoader 接口实现
        // 注意：LubanConfigLoader 不使用 LoadRaw + Parse 模式，
        // 请使用 GetEffectConfig(id) / GetAbilityConfig(id) 等强类型方法。
        // =========================================================

        public string LoadRaw(string fullPath) => null;

        public GameplayEffectComponentConfig[] ParseGameplayEffect(string json) => null;
        public AbilityComponentConfig[] ParseAbility(string json) => null;
        public GameplayCueConfig ParseGameplayCue(string json) => default;
        public MMCConfig ParseMmc(string json) => default;
        public TagHierarchyData ParseTagHierarchy(string json) => default;

        AscConfigData? IConfigLoader.GetAscConfig(int ascId)
        {
            if (_tables == null) return null;
            var data = _tables.Tbasc.GetOrDefault(ascId);
            if (data == null) return null;

            return new AscConfigData
            {
                Level = data.Level,
                Tags = data.Tag,
                AttrSetIds = data.AttrSet,
                AbilityIds = data.Ability
            };
        }

        AttrSetDef? IConfigLoader.GetAttrSetDef(int attrSetId)
        {
            if (_tables == null) return null;
            var data = _tables.TbattributeSet.GetOrDefault(attrSetId);
            if (data == null) return null;

            var attrs = new AttrInitDef[data.Attribute.Length];
            for (int i = 0; i < data.Attribute.Length; i++)
            {
                var src = data.Attribute[i];
                attrs[i] = new AttrInitDef
                {
                    Code = src.ID,
                    InitValue = src.InitValue,
                    MinValue = src.MinValue,
                    MaxValue = src.MaxValue,
                    UseMinValue = src.UseMinValue,
                    UseMaxValue = src.UseMaxValue
                };
            }

            return new AttrSetDef
            {
                AttrSetCode = attrSetId,
                Attributes = attrs
            };
        }


        /// <summary>
        /// 将 _tables 中所有配置批量注册到 ConfigModel，支持追加覆盖。
        /// 多次调用、多数据源调用均可安全叠加。
        /// </summary>
        public void RegisterAllConfigTo(ConfigModel configModel)
        {
            if (_tables == null) return;

            // 注册所有 ASC 配置
            foreach (var asc in _tables.Tbasc.DataList)
            {
                configModel.RegisterAscConfig(asc.ID, new AscConfigData
                {
                    Level = asc.Level,
                    Tags = asc.Tag,
                    AttrSetIds = asc.AttrSet,
                    AbilityIds = asc.Ability
                });
            }

            // 注册所有属性集定义
            foreach (var attrSet in _tables.TbattributeSet.DataList)
            {
                var attrs = new AttrInitDef[attrSet.Attribute.Length];
                for (int i = 0; i < attrSet.Attribute.Length; i++)
                {
                    var src = attrSet.Attribute[i];
                    attrs[i] = new AttrInitDef
                    {
                        Code = src.ID,
                        InitValue = src.InitValue,
                        MinValue = src.MinValue,
                        MaxValue = src.MaxValue,
                        UseMinValue = src.UseMinValue,
                        UseMaxValue = src.UseMaxValue
                    };
                }
                configModel.RegisterAttrSetDef(attrSet.ID, new AttrSetDef
                {
                    AttrSetCode = attrSet.ID,
                    Attributes = attrs
                });
            }

            // 注册所有 GameplayEffect 配置
            foreach (var effect in _tables.TbgameplayEffect.DataList)
            {
                var config = GetEffectConfig(effect.ID);
                if (config != null)
                    configModel.RegisterEffect(effect.ID, config);
            }

            // 注册所有 Ability 配置
            foreach (var ability in _tables.Tbability.DataList)
            {
                var config = GetAbilityConfig(ability.ID);
                if (config != null && config.Length > 0)
                    configModel.RegisterAbility(ability.ID, config);
            }

            // 注册所有 GameplayCue 配置（数组下标 = ID）
            {
                int maxId = 0;
                foreach (var cue in _tables.TbgameplayCue.DataList)
                    if (cue.ID > maxId) maxId = cue.ID;
                var cues = new GameplayCueConfig[maxId + 1];
                foreach (var data in _tables.TbgameplayCue.DataList)
                {
                    var cueTypeName = data.CueLogic.GetType().Name;
                    var param = CreateCueParam(data.CueLogic);
                    if (param == null) continue;

                    int[] FlattenTags(cfg.TagRequirementData? req)
                    {
                        if (req == null) return Array.Empty<int>();
                        var r = req.Value;
                        var list = new List<int>();
                        if (r.All is { Count: > 0 }) list.AddRange(r.All.Where(x => x > 0));
                        if (r.Any is { Count: > 0 }) list.AddRange(r.Any.Where(x => x > 0));
                        if (r.None is { Count: > 0 }) list.AddRange(r.None.Where(x => x > 0));
                        return list.ToArray();
                    }

                    cues[data.ID] = new GameplayCueConfig
                    {
                        CueType = cueTypeName,
                        Param = param,
                        RequiredTags = FlattenTags(data.RequiredTag),
                        ImmunityTags = FlattenTags(data.ImmunityTag)
                    };
                }
                configModel.RegisterCues(cues);
            }

            // 注册所有 MMC 配置（数组下标 = ID）
            {
                int maxId = 0;
                foreach (var mmc in _tables.Tbmmc.DataList)
                    if (mmc.ID > maxId) maxId = mmc.ID;
                var mmcs = new MMCConfig[maxId + 1];
                foreach (var data in _tables.Tbmmc.DataList)
                {
                    var mmcTypeName = data.MmcLogic.GetType().Name;
                    var param = CreateMmcParam(data.MmcLogic);
                    if (param == null) continue;
                    mmcs[data.ID] = new MMCConfig
                    {
                        MmcType = mmcTypeName,
                        Param = param
                    };
                }
                configModel.RegisterMmcs(mmcs);
            }

            // 注册标签层级数据
            configModel.RegisterTagHierarchy(GetTagHierarchyData());

            // 注册时间轴技能定义
            foreach (var timeline in _tables.TbtimelineAbility.DataList)
            {
                var param = GetTimelineAbilityParam(timeline.ID);
                if (param != null) configModel.RegisterTimelineAbility(timeline.ID, param);
            }
        }


        /// <summary>通过 ID 获取 GameplayEffect 配置</summary>
        public GameplayEffectComponentConfig[] GetEffectConfig(int id)
        {
            if (_tables == null) return null;

            var data = Tables.TbgameplayEffect.GetOrDefault(id);
            if (data == null)
            {
                Debug.LogError($"[LubanConfigLoader] GameplayEffect_ID:{id} 不存在.");
                return null;
            }

            var configs = new List<GameplayEffectComponentConfig>();

            // 局部辅助: TagRequirement → (all, any, none)
            (int[] all, int[] any, int[] none)? ParseTagRequirement(cfg.TagRequirementData? req)
            {
                if (req == null) return null;
                var r = req.Value;
                int[] all = null, any = null, none = null;
                if (r.All is { Count: > 0 }) all = r.All.Where(x => x > 0).ToArray();
                if (r.Any is { Count: > 0 }) any = r.Any.Where(x => x > 0).ToArray();
                if (r.None is { Count: > 0 }) none = r.None.Where(x => x > 0).ToArray();
                if (all == null && any == null && none == null) return null;
                return (all, any, none);
            }

            // AssetTags
            if (data.AssetTags is { Count: > 0 })
                configs.Add(new ConfAssetTags { tags = data.AssetTags.ToArray() });

            // GrantedTags
            if (data.GrantedTags is { Count: > 0 })
                configs.Add(new ConfEffectGrantedTags { tags = data.GrantedTags.ToArray() });

            // ApplicationRequiredTags
            {
                var result = ParseTagRequirement(data.ApplicationRequiredTags);
                if (result != null)
                    configs.Add(new ConfApplicationRequiredTags
                    { all = result.Value.all, any = result.Value.any, none = result.Value.none });
            }

            // OngoingRequiredTags
            {
                var result = ParseTagRequirement(data.OngoingRequiredTags);
                if (result != null)
                    configs.Add(new ConfOngoingRequiredTags
                    { all = result.Value.all, any = result.Value.any, none = result.Value.none });
            }

            // RemoveGameplayEffectsWithTags
            {
                var result = ParseTagRequirement(data.RemoveGameplayEffectsWithTags);
                if (result != null)
                    configs.Add(new ConfRemoveEffectWithTags
                    { all = result.Value.all, any = result.Value.any, none = result.Value.none });
            }

            // ImmunityTags
            {
                var result = ParseTagRequirement(data.ImmunityTags);
                if (result != null)
                    configs.Add(new ConfEffectImmunityTags
                    { all = result.Value.all, any = result.Value.any, none = result.Value.none });
            }

            // Duration
            if (data.Duration != null && data.Duration.Value.Time != 0)
            {
                configs.Add(new ConfDuration
                {
                    duration = data.Duration.Value.Time,
                    timeUnit = (TimeUnit)data.Duration.Value.TimeUnit,
                    ResetStartTimeWhenActivated = data.Duration.Value.ResetStartTimeWhenActivated
                });
            }

            // Period
            if (data.Period is { Time: > 0 })
            {
                var periodEffectConfigs = new List<GameplayEffectComponentConfig[]>();
                foreach (var effectID in data.Period.Value.Effects)
                    periodEffectConfigs.Add(GetEffectConfig(effectID));
                configs.Add(new ConfPeriod
                {
                    Period = data.Period.Value.Time,
                    ResetTimeCountWhenDeactivated = data.Period.Value.FirstTrigger,
                    GameplayEffectSettings = periodEffectConfigs.ToArray()
                });
            }

            // Modifiers
            if (data.Modifiers != null && data.Modifiers.Count > 0)
            {
                var modifierSettings = new ModifierSetting[data.Modifiers.Count];
                for (var i = 0; i < data.Modifiers.Count; i++)
                {
                    var info = data.Modifiers[i];
                    var mmc = info.Mmc == 0 && !Tables.Tbmmc.DataMap.ContainsKey(0) ? new ECS.MMCConfig() : GetMmcConfig(info.Mmc);
                    if (mmc == null) return Array.Empty<GameplayEffectComponentConfig>();
                    modifierSettings[i] = new ModifierSetting
                    {
                        AttrSetCode = info.AttrSet,
                        AttrCode = info.Attribute,
                        Magnitude = info.Magnitude,
                        Operation = (GEOperation)info.Operation,
                        MMC = mmc
                    };
                }
                configs.Add(new MCConfModifiers { modifierSettings = modifierSettings });
            }

            // CueOnApply
            if (data.CueOnApply is { Count: > 0 })
            {
                var cues = new ECS.GameplayCueConfig[data.CueOnApply.Count];
                for (var i = 0; i < data.CueOnApply.Count; i++)
                {
                    cues[i] = GetCueConfig(data.CueOnApply[i]);
                    if (cues[i] == null) return Array.Empty<GameplayEffectComponentConfig>();
                }
                configs.Add(new ConfCueOnApply { cues = cues });
            }

            // CueOnTick
            if (data.CueOnTick is { Count: > 0 })
            {
                var cues = new ECS.GameplayCueConfig[data.CueOnTick.Count];
                for (var i = 0; i < data.CueOnTick.Count; i++)
                {
                    cues[i] = GetCueConfig(data.CueOnTick[i]);
                    if (cues[i] == null) return Array.Empty<GameplayEffectComponentConfig>();
                }
                configs.Add(new ConfCueOnTick { cues = cues });
            }

            // CueOnAdd
            if (data.CueOnAdd is { Count: > 0 })
            {
                var cues = new ECS.GameplayCueConfig[data.CueOnAdd.Count];
                for (var i = 0; i < data.CueOnAdd.Count; i++)
                {
                    cues[i] = GetCueConfig(data.CueOnAdd[i]);
                    if (cues[i] == null) return Array.Empty<GameplayEffectComponentConfig>();
                }
                configs.Add(new ConfCueOnAdd { cues = cues });
            }

            // CueOnRemove
            if (data.CueOnRemove is { Count: > 0 })
            {
                var cues = new ECS.GameplayCueConfig[data.CueOnRemove.Count];
                for (var i = 0; i < data.CueOnRemove.Count; i++)
                {
                    cues[i] = GetCueConfig(data.CueOnRemove[i]);
                    if (cues[i] == null) return Array.Empty<GameplayEffectComponentConfig>();
                }
                configs.Add(new ConfCueOnRemove { cues = cues });
            }

            // CueOnActivate
            if (data.CueOnActivate is { Count: > 0 })
            {
                var cues = new ECS.GameplayCueConfig[data.CueOnActivate.Count];
                for (var i = 0; i < data.CueOnActivate.Count; i++)
                {
                    cues[i] = GetCueConfig(data.CueOnActivate[i]);
                    if (cues[i] == null) return Array.Empty<GameplayEffectComponentConfig>();
                }
                configs.Add(new ConfCueOnActivate { cues = cues });
            }

            // CueOnDeactivate
            if (data.CueOnDeactivate is { Count: > 0 })
            {
                var cues = new ECS.GameplayCueConfig[data.CueOnDeactivate.Count];
                for (var i = 0; i < data.CueOnDeactivate.Count; i++)
                {
                    cues[i] = GetCueConfig(data.CueOnDeactivate[i]);
                    if (cues[i] == null) return Array.Empty<GameplayEffectComponentConfig>();
                }
                configs.Add(new ConfCueOnDeactivate { cues = cues });
            }

            // GrantedAbility
            if (data.GrantedAbility.Count > 0)
            {
                var grantedAbilities = new ECS.GrantedAbility[data.GrantedAbility.Count];
                for (var i = 0; i < data.GrantedAbility.Count; i++)
                {
                    var info = data.GrantedAbility[i];
                    grantedAbilities[i] = new ECS.GrantedAbility
                    {
                        AbilityConfig = new AbilityConfig(GetAbilityConfig(info.ID)),
                        ActivationPolicy = (GrantedAbilityActivationPolicy)info.ActivationPolicy,
                        DeactivationPolicy = (GrantedAbilityDeactivationPolicy)info.DeactivationPolicy,
                        Level = info.Level,
                        RemovePolicy = (GrantedAbilityRemovePolicy)info.RemovePolicy
                    };
                }
                configs.Add(new MCConfGrantedAbility { GrantedAbilities = grantedAbilities });
            }

            // Stacking
            if (data.Stacking != null && data.Stacking.Value.StackCode != 0)
            {
                var overflowEffectConfigs = new List<GameplayEffectComponentConfig[]>();
                foreach (var effectID in data.Stacking.Value.OverflowEffects)
                    overflowEffectConfigs.Add(GetEffectConfig(effectID));
                configs.Add(new ConfStacking
                {
                    StackingCode = data.Stacking.Value.StackCode,
                    StackType = (EffectStackType)data.Stacking.Value.StackingType,
                    LimitCount = data.Stacking.Value.LimitCount,
                    EffectDurationRefreshPolicy = (EffectDurationRefreshPolicy)data.Stacking.Value.DurationRefreshPolicy,
                    EffectPeriodResetPolicy = (EffectPeriodResetPolicy)data.Stacking.Value.PeriodResetPolicy,
                    EffectExpirationPolicy = (EffectExpirationPolicy)data.Stacking.Value.ExpirationPolicy,
                    denyOverflowApplication = data.Stacking.Value.DenyOverflowApplication,
                    clearStackOnOverflow = data.Stacking.Value.ClearStackOnOverflow,
                    overflowEffects = overflowEffectConfigs.ToArray()
                });
            }

            return configs.ToArray();
        }

        /// <summary>通过 ID 获取 Ability 配置</summary>
        public AbilityComponentConfig[] GetAbilityConfig(int id)
        {
            if (_tables == null) return null;

            var data = Tables.Tbability.GetOrDefault(id);
            if (data == null)
            {
                Debug.LogError($"[LubanConfigLoader] Ability_ID:{id} 不存在.");
                return new AbilityComponentConfig[0];
            }

            var configs = new List<AbilityComponentConfig>();

            // baseInfo
            configs.Add(new ConfAbilityBaseInfo { Code = id, Level = 0 });

            // cost
            if (data.Cost != 0)
            {
                var cost = GetEffectConfig(data.Cost);
                if (cost == null || cost.Length == 0) return Array.Empty<AbilityComponentConfig>();
                configs.Add(new ConfAbilityCost { CostComponentConfigs = cost });
            }

            // cooldown
            if (data.Cd != 0)
            {
                configs.Add(new ConfAbilityCooldown
                {
                    Cooldown = data.Cd,
                    CooldownComponentConfigs = GetEffectConfig(data.CdEffect)
                });
            }

            // assetTags
            if (data.AssetTags is { Count: > 0 })
                configs.Add(new ConfAbilityAssetTags { tags = data.AssetTags.ToArray() });

            (int[] all, int[] any, int[] none)? ParseTagRequirement(cfg.TagRequirementData? req)
            {
                if (req == null) return null;
                var r = req.Value;
                int[] all = null, any = null, none = null;
                if (r.All is { Count: > 0 }) all = r.All.Where(x => x > 0).ToArray();
                if (r.Any is { Count: > 0 }) any = r.Any.Where(x => x > 0).ToArray();
                if (r.None is { Count: > 0 }) none = r.None.Where(x => x > 0).ToArray();
                if (all == null && any == null && none == null) return null;
                return (all, any, none);
            }

            int[] PickSimpleTagSet((int[] all, int[] any, int[] none) req)
            {
                if (req.any is { Length: > 0 }) return req.any;
                if (req.all is { Length: > 0 }) return req.all;
                if (req.none is { Length: > 0 }) return req.none;
                return Array.Empty<int>();
            }

            // cancelAbilityWithTags
            {
                var cancelTags = ParseTagRequirement(data.CancelAbilityWithTags);
                if (cancelTags != null)
                    configs.Add(new ConfCancelAbilityWithTags
                    { tags = PickSimpleTagSet(cancelTags.Value) });
            }

            // blockAbilityWithTags
            {
                var blockTags = ParseTagRequirement(data.BlockAbilityWithTags);
                if (blockTags != null)
                    configs.Add(new ConfBlockAbilityWithTags
                    { tags = PickSimpleTagSet(blockTags.Value) });
            }

            // activationOwnedTags
            if (data.ActivationOwnedTags is { Count: > 0 })
                configs.Add(new ConfAbilityActivationOwnedTags
                { tags = data.ActivationOwnedTags.ToArray() });

            // activationRequiredTags
            {
                var requiredTags = ParseTagRequirement(data.ActivationRequiredTags);
                if (requiredTags != null)
                    configs.Add(new ConfAbilityActivationRequiredTags
                    { all = requiredTags.Value.all, any = requiredTags.Value.any, none = requiredTags.Value.none });
            }

            // activationBlockedTags
            {
                var blockedTags = ParseTagRequirement(data.ActivationBlockedTags);
                if (blockedTags != null)
                    configs.Add(new ConfAbilityActivationBlockedTags
                    { all = blockedTags.Value.all, any = blockedTags.Value.any, none = blockedTags.Value.none });
            }

            // abilityLogic
            {
                var logicData = data.AbilityLogic;
                var param = CreateAbilityLogicParam(logicData);
                if (param == null) return Array.Empty<AbilityComponentConfig>();
                var logicTypeName = logicData.GetType().Name;
                configs.Add(_types == null ? MCConfAbilityLogic.FromLegacy(logicTypeName, param) : new MCConfAbilityLogic
                {
                    AbilityLogicType = logicTypeName,
                    Param = param
                });
            }

            return configs.ToArray();
        }

        /// <summary>通过 ID 获取 GameplayCue 配置</summary>
        public ECS.GameplayCueConfig GetCueConfig(int id)
        {
            if (_tables == null) return null;

            var data = Tables.TbgameplayCue.GetOrDefault(id);
            if (data == null)
            {
                Debug.LogError($"[LubanConfigLoader] Cue_ID:{id} 不存在.");
                return null;
            }

            var cueTypeName = data.CueLogic.GetType().Name;
            var cueLogicType = (_types == null ? CueHelper.GetCueType(cueTypeName) : _types.Cues.GetCueType(cueTypeName));
            if (cueLogicType == null)
            {
                Debug.LogError($"[LubanConfigLoader] Cue类型未注册: {cueTypeName}.");
                return null;
            }

            var param = CreateCueParam(data.CueLogic);
            if (param == null) return null;

            (int[] all, int[] any, int[] none) ParseTagRequirement(cfg.TagRequirementData? requirement)
            {
                if (requirement == null) return (Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>());
                var r = requirement.Value;
                var all = r.All?.Where(x => x > 0).ToArray() ?? Array.Empty<int>();
                var any = r.Any?.Where(x => x > 0).ToArray() ?? Array.Empty<int>();
                var none = r.None?.Where(x => x > 0).ToArray() ?? Array.Empty<int>();
                return (all, any, none);
            }

            var requiredTag = ParseTagRequirement(data.RequiredTag);
            var immunityTag = ParseTagRequirement(data.ImmunityTag);

            return new ECS.GameplayCueConfig
            {
                CueType = cueLogicType,
                Param = param,
                RequiredAllTags = requiredTag.all,
                RequiredAnyTags = requiredTag.any,
                RequiredNoneTags = requiredTag.none,
                ImmunityAllTags = immunityTag.all,
                ImmunityAnyTags = immunityTag.any,
                ImmunityNoneTags = immunityTag.none
            };
        }

        /// <summary>通过 ID 获取 MMC 配置</summary>
        public ECS.MMCConfig GetMmcConfig(int id)
        {
            if (_tables == null) return new ECS.MMCConfig();

            var data = Tables.Tbmmc.GetOrDefault(id);
            if (data == null)
            {
                Debug.LogError($"[LubanConfigLoader] MMC_ID:{id} 不存在.");
                return null;
            }

            var mmcTypeName = data.MmcLogic.GetType().Name;
            var mmcLogicType = (_types == null ? GasMmcHelper.GetMmcType(mmcTypeName) : _types.Mmcs.GetLogicType(mmcTypeName));
            var param = CreateMmcParam(data.MmcLogic);
            if (mmcLogicType == null || param == null) return null;

            return new ECS.MMCConfig
            {
                MmcType = mmcLogicType,
                MmcParameter = param
            };
        }

        /// <summary>
        /// 通过 ASC ID 获取 AbilitySystemCell 配置
        /// 返回 (tags, attrSets, abilities, level) 元组
        /// </summary>
        public (int[] tags, object[] attrSetConfigs, AbilityComponentConfig[][] abilities, int level)
            GetAscConfig(int id)
        {
            if (_tables == null) return (Array.Empty<int>(), Array.Empty<object>(), Array.Empty<AbilityComponentConfig[]>(), 0);

            var data = Tables.Tbasc.GetOrDefault(id);
            if (data == null)
            {
                Debug.LogError($"[LubanConfigLoader] ASC_ID:{id} 不存在.");
                return (Array.Empty<int>(), Array.Empty<object>(), Array.Empty<AbilityComponentConfig[]>(), 0);
            }

            // 加载 Ability 配置
            var abilityIds = data.Ability;
            var abilities = new AbilityComponentConfig[abilityIds.Length][];
            for (var i = 0; i < abilityIds.Length; i++)
                abilities[i] = GetAbilityConfig(abilityIds[i]);

            // 加载 AttrSet 配置
            var attrSets = new object[data.AttrSet.Length];
            for (var i = 0; i < data.AttrSet.Length; i++)
                attrSets[i] = data.AttrSet[i];

            return (data.Tag, attrSets, abilities, data.Level);
        }

        /// <summary>加载标签层级数据</summary>
        public TagHierarchyData GetTagHierarchyData()
        {
            if (_tables == null) return new TagHierarchyData { Tags = Array.Empty<TagNode>() };

            var tags = Tables.TbgameplayTags.DataList;
            if (tags == null || tags.Count == 0)
                return new TagHierarchyData { Tags = Array.Empty<TagNode>() };

            var nodes = new TagNode[tags.Count];
            for (var i = 0; i < tags.Count; i++)
            {
                var t = tags[i];
                nodes[i] = new TagNode
                {
                    Code = t.Id,
                    Name = t.Name,
                    Children = Array.Empty<int>()
                };
            }

            return new TagHierarchyData { Tags = nodes };
        }

        /// <summary>通过 ID 获取时间轴技能定义</summary>
        public NexusFramework.GAS.ECS.XParamTimeline GetTimelineAbilityParam(int id)
        {
            if (_tables == null) return null;
            var data = Tables.TbtimelineAbility.GetOrDefault(id);
            if (data == null) return null;

            var tracks = new List<Track>();
            if (data.Tracks != null)
            {
                foreach (var cfgTrack in data.Tracks)
                {
                    var track = new Track { Name = cfgTrack.Name };
                    if (cfgTrack.TaskClips != null)
                    {
                        foreach (var cfgClip in cfgTrack.TaskClips)
                        {
                            var parameter = CreateAbilityTaskParam(cfgClip.Task);
                            if (parameter == null) return null;
                            track.TaskClips.Add(new TaskClipData
                            {
                                Name = cfgClip.Name,
                                StartTime = cfgClip.StartTime,
                                EndTime = cfgClip.EndTime,
                                TaskType = cfgClip.Task?.GetType().Name,
                                Parameter = parameter
                            });
                        }
                    }
                    tracks.Add(track);
                }
            }

            return new NexusFramework.GAS.ECS.XParamTimeline(data.ID, data.Name, data.LifeTime,
                data.ManualEndAbility, tracks);
        }

        /// <summary>
        /// 校验配置与运行时的可挂载性。
        /// 返回问题描述列表；空列表表示全部可挂载。
        /// </summary>
        public List<string> ValidateConfigs()
        {
            var problems = new List<string>();
            if (_tables == null) return problems;

            // 技能逻辑：配置的类型名必须能在运行时解析出参数类型
            foreach (var row in Tables.Tbability.DataList)
            {
                if (row.AbilityLogic == null)
                {
                    problems.Add($"Ability {row.ID}: missing AbilityLogic.");
                    continue;
                }
                var logicTypeName = row.AbilityLogic.GetType().Name;
                if ((_types == null ? AbilityLogicFactory.GetAbilityLogicParamType(logicTypeName) : _types.Abilities.GetParamType(logicTypeName)) == null)
                {
                    problems.Add($"技能 {row.ID}('{row.Name}') 的逻辑 '{logicTypeName}' 在运行时不可用（缺少实现或未注册）");
                }
                else if (CreateAbilityLogicParam(row.AbilityLogic) == null)
                {
                    problems.Add($"Ability {row.ID} ({logicTypeName}): invalid AbilityLogic.Param.");
                }
            }

            // 技能引用的效果必须存在
            foreach (var row in Tables.Tbability.DataList)
            {
                if (row.Cost > 0 && !Tables.TbgameplayEffect.DataMap.ContainsKey(row.Cost))
                {
                    problems.Add($"技能 {row.ID} 的 Cost 指向不存在的效果 {row.Cost}");
                }
            }

            // ASC 引用的技能必须存在
            foreach (var row in Tables.Tbasc.DataList)
            {
                if (row.Ability == null) continue;
                foreach (var abilityId in row.Ability)
                {
                    if (Tables.Tbability.DataMap.ContainsKey(abilityId)) continue;
                    problems.Add($"ASC {row.ID}('{row.Name}') 引用了不存在的技能 {abilityId}");
                }
            }

            foreach (var row in Tables.TbgameplayCue.DataList)
                if (CreateCueParam(row.CueLogic) == null) problems.Add($"Cue {row.ID}: invalid CueLogic.Param.");
            foreach (var row in Tables.Tbmmc.DataList)
                if (CreateMmcParam(row.MmcLogic) == null) problems.Add($"MMC {row.ID}: invalid MmcLogic.Param.");
            foreach (var row in Tables.TbtimelineAbility.DataList)
                if (GetTimelineAbilityParam(row.ID) == null) problems.Add($"Timeline {row.ID}: invalid Task.Param.");
            return problems;
        }

        // =========================================================
        // 多态类型参数创建辅助方法
        // 由生成器根据 cfg.* 命名空间中的类型自动生成
        // =========================================================

        /// <summary>创建 AbilityLogic 参数实例</summary>
        private XParam CreateAbilityLogicParam(cfg.AbilityLogicBase logicData)
        {
            if (logicData == null) return null;
            var logicTypeName = logicData.GetType().Name;
            var paramType = (_types == null ? AbilityLogicFactory.GetAbilityLogicParamType(logicTypeName) : _types.Abilities.GetParamType(logicTypeName));
            if (paramType == null)
            {
                Debug.LogError($"[LubanConfigLoader] AbilityLogic '{logicTypeName}' 的参数类型未注册，参数将丢失");
                return null;
            }
            var param = Activator.CreateInstance(paramType) as XParam;
            if (param == null)
            {
                Debug.LogError($"[LubanConfigLoader] 无法实例化参数类型 '{paramType.Name}'");
                return null;
            }

            return XParamFiller.FillLogicParam(param, logicData, _types);
        }

        /// <summary>创建 Cue 参数实例</summary>
        private XParam CreateCueParam(cfg.GameplayCueBase cueData)
        {
            if (cueData == null) return null;
            var cueTypeName = cueData.GetType().Name;
            var paramType = (_types == null ? CueHelper.GetCueLogicParamType(cueTypeName) : _types.Cues.GetCueLogicParamType(cueTypeName));
            if (paramType == null)
            {
                Debug.LogError($"[LubanConfigLoader] Cue '{cueTypeName}' 的参数类型未注册，参数将丢失");
                return null;
            }
            var param = Activator.CreateInstance(paramType) as XParam;
            if (param == null)
            {
                Debug.LogError($"[LubanConfigLoader] 无法实例化参数类型 '{paramType.Name}'");
                return null;
            }

            return XParamFiller.FillLogicParam(param, cueData, _types);
        }

        /// <summary>创建 MMC 参数实例</summary>
        private XParam CreateMmcParam(cfg.ModMagnitudeCalculationBase mmcData)
        {
            if (mmcData == null) return null;
            var mmcTypeName = mmcData.GetType().Name;
            var paramType = (_types == null ? GasMmcHelper.GetMmcParamType(mmcTypeName) : _types.Mmcs.GetParamType(mmcTypeName));
            if (paramType == null)
            {
                Debug.LogError($"[LubanConfigLoader] MMC '{mmcTypeName}' 的参数类型未注册，参数将丢失");
                return null;
            }
            var param = Activator.CreateInstance(paramType) as XParam;
            if (param == null)
            {
                Debug.LogError($"[LubanConfigLoader] 无法实例化参数类型 '{paramType.Name}'");
                return null;
            }

            return XParamFiller.FillLogicParam(param, mmcData, _types);
        }

        /// <summary>创建 AbilityTask 参数实例</summary>
        private XParam CreateAbilityTaskParam(cfg.AbilityTaskBase taskData)
        {
            if (taskData == null) return null;
            var taskTypeName = taskData.GetType().Name;
            var paramType = (_types == null ? AbilityLogicFactory.GetAbilityTaskParamType(taskTypeName) : _types.Tasks.GetParamType(taskTypeName));
            if (paramType == null)
            {
                Debug.LogError($"[LubanConfigLoader] AbilityTask '{taskTypeName}' 的参数类型未注册，参数将丢失");
                return null;
            }
            var param = Activator.CreateInstance(paramType) as XParam;
            if (param == null)
            {
                Debug.LogError($"[LubanConfigLoader] 无法实例化参数类型 '{paramType.Name}'");
                return null;
            }

            return XParamFiller.FillLogicParam(param, taskData, _types);
        }

    }
}
