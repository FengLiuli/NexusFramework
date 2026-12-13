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

        protected override void OnInit() { }

        protected override void OnDeinit()
        {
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

        public void RegisterEffect(int id, GameplayEffectComponentConfig[] configs)
            => _effects[id] = configs;

        public void RegisterAbility(int id, AbilityComponentConfig[] configs)
            => _abilities[id] = configs;

        public void RegisterCues(Config.GameplayCueConfig[] configs)
            => _cues = configs;

        public void RegisterTimelineAbility(int id, XParamTimeline timeline)
            => _timelines[id] = timeline;

        public void RegisterMmcs(Config.MMCConfig[] configs)
            => _mmcs = configs;

        public void RegisterTagHierarchy(Config.TagHierarchyData data)
            => _tagHierarchy = data;

        public void RegisterAscConfig(int ascId, Config.AscConfigData config)
            => _ascConfigs[ascId] = config;

        public void RegisterAttrSetDef(int attrSetId, Config.AttrSetDef def)
            => _attrSetDefs[attrSetId] = def;

        // ── 查询 ──

        public GameplayEffectComponentConfig[] GetGameplayEffectConfig(int id)
            => _effects.TryGetValue(id, out var c) ? c : null;

        public AbilityComponentConfig[] GetAbilityConfig(int id)
            => _abilities.TryGetValue(id, out var c) ? c : null;

        public Config.GameplayCueConfig GetGameplayCueConfig(int id)
            => id >= 0 && id < _cues.Length ? _cues[id] : default;

        public Config.MMCConfig GetMmcConfig(int id)
            => id >= 0 && id < _mmcs.Length ? _mmcs[id] : default;

        public Config.TagHierarchyData GetTagHierarchy()
            => _tagHierarchy;

        public Config.AscConfigData? GetAscConfig(int ascId)
            => _ascConfigs.TryGetValue(ascId, out var c) ? c : null;

        public Config.AttrSetDef? GetAttrSetDef(int attrSetId)
            => _attrSetDefs.TryGetValue(attrSetId, out var d) ? d : null;

        internal IEnumerable<KeyValuePair<int, Config.AttrSetDef>> GetAttributeSetDefinitions() => _attrSetDefs;

        /// <summary>按 ID 取时间轴定义，不存在返回 null。</summary>
        public XParamTimeline GetTimelineAbilityParam(int id)
            => _timelines.TryGetValue(id, out var t) ? t : null;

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
