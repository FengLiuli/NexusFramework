using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using NexusFramework;
using NexusFramework.GAS.ECS;
using UnityEngine;

namespace NexusFramework.GAS.Config
{
    public class JsonConfigLoader : IConfigLoader
    {
        public bool Initialized { get; set; }

        void ICanInit.Init() => Initialized = true;
        void ICanInit.Deinit() => Initialized = false;

        public string LoadRaw(string fullPath)
        {
            if (!File.Exists(fullPath)) return null;
            return File.ReadAllText(fullPath);
        }

        public GameplayEffectComponentConfig[] ParseGameplayEffect(string json)
        {
            var row = ReadRow(json);
            if (row == null) return null;
            var components = new List<GameplayEffectComponentConfig>();
            var timed = row.ContainsKey("DurationFrames");
            if (timed)
            {
                if (!Positive(row, "DurationFrames", out var frames)) return null;
                row.Remove("DurationFrames");
                components.Add(new ConfDuration { duration = frames, timeUnit = TimeUnit.Frame });
            }
            if (row.ContainsKey("GrantedTag"))
            {
                if (!timed || !Positive(row, "GrantedTag", out var tag)) return null;
                row.Remove("GrantedTag");
                components.Add(new ConfEffectGrantedTags { tags = new[] { tag } });
            }
            else if (row.Remove("GrantedTags", out var granted))
            {
                if (!timed || !Tags(granted, out var codes)) return null;
                components.Add(new ConfEffectGrantedTags { tags = codes });
            }
            if (row.Remove("Modifiers", out var modifiers))
            {
                if (!ArrayItems(modifiers, out var items)) return null;
                var settings = new ModifierSetting[items.Count];
                for (var i = 0; i < items.Count; i++)
                    if (!Modifier(items[i], out settings[i])) return null;
                components.Add(new MCConfModifiers { modifierSettings = settings });
            }
            if (row.Remove("CueOnApply", out var cues))
            {
                if (!ArrayItems(cues, out var items)) return null;
                var runtime = new ECS.GameplayCueConfig[items.Count];
                for (var i = 0; i < items.Count; i++)
                {
                    var cue = ParseGameplayCue(items[i]);
                    if (cue.CueType == null) return null;
                    runtime[i] = new ECS.GameplayCueConfig(CueHelper.GetCueType(cue.CueType), cue.Param);
                }
                components.Add(new ConfCueOnApply { cues = runtime });
            }
            if (components.Count == (timed ? 1 : 0)) return null;
            foreach (var pair in row)
            {
                if (!Tags(pair.Value, out var tags)) return null;
                switch (pair.Key)
                {
                    case "AssetTags": components.Add(new ConfAssetTags { tags = tags }); break;
                    case "ApplicationRequiredTags": components.Add(new ConfApplicationRequiredTags { all = tags }); break;
                    case "OngoingRequiredTags" when timed: components.Add(new ConfOngoingRequiredTags { all = tags }); break;
                    case "ImmunityTags" when timed: components.Add(new ConfEffectImmunityTags { all = tags }); break;
                    default: return null;
                }
            }
            return components.ToArray();
        }

        private bool Modifier(string json, out ModifierSetting setting)
        {
            setting = default;
            var row = ReadRow(json);
            if (row == null || !Positive(row, "AttrSetCode", out setting.AttrSetCode) ||
                !Positive(row, "AttrCode", out setting.AttrCode) || !Number(row, "Magnitude", out setting.Magnitude) ||
                !Text(row, "Operation", out var operation) ||
                !Enum.IsDefined(typeof(GEOperation), operation)) return false;
            setting.Operation = (GEOperation)Enum.Parse(typeof(GEOperation), operation);
            setting.MMC = new ECS.MMCConfig();
            if (row.Remove("MMC", out var nested))
            {
                var mmc = ParseMmc(nested);
                if (mmc.MmcType == null) return false;
                setting.MMC.MmcType = GasMmcHelper.GetMmcType(mmc.MmcType);
                setting.MMC.MmcParameter = mmc.Param;
            }
            return row.Count == 4 && (setting.Operation != GEOperation.Divide ||
                setting.Magnitude != 0 && setting.MMC.MmcType == null);
        }

