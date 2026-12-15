using System.Collections.Generic;
using NexusFramework;
using NexusFramework.GAS.ECS;

namespace NexusFramework.GAS.Models
{
    /// <summary>
    /// 配置数据缓存——持有所有已加载的配置字典。
    /// 通过 RegisterEffect 等方法填充，通过 GetGameplayEffectConfig 等方法查询。
    /// </summary>
    public class ConfigModel : AbstractModel, IAbilityConfigProvider
    {
        private readonly Dictionary<int, GameplayEffectComponentConfig[]> _effects = new();
        private readonly Dictionary<int, AbilityComponentConfig[]> _abilities = new();
        private Config.GameplayCueConfig[] _cues = System.Array.Empty<Config.GameplayCueConfig>();
        private Config.MMCConfig[] _mmcs = System.Array.Empty<Config.MMCConfig>();
        private Config.TagHierarchyData _tagHierarchy;
        private readonly Dictionary<int, Config.AscConfigData> _ascConfigs = new();
        private readonly Dictionary<int, Config.AttrSetDef> _attrSetDefs = new();
        private readonly Dictionary<int, XParamTimeline> _timelines = new();

        private bool _installed;

        /// <summary>生产宿主需要隔离读写；未装配的旧工具仍可直接操作自己的缓存。</summary>
        private bool IsProduction => Architecture is GASArchitecture;

        protected override void OnInit() { }

        /// <summary>锁定 World 已安装的属性集与标签目录；运行时不能写入一份不会生效的定义。</summary>
        internal void SealStartupDefinitions() => _installed = true;

        /// <summary>释放宿主的全部定义并重置启动边界。</summary>
        protected override void OnDeinit()
        {
            _installed = false;
            _effects.Clear();
            _abilities.Clear();
            _cues = System.Array.Empty<Config.GameplayCueConfig>();
            _mmcs = System.Array.Empty<Config.MMCConfig>();
            _tagHierarchy = default;
            _ascConfigs.Clear();
            _attrSetDefs.Clear();
            _timelines.Clear();
        }

        // ── 注册 ──

        /// <summary>替换后续请求使用的效果定义；生产宿主不保留写入方的可变引用。</summary>
        public void RegisterEffect(int id, GameplayEffectComponentConfig[] configs)
            => _effects[id] = IsProduction ? BattleDefinitionCopy.Effect(configs) : configs;

        /// <summary>替换后续授予使用的技能定义，不就地改写现有实例。</summary>
        public void RegisterAbility(int id, AbilityComponentConfig[] configs)
            => _abilities[id] = IsProduction ? BattleDefinitionCopy.Ability(configs) : configs;

        /// <summary>复制 Cue 表及其嵌套参数，空输入表示无条目。</summary>
        public void RegisterCues(Config.GameplayCueConfig[] configs)
            => _cues = configs == null ? System.Array.Empty<Config.GameplayCueConfig>() : System.Array.ConvertAll(configs, CopyCue);

        /// <summary>替换后续授予使用的时间轴，隔离轨道与任务参数。</summary>
        public void RegisterTimelineAbility(int id, XParamTimeline timeline)
            => _timelines[id] = IsProduction ? BattleDefinitionCopy.Timeline(timeline) : timeline;

        /// <summary>复制 MMC 表和参数，空输入表示无条目。</summary>
        public void RegisterMmcs(Config.MMCConfig[] configs)
            => _mmcs = configs == null ? System.Array.Empty<Config.MMCConfig>() : System.Array.ConvertAll(configs, CopyMmc);

        /// <summary>安装前登记标签；World 已启动时拒绝无效的目录覆盖。</summary>
        public void RegisterTagHierarchy(Config.TagHierarchyData data)
        {
            if (_installed) throw new System.InvalidOperationException("Battle tags are fixed at startup.");
            _tagHierarchy = CopyHierarchy(data);
        }

        /// <summary>记录后续创建或启用使用的角色定义。</summary>
        public void RegisterAscConfig(int ascId, Config.AscConfigData config)
            => _ascConfigs[ascId] = CopyAsc(config);

        /// <summary>安装前登记属性集；不允许覆盖已分配的属性地址与默认值。</summary>
        public void RegisterAttrSetDef(int attrSetId, Config.AttrSetDef def)
        {
            if (_installed) throw new System.InvalidOperationException("Battle attribute sets are fixed at startup.");
            _attrSetDefs[attrSetId] = CopySet(def);
        }

        // ── 查询 ──

        /// <summary>读取独立的效果配方；缺失返回空引用。</summary>
        public GameplayEffectComponentConfig[] GetGameplayEffectConfig(int id)
            => _effects.TryGetValue(id, out var c) ? IsProduction ? BattleDefinitionCopy.Effect(c) : c : null;

        /// <summary>读取独立的技能定义；缺失返回空引用。</summary>
        public AbilityComponentConfig[] GetAbilityConfig(int id)
            => _abilities.TryGetValue(id, out var c) ? IsProduction ? BattleDefinitionCopy.Ability(c) : c : null;

        /// <summary>读取独立的 Cue 参数和标签，越界返回默认值。</summary>
        public Config.GameplayCueConfig GetGameplayCueConfig(int id)
            => id >= 0 && id < _cues.Length ? CopyCue(_cues[id]) : default;

        /// <summary>读取独立的 MMC 参数，越界返回默认值。</summary>
        public Config.MMCConfig GetMmcConfig(int id)
            => id >= 0 && id < _mmcs.Length ? CopyMmc(_mmcs[id]) : default;

        /// <summary>返回标签目录副本，不提供修改启动定义的旁路。</summary>
        public Config.TagHierarchyData GetTagHierarchy() => CopyHierarchy(_tagHierarchy);

