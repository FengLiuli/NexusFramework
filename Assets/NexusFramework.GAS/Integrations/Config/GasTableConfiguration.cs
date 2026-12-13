using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NexusFramework.Config;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.Models;
using NexusFramework.GAS.ECS;
using NexusFramework.Identity;
using NexusFramework.DataCarrier;

namespace NexusFramework.GAS.ConfigOnboarding
{
    /// <summary>已校验的启动定义；不持有 Config 宿主或生成行。</summary>
    public sealed class GasTableConfiguration
    {
        public const string SetTable = "tbgasconfigattributesets";
        public const string AttributeTable = "tbgasconfigattributes";
        public const string AscTable = "tbgasconfigascs";
        public const string SetColumn = "attribute_set_id";

        private readonly AttrSetDef[] mSets;
        private readonly AscConfigData[] mActors;
        private readonly Dictionary<string, int> mActorIds;

        private GasTableConfiguration(AttrSetDef[] sets, AscConfigData[] actors, Dictionary<string, int> actorIds)
        {
            mSets = sets;
            mActors = actors;
            mActorIds = actorIds;
        }

        /// <summary>在登记完所有必需包之后读取；投影只连接项目生成的行类型。</summary>
        public static GasTableConfiguration Read<TSet, TAttribute, TAsc>(TableModel tables,
            Func<TSet, (string Id, int Code)> readSet,
            Func<TAttribute, (string Id, string SetId, int Code, string InitialValue)> readAttribute,
            Func<TAsc, (string Id, string SetId, int Level)> readAsc)
        {
            if (tables == null) throw new ArgumentNullException(nameof(tables));
            if (readSet == null) throw new ArgumentNullException(nameof(readSet));
            if (readAttribute == null) throw new ArgumentNullException(nameof(readAttribute));
            if (readAsc == null) throw new ArgumentNullException(nameof(readAsc));

            var sets = ReadRows<TSet>(tables, SetTable).Select(readSet).OrderBy(row => row.Id, StringComparer.Ordinal).ToArray();
            var attributes = ReadRows<TAttribute>(tables, AttributeTable).Select(readAttribute).OrderBy(row => row.Id, StringComparer.Ordinal);
            var actors = ReadRows<TAsc>(tables, AscTable).Select(readAsc).OrderBy(row => row.Id, StringComparer.Ordinal).ToArray();
            var setIds = new Dictionary<string, int>(StringComparer.Ordinal);
            var setCodes = new HashSet<int>();
            var fields = new Dictionary<int, AttrInitDef>[sets.Length];
            for (var i = 0; i < sets.Length; i++)
            {
                var set = sets[i];
                if (set.Code <= 0 || !setCodes.Add(set.Code))
                    throw InvalidRow(SetTable, set.Id, $"invalid or duplicate set_code {set.Code}");
                setIds.Add(set.Id, i + 1);
                fields[i] = new Dictionary<int, AttrInitDef>();
            }

            foreach (var row in attributes)
            {
                var setId = ResolveSet<TSet>(tables, setIds, AttributeTable, row.Id, row.SetId);
                if (!float.TryParse(row.InitialValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    || float.IsNaN(value) || float.IsInfinity(value))
                    throw InvalidRow(AttributeTable, row.Id, $"invalid initial_value '{row.InitialValue}'");
                if (row.Code <= 0 || !fields[setId - 1].TryAdd(row.Code, new AttrInitDef { Code = row.Code, InitValue = value }))
                    throw InvalidRow(AttributeTable, row.Id, $"invalid or duplicate attribute_code {row.Code} in '{row.SetId}'");
            }

            var ascDefinitions = new AscConfigData[actors.Length];
            var actorIds = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < actors.Length; i++)
            {
                var actor = actors[i];
                var setId = ResolveSet<TSet>(tables, setIds, AscTable, actor.Id, actor.SetId);
                if (actor.Level <= 0) throw InvalidRow(AscTable, actor.Id, $"invalid level {actor.Level}");
                actorIds.Add(actor.Id, i + 1);
                ascDefinitions[i] = new AscConfigData { Level = actor.Level, AttrSetIds = new[] { setId } };
            }

            var setDefinitions = new AttrSetDef[sets.Length];
            for (var i = 0; i < sets.Length; i++)
            {
                if (fields[i].Count == 0)
                    throw InvalidRow(SetTable, sets[i].Id, "no active attribute rows");
                setDefinitions[i] = new AttrSetDef
                {
                    AttrSetCode = sets[i].Code,
                    Attributes = fields[i].Values.OrderBy(field => field.Code).ToArray()
                };
            }
            return new GasTableConfiguration(setDefinitions, ascDefinitions, actorIds);
        }