        public AbilityComponentConfig[] ParseAbility(string json)
        {
            var row = ReadRow(json);
            if (row == null || !Positive(row, "Code", out var code) || !Text(row, "Type", out var key)) return null;
            var logic = AbilityLogicFactory.GetAbilityLogicType(key);
            if (logic == null || logic.IsAbstract || logic.ContainsGenericParameters ||
                !typeof(AbilityLogicBase).IsAssignableFrom(logic)) return null;
            var level = 0;
            if (row.Remove("Level", out var rawLevel) &&
                !int.TryParse(rawLevel, NumberStyles.None, CultureInfo.InvariantCulture, out level)) return null;
            var components = new List<AbilityComponentConfig> { new ConfAbilityBaseInfo { Code = code, Level = level } };
            if (row.Remove("Cost", out var cost))
            {
                var effect = ParseGameplayEffect(cost);
                if (effect == null || effect.Length != 1 || effect[0] is not MCConfModifiers modifiers) return null;
                var attributes = new HashSet<(int, int)>();
                foreach (var item in modifiers.modifierSettings)
                    if (item.Operation != GEOperation.Minus || item.Magnitude <= 0 || item.MMC.MmcType != null ||
                        !attributes.Add((item.AttrSetCode, item.AttrCode))) return null;
                components.Add(new ConfAbilityCost { CostComponentConfigs = effect });
            }
            if (row.Remove("Cooldown", out var cooldown))
            {
                var effect = ParseGameplayEffect(cooldown);
                if (effect == null || effect.Length != 2 || effect[0] is not ConfDuration duration ||
                    effect[1] is not ConfEffectGrantedTags) return null;
                components.Add(new ConfAbilityCooldown { Cooldown = duration.duration, CooldownComponentConfigs = effect });
            }
            foreach (var field in AbilityTagFields)
            {
                if (!row.Remove(field, out var raw)) continue;
                if (!Tags(raw, out var tags)) return null;
                components.Add(field switch
                {
                    "AssetTags" => new ConfAbilityAssetTags { tags = tags },
                    "ActivationOwnedTags" => new ConfAbilityActivationOwnedTags { tags = tags },
                    "ActivationRequiredTags" => new ConfAbilityActivationRequiredTags { all = tags },
                    "ActivationBlockedTags" => new ConfAbilityActivationBlockedTags { all = tags },
                    "CancelAbilityWithTags" => new ConfCancelAbilityWithTags { tags = tags },
                    _ => new ConfBlockAbilityWithTags { tags = tags }
                });
            }
            var param = Parameter(row, AbilityLogicFactory.GetAbilityLogicParamType(key), 2);
            if (param == null || !MatchesParameter(logic, typeof(AbilityLogicBase<>), param)) return null;
            components.Add(new MCConfAbilityLogic { AbilityLogicType = key, Param = param });
            return components.ToArray();
        }

        private static readonly string[] AbilityTagFields = { "AssetTags", "ActivationOwnedTags", "ActivationRequiredTags",
            "ActivationBlockedTags", "CancelAbilityWithTags", "BlockAbilityWithTags" };

        private static bool MatchesParameter(Type type, Type definition, XParam param)
        {
            for (; type != null; type = type.BaseType)
                if (type.IsGenericType && type.GetGenericTypeDefinition() == definition)
                    return type.GetGenericArguments()[0].IsInstanceOfType(param);
            return true;
        }

        public GameplayCueConfig ParseGameplayCue(string json)
        {
            var row = ReadRow(json);
            if (row == null || !Text(row, "Type", out var key)) return default;
            var param = Parameter(row, CueHelper.GetCueLogicParamType(key), 1);
            if (param == null) return default;
            var type = CueHelper.GetCueType(key);
            if (!CanCreate<GameplayCueBase>(type) || !MatchesParameter(type, typeof(GameplayCueBase<>), param)) return default;
            return new GameplayCueConfig { CueType = key, Param = param };
        }

        public MMCConfig ParseMmc(string json)
        {
            var row = ReadRow(json);
            if (row == null || row.Count != 3 || !Text(row, "Type", out var key) ||
                GasMmcHelper.GetMmcParamType(key) != typeof(MmcParaFloatScale) ||
                !Number(row, "K", out var k) || !Number(row, "B", out var b)) return default;
            if (!CanCreate<ModMagnitudeCalculationBase<MmcParaFloatScale>>(GasMmcHelper.GetMmcType(key))) return default;
            return new MMCConfig { MmcType = key, Param = new MmcParaFloatScale(k, b) };
        }

        private static bool CanCreate<T>(Type type) => type != null && !type.IsAbstract &&
            !type.ContainsGenericParameters && typeof(T).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) != null;

        private static XParam Parameter(Dictionary<string, string> row, Type type, int required)
        {
            if (type == typeof(XParamNone) && row.Count == required) return new XParamNone();
            if (row.Count != required + 1) return null;
            if (type == typeof(XParamString) && Text(row, "Value", out var text)) return new XParamString(text);
            if (type == typeof(XParamFloat) && Number(row, "Value", out var number)) return new XParamFloat(number);
            return null;
        }