        /// <summary>按编号读取角色定义的独立副本，缺失返回空值。</summary>
        public Config.AscConfigData? GetAscConfig(int ascId)
            => _ascConfigs.TryGetValue(ascId, out var c) ? CopyAsc(c) : null;

        /// <summary>按配置号读取属性集的独立副本，缺失返回空值。</summary>
        public Config.AttrSetDef? GetAttrSetDef(int attrSetId)
            => _attrSetDefs.TryGetValue(attrSetId, out var d) ? CopySet(d) : null;

        internal IEnumerable<KeyValuePair<int, Config.AttrSetDef>> GetAttributeSetDefinitions() => _attrSetDefs;

        /// <summary>按编号读取独立的时间轴定义，不存在返回空引用。</summary>
        public XParamTimeline GetTimelineAbilityParam(int id)
            => _timelines.TryGetValue(id, out var t) ? IsProduction ? BattleDefinitionCopy.Timeline(t) : t : null;

        #region 配置副本
        /// <summary>复制 Cue 参数和标签数组，类型键保持不变。</summary>
        private static Config.GameplayCueConfig CopyCue(Config.GameplayCueConfig value)
        {
            value.Param = BattleDefinitionCopy.Parameter(value.Param);
            value.RequiredTags = (int[])value.RequiredTags?.Clone();
            value.ImmunityTags = (int[])value.ImmunityTags?.Clone();
            return value;
        }

        /// <summary>复制 MMC 参数，保留逻辑键。</summary>
        private static Config.MMCConfig CopyMmc(Config.MMCConfig value)
        {
            value.Param = BattleDefinitionCopy.Parameter(value.Param);
            return value;
        }

        /// <summary>隔离角色依赖的三组引用数组。</summary>
        private static Config.AscConfigData CopyAsc(Config.AscConfigData value)
        {
            value.AttrSetIds = (int[])value.AttrSetIds?.Clone();
            value.Tags = (int[])value.Tags?.Clone();
            value.AbilityIds = (int[])value.AbilityIds?.Clone();
            return value;
        }

        /// <summary>属性行只有值字段，复制外层数组即可。</summary>
        private static Config.AttrSetDef CopySet(Config.AttrSetDef value)
        {
            value.Attributes = (Config.AttrInitDef[])value.Attributes?.Clone();
            return value;
        }

        /// <summary>隔离节点和每个节点的子节点编号。</summary>
        private static Config.TagHierarchyData CopyHierarchy(Config.TagHierarchyData value)
        {
            if (value.Tags == null) return value;
            value.Tags = (Config.TagNode[])value.Tags.Clone();
            for (var i = 0; i < value.Tags.Length; i++) value.Tags[i].Children = (int[])value.Tags[i].Children?.Clone();
            return value;
        }
        #endregion

        // ── 从 IConfigLoader 加载 ──

        /// <summary>加载单条 GE 配置</summary>
        public void LoadEffect(Config.IConfigLoader loader, int id, string fullPath)
        {
            var json = loader.LoadRaw(fullPath);
            if (string.IsNullOrWhiteSpace(json)) return;
            var components = loader.ParseGameplayEffect(json);
            if (components is { Length: > 0 } && !System.Array.Exists(components, item => item == null))
                RegisterEffect(id, components);
        }

        /// <summary>加载单条 Ability 配置</summary>
        public void LoadAbility(Config.IConfigLoader loader, int id, string fullPath)
        {
            var json = loader.LoadRaw(fullPath);
            if (string.IsNullOrWhiteSpace(json)) return;
            var components = loader.ParseAbility(json);
            if (components == null || components.Length == 0) return;
            foreach (var component in components)
                if (component == null || component is ConfAbilityBaseInfo info && info.Code != id) return;
            RegisterAbility(id, components);
        }

        /// <summary>加载标签层级 JSON → 注册到缓存</summary>
        public void LoadTags(Config.IConfigLoader loader, string fullPath)
        {
            var json = loader.LoadRaw(fullPath);
            if (json == null) return;
            RegisterTagHierarchy(loader.ParseTagHierarchy(json));
        }

        /// <summary>从目录加载所有 GE（文件名 = ID.json）</summary>
        public void LoadEffectsFromDir(Config.IConfigLoader loader, string dirPath)
        {
            var dir = new System.IO.DirectoryInfo(dirPath);
            if (!dir.Exists) return;
            foreach (var file in dir.GetFiles("*.json"))
            {
                if (int.TryParse(System.IO.Path.GetFileNameWithoutExtension(file.Name), out int id))
                {
                    LoadEffect(loader, id, file.FullName);
                }
            }
        }

        /// <summary>从目录加载所有 Ability（文件名 = ID.json）</summary>
        public void LoadAbilitiesFromDir(Config.IConfigLoader loader, string dirPath)
        {
            var dir = new System.IO.DirectoryInfo(dirPath);
            if (!dir.Exists) return;
            foreach (var file in dir.GetFiles("*.json"))
            {
                if (int.TryParse(System.IO.Path.GetFileNameWithoutExtension(file.Name), out int id))
                {
                    LoadAbility(loader, id, file.FullName);
                }
            }
        }

        /// <summary>加载单个 ASC 配置</summary>
        public void LoadAscConfig(Config.IConfigLoader loader, int ascId)
        {
            var config = loader.GetAscConfig(ascId);
            if (config != null) RegisterAscConfig(ascId, config.Value);
        }

        /// <summary>加载单个属性集定义</summary>
        public void LoadAttrSetDef(Config.IConfigLoader loader, int attrSetId)
        {
            var def = loader.GetAttrSetDef(attrSetId);
            if (def != null) RegisterAttrSetDef(attrSetId, def.Value);
        }
    }
}
