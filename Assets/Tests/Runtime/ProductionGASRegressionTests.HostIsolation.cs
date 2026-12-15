using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NexusFramework.GAS.Services;
using NUnit.Framework;
using Unity.Entities;

namespace NexusFramework.GAS.Tests.Runtime
{
    /// <summary>在两个生产宿主上验证同名异构类型、参数和延迟执行的隔离。</summary>
    public sealed partial class ProductionGASRegressionTests
    {
        private const string LocalAlias = "test.gas.host.local";

        /// <summary>交换启动顺序与关闭顺序；关闭其中之一后，幸存宿主再次解析并执行五种配对。</summary>
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void HostTypePairsAreIsolatedDuringExecutionAndShutdown(bool startTextFirst, bool closeTextFirst)
        {
            using var first = new Host(30f, useTimeline: false);
            using var second = new Host(30f, useTimeline: false, instanceId: 1);
            var firstActor = CreateActor(first);
            RegisterLocalPairs(first, startTextFirst);
            var secondActor = CreateActor(second);
            RegisterLocalPairs(second, !startTextFirst);
            Assert.That(firstActor, Is.EqualTo(secondActor));
            Assert.That(first.BattleTypes, Is.Not.SameAs(second.BattleTypes));
            Assert.That(CueHelper.GetCueType(LocalAlias), Is.Null);
            RunLocalPairs(first, firstActor, startTextFirst);
            RunLocalPairs(second, secondActor, !startTextFirst);

            var closing = startTextFirst == closeTextFirst ? first : second;
            var survivor = ReferenceEquals(closing, first) ? second : first;
            var retired = closing.BattleTypes;
            var oldLoader = closing.GetUtility<IConfigLoader>();
            closing.Dispose();
            Assert.That(retired.Abilities.GetLogicType(LocalAlias), Is.Null);
            Assert.That(retired.Cues.GetCueType(LocalAlias), Is.Null);
            Assert.That(retired.Tasks.GetLogicType(LocalAlias), Is.Null);
            Assert.That(retired.Mmcs.GetLogicType(LocalAlias), Is.Null);
            Assert.That(retired.Catchers.GetLogicType(LocalAlias), Is.Null);
            Assert.Throws<ObjectDisposedException>(() => retired.Abilities.Register(LocalAlias, typeof(ParameterProbeLogic), typeof(XParamFloat)));
            Assert.That(oldLoader.ParseAbility(LocalAbilityJson(!closeTextFirst)), Is.Null);
            RunLocalPairs(survivor, SpawnActor(survivor), !closeTextFirst);
        }

        /// <summary>在不同宿主的五个类别下登记同一别名；拒绝冲突写入，且不会覆盖旧配对。</summary>
        private static void RegisterLocalPairs(Host host, bool text)
        {
            var types = host.BattleTypes;
            Assert.That(types, Is.SameAs(host.GetService<CueService>().Types));
            var param = text ? typeof(XParamString) : typeof(XParamFloat);
            var logic = text ? typeof(TextAbilityProbe) : typeof(ParameterProbeLogic);
            types.Abilities.Register(LocalAlias, logic, param);
            Assert.DoesNotThrow(() => types.Abilities.Register(LocalAlias, logic, param));
            Assert.Throws<InvalidOperationException>(() => types.Abilities.Register(LocalAlias, typeof(ImmediateCostLogic), typeof(XParamNone)));
            types.Cues.Register(LocalAlias, text ? typeof(TextCueProbe) : typeof(NumberCueProbe), param);
            types.Tasks.Register(LocalAlias, text ? typeof(TextTaskProbe) : typeof(NumberTaskProbe), param);
            types.Catchers.Register(LocalAlias, text ? typeof(TextCatcherProbe) : typeof(NumberCatcherProbe), param);
            types.Mmcs.Register(LocalAlias, text ? typeof(TextMmcProbe) : typeof(NumberMmcProbe), param);
            Assert.That(types.Abilities.GetParamType(LocalAlias), Is.SameAs(param));
            Assert.That(types.Mmcs.GetParamType(LocalAlias), Is.SameAs(param));
            Assert.That(types.Tasks.GetParamType(LocalAlias), Is.SameAs(param));
            Assert.That(types.Catchers.GetParamType(LocalAlias), Is.SameAs(param));
            Assert.That(types.Cues.GetCueLogicParamType(LocalAlias), Is.SameAs(param));
        }