        private static readonly Regex Scalar = new Regex(
            @"\G(?:""[^""\\\x00-\x1f]*""|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)");

        private static Dictionary<string, string> ReadRow(string json)
        {
            var row = new Dictionary<string, string>(StringComparer.Ordinal);
            return ReadContainer(json, row, null) ? row : null;
        }

        private static bool ArrayItems(string json, out List<string> items)
        {
            items = new List<string>();
            return ReadContainer(json, null, items);
        }

        // 子对象只按所在字段的契约解析，不允许输入指定反序列化类型。
        private static bool ReadContainer(string json, Dictionary<string, string> row, List<string> items)
        {
            if (string.IsNullOrEmpty(json) || json.Length > 4096) return false;
            var offset = 0;
            SkipSpace();
            if (offset == json.Length || json[offset] != (row != null ? '{' : '[')) return false;
            return Container(0) && offset == json.Length;

            void SkipSpace()
            {
                while (offset < json.Length && json[offset] is ' ' or '\t' or '\n' or '\r') offset++;
            }

            bool Container(int depth)
            {
                if (depth >= 6) return false;
                var obj = json[offset++] == '{';
                SkipSpace();
                while (offset < json.Length)
                {
                    string key = null;
                    if (obj)
                    {
                        var name = Scalar.Match(json, offset);
                        if (!name.Success || json[offset] != '"') return false;
                        key = json.Substring(offset + 1, name.Length - 2);
                        offset += name.Length;
                        SkipSpace();
                        if (offset == json.Length || json[offset++] != ':') return false;
                        SkipSpace();
                    }
                    if (offset == json.Length) return false;
                    var start = offset;
                    if (json[offset] is '[' or '{')
                    {
                        if (!Container(depth + 1)) return false;
                    }
                    else
                    {
                        var token = Scalar.Match(json, offset);
                        if (!token.Success) return false;
                        offset += token.Length;
                    }
                    if (depth == 0)
                    {
                        var value = json.Substring(start, offset - start);
                        if (obj)
                        {
                            if (!row.TryAdd(key, value)) return false;
                        }
                        else items.Add(value);
                    }
                    SkipSpace();
                    if (offset == json.Length) return false;
                    var delimiter = json[offset++];
                    if (delimiter == (obj ? '}' : ']'))
                    {
                        if (depth == 0) SkipSpace();
                        return true;
                    }
                    if (delimiter != ',') return false;
                    SkipSpace();
                }
                return false;
            }
        }

        private static bool Tags(string json, out int[] tags)
        {
            tags = null;
            if (!ArrayItems(json, out var items)) return false;
            tags = new int[items.Count];
            var seen = new HashSet<int>();
            for (var i = 0; i < items.Count; i++)
                if (!int.TryParse(items[i], NumberStyles.None, CultureInfo.InvariantCulture, out tags[i]) ||
                    tags[i] <= 0 || !seen.Add(tags[i])) return false;
            return true;
        }

        private static bool Positive(Dictionary<string, string> row, string key, out int value)
        {
            row.TryGetValue(key, out var raw);
            return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
        }

        private static bool Number(Dictionary<string, string> row, string key, out float value)
        {
            row.TryGetValue(key, out var raw);
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !float.IsInfinity(value) && !float.IsNaN(value);
        }

        private static bool Text(Dictionary<string, string> row, string key, out string value)
        {
            value = row.TryGetValue(key, out var raw) && raw[0] == '"' ? raw.Substring(1, raw.Length - 2) : null;
            return !string.IsNullOrWhiteSpace(value);
        }

        public TagHierarchyData ParseTagHierarchy(string json)
        {
            if (string.IsNullOrEmpty(json)) return default;
            var node = JsonUtility.FromJson<TagNode>(json);
            return new TagHierarchyData { Tags = new[] { node } };
        }

        // ── ASC 运行时创建（Luban 场景，JSON 模式暂不支持）──

        public AscConfigData? GetAscConfig(int ascId)
        {
            Debug.LogWarning("[JsonConfigLoader] GetAscConfig not implemented (Luban only)");
            return null;
        }

        public AttrSetDef? GetAttrSetDef(int attrSetId)
        {
            Debug.LogWarning("[JsonConfigLoader] GetAttrSetDef not implemented (Luban only)");
            return null;
        }

        public XParamTimeline GetTimelineAbilityParam(int id)
        {
            Debug.LogWarning("[JsonConfigLoader] GetTimelineAbilityParam not implemented (Luban only)");
            return null;
        }
    }
}
