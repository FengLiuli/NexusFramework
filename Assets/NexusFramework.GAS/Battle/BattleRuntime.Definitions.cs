using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusFramework.GAS.ECS
{
    /// <summary>一次授予中内建技能会延迟读取的定义；不保留整个宿主的可变配置目录。</summary>
    internal sealed class BoundAbilityDefinitions : IAbilityConfigProvider
    {
        internal XParamTimeline Timeline;
        internal readonly Dictionary<int, GameplayEffectComponentConfig[]> Effects = new();

        /// <summary>为每个效果实例提供独立的参数，不能反向修改授予时的配方。</summary>
        public GameplayEffectComponentConfig[] GetGameplayEffectConfig(int id) =>
            Effects.TryGetValue(id, out var entries) ? BattleDefinitionCopy.Effect(entries) : null;

        /// <summary>只解析本次授予绑定的时间轴。</summary>
        public XParamTimeline GetTimelineAbilityParam(int id) => Timeline?.ID == id ? BattleDefinitionCopy.Timeline(Timeline) : null;
    }

    /// <summary>所有来源共用的战斗定义校验与引用绑定。</summary>
    public sealed partial class BattleRuntime
    {
        /// <summary>使用本 World 的标签、属性与技能目录检查提交副本，不写 Carrier 状态。</summary>
        private sealed partial class Execution
        {
            /// <summary>捕获技能依赖并检查内嵌原型；允许没有托管逻辑的纯数据型声明。</summary>
            internal bool CanGrant(AbilityComponentConfig[] entries, int depth = 0)
            {
                if (depth > 32 || entries == null || entries.Length == 0) return false;
                var types = new HashSet<Type>();
                foreach (var entry in entries)
                {
                    if (entry == null || !types.Add(entry.GetType())) return false;
                    var ok = entry switch
                    {
                        MCConfAbilityLogic logic => BindReferences(logic, depth),
                        // 自定义组件也能写入 MCModifiers，最终在原型建成后检查，不能靠配置类名猜测。
                        ConfAbilityCost cost => CanApply(cost.CostComponentConfigs, depth + 1),
                        ConfAbilityCooldown cd => CanApply(cd.CooldownComponentConfigs, depth + 1) &&
                            cd.CooldownComponentConfigs.Any(item => item is ConfDuration) &&
                            cd.CooldownComponentConfigs.Any(item => item is ConfEffectGrantedTags granted && granted.tags.Length > 0),
                        ConfAbilityAssetTags t => t.tags != null && Known(t.tags),
                        ConfAbilityActivationOwnedTags t => t.tags != null && Known(t.tags),
                        ConfBlockAbilityWithTags t => t.tags != null && Known(t.tags),
                        ConfCancelAbilityWithTags t => t.tags != null && Known(t.tags),
                        ConfAbilityActivationRequiredTags t => Known(t.all ?? t.tags, t.any, t.none),
                        ConfAbilityActivationBlockedTags t => Known(t.all, t.any, t.none ?? t.tags),
                        _ => true
                    };
                    if (!ok) return false;
                }
                return true;
            }

            /// <summary>按同一套规则递归校验效果、周期与溢出配方、效果授予的技能。</summary>
            internal bool CanApply(GameplayEffectComponentConfig[] entries, int depth = 0)
            {
                if (depth > 32 || entries == null || entries.Length == 0) return false;
                var types = new HashSet<Type>();
                foreach (var entry in entries)
                {
                    if (entry == null || !types.Add(entry.GetType())) return false;
                    var ok = entry switch
                    {
                        ConfDuration d => (d.duration == -1 || d.duration > 0) && Enum.IsDefined(typeof(TimeUnit), d.timeUnit),
                        ConfPeriod p => p.Period > 0 && p.GameplayEffectSettings != null &&
                            p.GameplayEffectSettings.All(effect => CanApply(effect, depth + 1)),
                        ConfStacking s => s.overflowEffects != null && s.overflowEffects.All(effect => CanApply(effect, depth + 1)),
                        MCConfModifiers m => m.modifierSettings is { Length: > 0 } && m.modifierSettings.All(ValidModifier),
                        MCConfGrantedAbility g => g.GrantedAbilities != null &&
                            g.GrantedAbilities.All(grant => CanGrant(grant.AbilityConfig?.ComponentConfigs, depth + 1)),
                        ConfCueBase c => c.cues != null && c.cues.All(ValidCue),
                        ConfEffectGrantedTags t => t.tags != null && Known(t.tags),
                        ConfAssetTags t => t.tags != null && Known(t.tags),
                        ConfApplicationCondition t => Known(t.tags),
                        ConfApplicationRequiredTags t => Known(t.all ?? t.tags, t.any, t.none),
                        ConfOngoingRequiredTags t => Known(t.all ?? t.tags, t.any, t.none),
                        ConfEffectImmunityTags t => Known(t.all, t.any ?? t.tags, t.none),
                        // 旧驱散别名是正向查询而非授予引用；未知正码保持不匹配，不能剔除为匹配全部的空条件。
                        ConfRemoveEffectWithTags t => Known(t.all, t.any, t.none) &&
                            (t.any != null || t.tags == null || t.tags.All(code => code > 0)),
                        _ => true
                    };
                    if (!ok) return false;
                }
                return true;
            }

            /// <summary>空条件没有限制；非空条件的全部代码必须已安装到本 World。</summary>
            private bool Known(params int[][] groups) => groups.All(group => group == null || group.All(HasTagCode));

            /// <summary>判定修饰器的运算、属性地址和计算器声明；目标尚未挂载已注册的槽并不等于地址无效。</summary>
            private bool ValidModifier(ModifierSetting modifier)
            {
                if (!_attributeSets.TryGetValue(modifier.AttrSetCode, out var set) ||
                    !set.TryGetSlot(FieldKey(modifier.AttrSetCode, modifier.AttrCode), out _) ||
                    !BattleAttributes.IsFinite(modifier.Magnitude) || !Enum.IsDefined(typeof(GEOperation), modifier.Operation) ||
                    modifier.Operation == GEOperation.Divide && modifier.Magnitude == 0) return false;
                var mmc = modifier.MMC;
                if (mmc == null || mmc.MmcType == null) return mmc?.MmcParameter == null;
                if (mmc.MmcType == typeof(MMCNone) && mmc.MmcParameter == null) return true;
                if (mmc.MmcParameter is MmcParaFloatScale scale &&
                    (!BattleAttributes.IsFinite(scale.K) || !BattleAttributes.IsFinite(scale.B))) return false;
                return ValidPair(mmc.MmcType, mmc.MmcParameter, typeof(ModMagnitudeCalculationBase), typeof(ModMagnitudeCalculationBase<>));
            }

            /// <summary>验证 Cue 构造与参数类型以及其要求和免疫标签，不提前播放表现。</summary>
            private bool ValidCue(GameplayCueConfig cue) => cue != null &&
                ValidPair(cue.CueType, cue.Param, typeof(GameplayCueBase), typeof(GameplayCueBase<>)) &&
                Known(cue.RequiredAllTags, cue.RequiredAnyTags, cue.RequiredNoneTags,
                    cue.ImmunityAllTags, cue.ImmunityAnyTags, cue.ImmunityNoneTags);

            /// <summary>只允许有公开无参构造函数的闭合逻辑类型；派生链声明的参数必须匹配。</summary>
            private static bool ValidPair(Type type, XParam parameter, Type expected, Type generic)
            {
                if (type == null || !expected.IsAssignableFrom(type) || type.IsAbstract || type.ContainsGenericParameters ||
                    type.GetConstructor(Type.EmptyTypes) == null) return false;
                for (var parent = type; parent != null; parent = parent.BaseType)
                    if (parent.IsGenericType && parent.GetGenericTypeDefinition() == generic)
                        return parent.GetGenericArguments()[0].IsInstanceOfType(parameter);
                return true;
            }

            /// <summary>绑定内建逻辑将使用的时间轴与效果；缺失引用或无效片段拒绝本次提交。</summary>
            private bool BindReferences(MCConfAbilityLogic logic, int depth)
            {
                if (!logic.CanLoad(_configuration, true, _types)) return false;
                var type = logic.ResolveType(_types);
                if (typeof(ALApplyEffect).IsAssignableFrom(type))
                {
                    logic.Definitions = new BoundAbilityDefinitions();
                    return CaptureEffects(logic.Definitions, ((XParamEffectIDs)logic.Param).IDs, depth);
                }
                if (!typeof(ALTimeline).IsAssignableFrom(type)) return true;
                var id = ((XParamALTimelineID)logic.Param).ID;
                var timeline = BattleDefinitionCopy.Timeline(_configuration.GetTimelineAbilityParam(id));
                if (timeline == null || timeline.ID != id || timeline.Tracks == null) return false;
                var definitions = new BoundAbilityDefinitions { Timeline = timeline };
                foreach (var track in timeline.Tracks)
                {
                    if (track?.TaskClips == null) return false;
                    foreach (var clip in track.TaskClips)
                    {
                        if (clip == null || string.IsNullOrWhiteSpace(clip.TaskType) || clip.StartTime < 0 ||
                            clip.EndTime < clip.StartTime || clip.EndTime > timeline.LifeTime) return false;
                        if (_types != null && !ValidClip(clip)) return false;
                        if (clip.Parameter is XParamApplyEffects apply && !CaptureEffects(definitions, apply.IDs, depth)) return false;
                    }
                }
                logic.Definitions = definitions;
                return true;
            }

            /// <summary>校验任务及其嵌套捕获器和 Cue 的本地配对，不构造运行时任务。</summary>
            private bool ValidClip(TaskClipData clip)
            {
                var task = _types.Tasks.GetLogicType(clip.TaskType);
                if (task?.GetConstructor(new[] { typeof(AbilityLogicBase) }) == null ||
                    _types.Tasks.GetParamType(clip.TaskType)?.IsInstanceOfType(clip.Parameter) != true) return false;
                if (typeof(TaskApplyEffects).IsAssignableFrom(task) && clip.Parameter is XParamApplyEffects apply)
                {
                    var catcher = _types.Catchers.GetLogicType(apply.CatcherType);
                    var expected = _types.Catchers.GetParamType(apply.CatcherType);
                    // 旧 C# 配方允许无参数的 CatchSelf 省略空对象。
                    if (apply.Param == null && expected == typeof(XParamNone)) apply.Param = new XParamNone();
                    return catcher?.GetConstructor(Type.EmptyTypes) != null && expected?.IsInstanceOfType(apply.Param) == true;
                }
                if (typeof(TaskPlayCue).IsAssignableFrom(task) && clip.Parameter is XParamCue cue)
                    return _types.Cues.GetCueLogicParamType(cue.CueType)?.IsInstanceOfType(cue.Param) == true &&
                        cue.RequiredTags != null && cue.ImmunityTags != null && ValidCue(cue.GetCueConfig(_types));
                return true;
            }

            /// <summary>按效果编号去重，递归验证后保存独立配方，避免触发帧读到后续覆盖。</summary>
            private bool CaptureEffects(BoundAbilityDefinitions definitions, int[] ids, int depth)
            {
                if (ids == null || ids.Length == 0) return false;
                foreach (var id in ids)
                {
                    if (definitions.Effects.ContainsKey(id)) continue;
                    var entries = BattleDefinitionCopy.Effect(_configuration?.GetGameplayEffectConfig(id));
                    if (!CanApply(entries, depth + 1)) return false;
                    definitions.Effects.Add(id, entries);
                }
                return true;
            }
        }
    }
}