        /// <summary>为相同类型名称构造两种 JSON 参数形状。</summary>
        private static string LocalAbilityJson(bool text) =>
            $@"{{""Code"":{ProbeAbility},""Type"":""{LocalAlias}"",""Value"":{(text ? "\"owner\"" : "6")}}}";

        /// <summary>重新通过当前 JSON 入口读取技能和 Cue，并运行时间轴任务、目标捕获、MMC 和表现回调。</summary>
        private static void RunLocalPairs(Host host, int actor, bool text)
        {
            var types = host.BattleTypes;
            var loader = host.GetUtility<IConfigLoader>();
            var ability = loader.ParseAbility(LocalAbilityJson(text));
            Assert.That(ability, Is.Not.Null);
            var cueJson = $@"{{""Type"":""{LocalAlias}"",""Value"":{(text ? "\"owner\"" : "6")}}}";
            var info = loader.ParseGameplayCue(cueJson);
            Assert.That(info.CueType, Is.EqualTo(LocalAlias));
            Assert.That(info.Param, Is.TypeOf(text ? typeof(XParamString) : typeof(XParamFloat)));
            var model = host.GetModel<ConfigModel>();
            model.RegisterAbility(ProbeAbility, ability);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, ProbeAbility), actor);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, ProbeAbility), actor);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var logic = manager.GetComponentObject<MCAbilityLogic>(FindGrantedAbility(host, actor, ProbeAbility)).logic;
            if (text) Assert.That(((TextAbilityProbe)logic).Observed, Is.EqualTo("owner"));
            else Assert.That(((ParameterProbeLogic)logic).Observed, Is.EqualTo(6f));

            // MMC 自定义参数并非 JSON 的 K/B 子集，走 C# 类型装配而不是伪造 JSON 支持。
            var modifier = (MCConfModifiers)Subtract(Health, 2f)[0];
            modifier.modifierSettings[0].MMC = new NexusFramework.GAS.ECS.MMCConfig
            {
                MmcType = types.Mmcs.GetLogicType(LocalAlias), MmcParameter = info.Param
            };
            var cue = new NexusFramework.GAS.ECS.GameplayCueConfig(types.Cues.GetCueType(info.CueType), info.Param);
            model.RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
            {
                modifier, new ConfDuration { duration = 12, timeUnit = TimeUnit.Frame },
                new ConfCueOnTick { cues = new[] { cue } }
            });
            var apply = new XParamApplyEffects(new[] { DamageEffect });
            apply.SetCatcherType(LocalAlias);
            apply.SetParam(info.Param);
            var track = new Track { Name = "Scoped tasks" };
            track.TaskClips.Add(new TaskClipData { Name = "Observe", TaskType = LocalAlias, Parameter = info.Param, StartTime = 1, EndTime = 1 });
            track.TaskClips.Add(new TaskClipData
            {
                Name = "Apply", TaskType = typeof(TaskApplyEffects).FullName, Parameter = apply, StartTime = 2, EndTime = 2
            });
            model.RegisterTimelineAbility(Timeline, new XParamTimeline(Timeline, "Local", 8, false, new List<Track> { track }));
            const int timelineAbility = 16;
            model.RegisterAbility(timelineAbility, new AbilityComponentConfig[]
            {
                new MCConfAbilityLogic { AbilityLogicType = typeof(ALTimeline).FullName, Param = new XParamALTimelineID(Timeline) }
            });
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, timelineAbility), actor);
            host.TaskObservation = null;
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, timelineAbility), actor);
            for (var i = 0; i < 4; i++) Advance(host);
            Assert.That(host.TaskObservation, Is.EqualTo(text ? "text:owner" : "number:6"));
            Assert.That(ReadAttribute(host, actor, Health), Is.EqualTo(InitialHealth - (text ? 7f : 8f)));
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<MCCue>());
            using var cues = query.ToEntityArray(Unity.Collections.Allocator.Temp);
            var activated = cues.Select(entity => manager.GetComponentObject<MCCue>(entity).cue)
                .Where(item => item is TextCueProbe or NumberCueProbe).ToArray();
            Assert.That(activated, Is.Not.Empty);
            foreach (var running in activated)
            {
                if (text) Assert.That(((TextCueProbe)running).Observed, Is.EqualTo("owner"));
                else Assert.That(((NumberCueProbe)running).Observed, Is.EqualTo(6f));
            }
        }

        /// <summary>使用文本参数的即时技能。</summary>
        public sealed class TextAbilityProbe : AbilityLogicBase<XParamString>
        {
            internal string Observed;
            /// <summary>绑定所属架构。</summary>
            public TextAbilityProbe(Entity ability, IArchitecture host) : base(ability, host) { }
            /// <summary>记录实际输入。</summary>
            public override void ActivateAbility(GlobalTimer timer) => Observed = GetParam().Value;
            /// <summary>取消不修改记录。</summary>
            public override void CancelAbility(GlobalTimer timer) { }
            /// <summary>结束不修改记录。</summary>
            public override void EndAbility(GlobalTimer timer) { }
            /// <summary>此探针不执行逐帧逻辑。</summary>
            public override void AbilityTick(GlobalTimer timer) { }
        }

        /// <summary>记录文本 Cue 参数。</summary>
        public sealed class TextCueProbe : GameplayCueBase<XParamString>
        {
            internal string Observed;
            /// <summary>仅在真实播放时记录文本。</summary>
            public override void OnActivate(float time) => Observed = Parameter.Value;
        }

        /// <summary>记录数值 Cue 参数。</summary>
        public sealed class NumberCueProbe : GameplayCueBase<XParamFloat>
        {
            internal float Observed;
            /// <summary>仅在真实播放时记录数值。</summary>
            public override void OnActivate(float time) => Observed = Parameter.Value;
        }

        /// <summary>使用文本参数计算修饰值。</summary>
        public sealed class TextMmcProbe : ModMagnitudeCalculationBase<XParamString>
        {
            /// <summary>通过文本长度区分宿主选择。</summary>
            public override float CalculateMagnitude(MmcContext context, float magnitude) => magnitude + Parameter.Value.Length;
        }

        /// <summary>使用数值参数计算修饰值。</summary>
        public sealed class NumberMmcProbe : ModMagnitudeCalculationBase<XParamFloat>
        {
            /// <summary>通过数值偏移区分宿主选择。</summary>
            public override float CalculateMagnitude(MmcContext context, float magnitude) => magnitude + Parameter.Value;
        }

        /// <summary>仅文本输入正确时命中自身。</summary>
        public sealed class TextCatcherProbe : TargetCatcherBase<XParamString>
        {
            /// <summary>检查捕获器实际收到的文本和拥有者。</summary>
            protected override void CatchTargetsNonAlloc(Entity mainTarget, List<Entity> results)
            {
                if (Parameter.Value == "owner" && Owner == mainTarget) results.Add(mainTarget);
            }
        }

        /// <summary>仅数值输入正确时命中自身。</summary>
        public sealed class NumberCatcherProbe : TargetCatcherBase<XParamFloat>
        {
            /// <summary>检查捕获器实际收到的数值和拥有者。</summary>
            protected override void CatchTargetsNonAlloc(Entity mainTarget, List<Entity> results)
            {
                if (Parameter.Value == 6f && Owner == mainTarget) results.Add(mainTarget);
            }
        }

        /// <summary>在时间轴触发时记录文本参数。</summary>
        public sealed class TextTaskProbe : AbilityTaskBase<XParamString>
        {
            /// <summary>绑定所属技能。</summary>
            public TextTaskProbe(AbilityLogicBase logic) : base(logic) { }
            /// <summary>只写入所在架构的观测槽。</summary>
            protected override void OnBegin(int startFrame) => ((Host)Logic.Architecture).TaskObservation = "text:" + Parameter.Value;
        }

        /// <summary>在时间轴触发时记录数值参数。</summary>
        public sealed class NumberTaskProbe : AbilityTaskBase<XParamFloat>
        {
            /// <summary>绑定所属技能。</summary>
            public NumberTaskProbe(AbilityLogicBase logic) : base(logic) { }
            /// <summary>只写入所在架构的观测槽。</summary>
            protected override void OnBegin(int startFrame) => ((Host)Logic.Architecture).TaskObservation = "number:" + Parameter.Value;
        }
    }
}