        #region 战斗表投影

        public const string TagTable = "tbgasconfigtags";
        public const string AscTagTable = "tbgasconfigasctags";
        public const string GrantTable = "tbgasconfiggrants";
        public const string AbilityTable = "tbgasconfigabilities";
        public const string TimelineTable = "tbgasconfigtimelines";
        public const string EffectTable = "tbgasconfigeffects";
        public const string CueTable = "tbgasconfigcues";
        public const string MmcTable = "tbgasconfigmmcs";

        private readonly List<TagNode> mTags = new();
        private readonly Dictionary<string, int> mAbilityIds = new(StringComparer.Ordinal);
        private readonly List<(int Timeline, int RequiredTag)> mAbilities = new();
        private readonly List<(string Name, int Duration, int Frame, int Effect)> mTimelines = new();
        private readonly List<(int Set, int Code, GEOperation Operation, float Magnitude, int Mmc, int Cue)> mEffects = new();
        private readonly List<(Type Type, int RequiredTag)> mCues = new();
        private readonly List<(float Scale, float Offset)> mMmcs = new();

        public bool TryGetAbilityId(string rowKey, out int id) => mAbilityIds.TryGetValue(rowKey, out id);

        /// <summary>读取完整表集。Cue 只允许项目显式提供的无参实现，不按表中字符串加载类型。</summary>
        public static GasTableConfiguration ReadCombat<TSet, TAttribute, TAsc, TTag, TAscTag, TGrant, TAbility, TTimeline, TEffect, TCue, TMmc>(
            TableModel tables, Func<TSet, (string Id, int Code)> readSet,
            Func<TAttribute, (string Id, string SetId, int Code, string InitialValue)> readAttribute,
            Func<TAsc, (string Id, string SetId, int Level)> readAsc,
            Func<TTag, (string Id, string Name)> readTag,
            Func<TAscTag, (string Id, string AscId, string TagId)> readAscTag,
            Func<TGrant, (string Id, string AscId, string AbilityId)> readGrant,
            Func<TAbility, (string Id, string TimelineId, string RequiredTagId)> readAbility,
            Func<TTimeline, (string Id, int DurationFrames, int TriggerFrame, string EffectId)> readTimeline,
            Func<TEffect, (string Id, string AttributeId, string Operation, string Magnitude, string MmcId, string CueId)> readEffect,
            Func<TCue, (string Id, string CueKey, string RequiredTagId)> readCue,
            Func<TMmc, (string Id, string Scale, string Offset)> readMmc,
            IReadOnlyDictionary<string, Type> cueTypes)
        {
            var sets = new Dictionary<string, int>(StringComparer.Ordinal);
            var attributes = new Dictionary<string, (string SetId, int Code)>(StringComparer.Ordinal);
            var result = Read<TSet, TAttribute, TAsc>(tables, row =>
            {
                var set = readSet(row);
                sets.Add(set.Id, set.Code);
                return set;
            }, row =>
            {
                var attribute = readAttribute(row);
                attributes.Add(attribute.Id, (attribute.SetId, attribute.Code));
                return attribute;
            }, readAsc);

            var tags = new Dictionary<string, int>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in ReadRows<TTag>(tables, TagTable).Select(readTag).OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                if (!TagKey.TryNormalize(row.Name, out var name, out _) || !names.Add(name))
                    throw InvalidRow(TagTable, row.Id, $"invalid or duplicate name '{row.Name}'");
                tags.Add(row.Id, tags.Count + 1);
                result.mTags.Add(new TagNode { Code = tags.Count, Name = name });
            }

            int RequiredTag(string table, string key, string tag) => string.IsNullOrEmpty(tag) ? 0 :
                Resolve<TTag, int>(tables, tags, table, key, "required_tag_id", TagTable, tag);

            var cues = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in ReadRows<TCue>(tables, CueTable).Select(readCue).OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                if (cueTypes == null || !cueTypes.TryGetValue(row.CueKey, out var type) || type == null || type.IsAbstract
                    || type.ContainsGenericParameters || !typeof(GameplayCueBase).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) == null)
                    throw InvalidRow(CueTable, row.Id, $"unsupported cue_key '{row.CueKey}'");
                cues.Add(row.Id, cues.Count + 1);
                result.mCues.Add((type, RequiredTag(CueTable, row.Id, row.RequiredTagId)));
            }

            var mmcs = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in ReadRows<TMmc>(tables, MmcTable).Select(readMmc).OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                mmcs.Add(row.Id, mmcs.Count + 1);
                result.mMmcs.Add((Number(MmcTable, row.Id, "scale", row.Scale), Number(MmcTable, row.Id, "offset", row.Offset)));
            }

            var effects = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in ReadRows<TEffect>(tables, EffectTable).Select(readEffect).OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var attr = Resolve<TAttribute, (string SetId, int Code)>(tables, attributes, EffectTable, row.Id, "attribute_id", AttributeTable, row.AttributeId);
                var mmc = string.IsNullOrEmpty(row.MmcId) ? 0 : Resolve<TMmc, int>(tables, mmcs, EffectTable, row.Id, "mmc_id", MmcTable, row.MmcId);
                var cue = string.IsNullOrEmpty(row.CueId) ? 0 : Resolve<TCue, int>(tables, cues, EffectTable, row.Id, "cue_id", CueTable, row.CueId);
                var operation = row.Operation switch
                {
                    "Minus" => GEOperation.Minus,
                    "Add" => GEOperation.Add,
                    _ => throw InvalidRow(EffectTable, row.Id, $"unsupported operation '{row.Operation}'")
                };
                var magnitude = Number(EffectTable, row.Id, "magnitude", row.Magnitude);
                if (mmc != 0)
                {
                    var (scale, offset) = result.mMmcs[mmc - 1];
                    if (float.IsInfinity(magnitude * scale + offset)) throw InvalidRow(EffectTable, row.Id, "MMC overflow");
                }
                effects.Add(row.Id, effects.Count + 1);
                result.mEffects.Add((sets[attr.SetId], attr.Code, operation, magnitude, mmc, cue));
            }

            var timelines = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in ReadRows<TTimeline>(tables, TimelineTable).Select(readTimeline).OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                if (row.TriggerFrame < 0 || row.TriggerFrame >= row.DurationFrames)
                    throw InvalidRow(TimelineTable, row.Id, "trigger_frame must be in [0, duration_frames)");
                var effect = Resolve<TEffect, int>(tables, effects, TimelineTable, row.Id, "effect_id", EffectTable, row.EffectId);
                timelines.Add(row.Id, timelines.Count + 1);
                result.mTimelines.Add((row.Id, row.DurationFrames, row.TriggerFrame, effect));
            }
            foreach (var row in ReadRows<TAbility>(tables, AbilityTable).Select(readAbility).OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var timeline = Resolve<TTimeline, int>(tables, timelines, AbilityTable, row.Id, "timeline_id", TimelineTable, row.TimelineId);
                result.mAbilityIds.Add(row.Id, result.mAbilities.Count + 1);
                result.mAbilities.Add((timeline, RequiredTag(AbilityTable, row.Id, row.RequiredTagId)));
            }

            var initialTags = new Dictionary<int, SortedSet<int>>();
            var grants = new Dictionary<int, SortedSet<int>>();
            foreach (var row in ReadRows<TAscTag>(tables, AscTagTable).Select(readAscTag).OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var actor = Resolve<TAsc, int>(tables, result.mActorIds, AscTagTable, row.Id, "asc_id", AscTable, row.AscId);
                var tag = Resolve<TTag, int>(tables, tags, AscTagTable, row.Id, "tag_id", TagTable, row.TagId);
                AddLink(initialTags, actor, tag, AscTagTable, row.Id);
            }
            foreach (var row in ReadRows<TGrant>(tables, GrantTable).Select(readGrant).OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var actor = Resolve<TAsc, int>(tables, result.mActorIds, GrantTable, row.Id, "asc_id", AscTable, row.AscId);
                var ability = Resolve<TAbility, int>(tables, result.mAbilityIds, GrantTable, row.Id, "ability_id", AbilityTable, row.AbilityId);
                var timeline = result.mAbilities[ability - 1].Timeline;
                var effect = result.mEffects[result.mTimelines[timeline - 1].Effect - 1];
                if (result.mSets[result.mActors[actor - 1].AttrSetIds[0] - 1].AttrSetCode != effect.Set)
                    throw InvalidRow(GrantTable, row.Id, $"ASC '{row.AscId}' lacks the attribute set targeted by '{row.AbilityId}'");
                AddLink(grants, actor, ability, GrantTable, row.Id);
            }
            foreach (var pair in initialTags) result.mActors[pair.Key - 1].Tags = pair.Value.ToArray();
            foreach (var pair in grants) result.mActors[pair.Key - 1].AbilityIds = pair.Value.ToArray();
            return result;
        }

        private static void AddLink(Dictionary<int, SortedSet<int>> links, int actor, int target, string table, string key)
        {
            if (!links.TryGetValue(actor, out var items)) links.Add(actor, items = new SortedSet<int>());
            if (!items.Add(target)) throw InvalidRow(table, key, "duplicate ASC association");
        }

        private static float Number(string table, string key, string column, string text)
        {
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || float.IsNaN(value) || float.IsInfinity(value))
                throw InvalidRow(table, key, $"invalid {column} '{text}'");
            return value;
        }

        private static TValue Resolve<TRow, TValue>(TableModel tables, Dictionary<string, TValue> index,
            string table, string key, string column, string targetTable, string target)
        {
            if (tables.TryResolveReference<TRow>(table, key, column, targetTable, target, out _)
                && index.TryGetValue(target, out var value)) return value;
            throw InvalidRow(table, key, $"{column} could not resolve '{targetTable}[{target}]'");
        }

        #endregion

        /// <summary>返回当前快照的内部编号；不要持久化该编号。</summary>
        public bool TryGetAscId(string rowKey, out int id) => mActorIds.TryGetValue(rowKey, out id);

        /// <summary>从 GAS 宿主的 OnInit 调用，在生产属性集安装之前。禁止事后补装。</summary>
        public void InstallDuringInitialization(GASArchitecture host)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (host.State != ArchitectureState.Initializing)
                throw new InvalidOperationException("Install GAS table definitions from the GAS host's OnInit.");
            var config = host.GetModel<ConfigModel>()
                ?? throw new InvalidOperationException("The GAS configuration model is not available.");

            // 先检查所有内部编号，避免覆盖既有纯 C# 定义或部分安装。
            for (var i = 0; i < mSets.Length; i++)
                if (config.GetAttrSetDef(i + 1).HasValue)
                    throw new InvalidOperationException($"A GAS attribute set already uses config ID {i + 1}.");
            for (var i = 0; i < mActors.Length; i++)
                if (config.GetAscConfig(i + 1).HasValue)
                    throw new InvalidOperationException($"A GAS ASC already uses config ID {i + 1}.");
            InstallCombat(config);
            for (var i = 0; i < mSets.Length; i++)
            {
                var set = mSets[i];
                set.Attributes = (AttrInitDef[])set.Attributes.Clone();
                config.RegisterAttrSetDef(i + 1, set);
            }
            for (var i = 0; i < mActors.Length; i++)
            {
                var actor = mActors[i];
                actor.AttrSetIds = (int[])actor.AttrSetIds.Clone();
                actor.Tags = (int[])actor.Tags?.Clone();
                actor.AbilityIds = (int[])actor.AbilityIds?.Clone();
                config.RegisterAscConfig(i + 1, actor);
            }
        }

        private void InstallCombat(ConfigModel config)
        {
            if (mTags.Count > 0 && config.GetTagHierarchy().Tags?.Length > 0)
                throw new InvalidOperationException("GAS tags have already been configured.");
            for (var id = 1; id <= mAbilities.Count; id++)
                if (config.GetAbilityConfig(id) != null) throw new InvalidOperationException($"Duplicate GAS ability ID {id}.");
            for (var id = 1; id <= mTimelines.Count; id++)
                if (config.GetTimelineAbilityParam(id) != null) throw new InvalidOperationException($"Duplicate GAS timeline ID {id}.");
            for (var id = 1; id <= mEffects.Count; id++)
                if (config.GetGameplayEffectConfig(id) != null) throw new InvalidOperationException($"Duplicate GAS effect ID {id}.");

            if (mTags.Count > 0) config.RegisterTagHierarchy(new TagHierarchyData { Tags = mTags.ToArray() });
            if (mTimelines.Count > 0)
            {
                AbilityLogicFactory.Register(typeof(ALTimeline).FullName, typeof(ALTimeline));
                AbilityLogicFactory.RegisterAbilityTask(typeof(TaskApplyEffects).FullName, typeof(TaskApplyEffects));
                TargetCatcherHelper.RegisterTargetCatcher(typeof(CatchSelf).FullName, typeof(CatchSelf), typeof(XParamNone));
            }
            // 每次安装重新构造可变组件和参数，不替换宿主全局 Cue/MMC 数组。
            for (var i = 0; i < mEffects.Count; i++)
            {
                var effect = mEffects[i];
                var mmc = new ECS.MMCConfig();
                if (effect.Mmc != 0)
                {
                    var (scale, offset) = mMmcs[effect.Mmc - 1];
                    mmc.MmcType = typeof(LinearMagnitude);
                    mmc.MmcParameter = new MmcParaFloatScale(scale, offset);
                }
                var setting = new ModifierSetting
                {
                    AttrSetCode = effect.Set, AttrCode = effect.Code, Operation = effect.Operation,
                    Magnitude = effect.Magnitude, MMC = mmc
                };
                var components = new List<GameplayEffectComponentConfig>
                {
                    new MCConfModifiers { modifierSettings = new[] { setting } }
                };
                if (effect.Cue != 0)
                {
                    var (type, tag) = mCues[effect.Cue - 1];
                    var cue = new ECS.GameplayCueConfig(type, new XParamNone(), tag == 0 ? null : new[] { tag });
                    components.Add(new ConfCueOnApply { cues = new[] { cue } });
                }
                config.RegisterEffect(i + 1, components.ToArray());
            }
            for (var i = 0; i < mTimelines.Count; i++)
            {
                var timeline = mTimelines[i];
                var track = new Track { Name = timeline.Name };
                var apply = new XParamApplyEffects(new[] { timeline.Effect });
                apply.SetCatcherType(typeof(CatchSelf).FullName);
                track.TaskClips.Add(new TaskClipData
                {
                    Name = nameof(TaskApplyEffects), TaskType = typeof(TaskApplyEffects).FullName,
                    StartTime = timeline.Frame, EndTime = timeline.Frame, Parameter = apply
                });
                config.RegisterTimelineAbility(i + 1, new XParamTimeline(i + 1, timeline.Name, timeline.Duration, false, new List<Track> { track }));
            }
            for (var i = 0; i < mAbilities.Count; i++)
            {
                var (timeline, tag) = mAbilities[i];
                var components = new List<AbilityComponentConfig>
                {
                    new MCConfAbilityLogic { AbilityLogicType = typeof(ALTimeline).FullName, Param = new XParamALTimelineID(timeline) }
                };
                if (tag != 0) components.Add(new ConfAbilityActivationRequiredTags { all = new[] { tag } });
                config.RegisterAbility(i + 1, components.ToArray());
            }
        }

        // 内置 MMCScalableFloat 读取序列化字段而非注入的参数，表格路径必须使用当前参数。
        public sealed class LinearMagnitude : ModMagnitudeCalculationBase<MmcParaFloatScale>
        {
            public override float CalculateMagnitude(MmcContext context, float magnitude) => magnitude * Parameter.K + Parameter.B;
        }

        private static List<TRow> ReadRows<TRow>(TableModel tables, string table)
        {
            if (!tables.TryGetTable<TRow>(table, out var reader))
                throw new InvalidOperationException($"Missing or incompatible GAS table '{table}'.");
            var rows = new List<TRow>(reader.Count);
            reader.CopyRowsTo(rows);
            return rows;
        }

        private static int ResolveSet<TSet>(TableModel tables, Dictionary<string, int> setIds,
            string sourceTable, string sourceKey, string targetKey)
        {
            if (tables.TryResolveReference<TSet>(sourceTable, sourceKey, SetColumn, SetTable, targetKey, out _)
                && setIds.TryGetValue(targetKey, out var setId)) return setId;
            throw InvalidRow(sourceTable, sourceKey, $"{SetColumn} could not resolve '{SetTable}[{targetKey}]'");
        }

        private static InvalidOperationException InvalidRow(string table, string key, string reason) =>
            new($"Invalid GAS row '{table}[{key}]': {reason}.");
    }
}
