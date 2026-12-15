using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using Unity.Entities;

namespace NexusFramework.GAS.Tests.Runtime
{
    /// <summary>验证生产角色与技能装配的原子性，以及跨帧配置快照的边界。</summary>
    public sealed partial class ProductionGASRegressionTests
    {
        private const int MissingConfigId = 999;
        private const int ProbeAbility = 15;

        /// <summary>非法定义及缺失引用必须在创建根前拒绝；已有非战斗根也不能被部分启用。</summary>
        [TestCase("unknown")]
        [TestCase("invalidLevel")]
        [TestCase("missingSet")]
        [TestCase("missingAbility")]
        [TestCase("missingTag")]
        [TestCase("duplicateSet")]
        public void InvalidAscLeavesNoCarrierAndDoesNotEnableExistingRoot(string fault)
        {
            using var host = new Host(30f, useTimeline: false);
            var survivor = CreateActor(host);
            var carriers = (ECSCarrierService)host.GetService<ICarrierService>();
            var plain = RequireQueued(carriers.Submit(new[] { CarrierOperation.CreateCarrier(ActorType) }));
            Advance(host);
            var actor = plain.Results.Single().CarrierId;
            AssertSucceeded(plain, actor);
            Assert.That(carriers.TryGetStoredEntity(actor, out var root), Is.True);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var before = carriers.TotalCarrierCount;
            var model = host.GetModel<ConfigModel>();
            var asc = new AscConfigData
            {
                Level = 3, AttrSetIds = new[] { Stats }, AbilityIds = new[] { FirstAbility }, Tags = new[] { Shared }
            };
            switch (fault)
            {
                case "invalidLevel": asc.Level = 0; break;
                case "missingSet": asc.AttrSetIds = new[] { Stats, MissingConfigId }; break;
                case "missingAbility": asc.AbilityIds = new[] { FirstAbility, MissingConfigId }; break;
                case "missingTag": asc.Tags = new[] { Shared, MissingConfigId }; break;
                case "duplicateSet": asc.AttrSetIds = new[] { Stats, Stats }; break;
            }
            if (fault != "unknown") model.RegisterAscConfig(MissingConfigId, asc);
            Assert.That(host.RequestCreateGASCarrier(ActorType, MissingConfigId).State, Is.EqualTo(CarrierBatchState.Rejected));
            Assert.That(host.RequestEnableGASCarrier(actor, MissingConfigId).State, Is.EqualTo(CarrierBatchState.Rejected));
            Advance(host);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(before));
            Assert.That(carriers.TryGetStoredEntity(actor, out var after) && after == root, Is.True);
            Assert.That(manager.HasComponent<CAscBasicData>(root), Is.False);
            Assert.That(manager.HasBuffer<BAbility>(root), Is.False);
            Assert.That(host.TryGetGASLevel(actor, out _), Is.False);
            Assert.That(host.TryGetAttribute(actor, Stats, Mana, out _), Is.False);
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, SharedTag), Is.False);
            Assert.That(ReadAttribute(host, survivor, Mana), Is.EqualTo(30f));
        }

        /// <summary>未配置的零号是默认一级根，显式零号则按表中等级与初始属性装配。</summary>
        [Test]
        public void ZeroAscUsesFallbackOnlyWhenItIsNotConfigured()
        {
            using var host = new Host(30f, useTimeline: false);
            _ = CreateActor(host);
            var fallback = SpawnActor(host, ascId: 0);
            Assert.That(host.TryGetAttribute(fallback, Stats, Mana, out _), Is.False);
            host.GetModel<ConfigModel>().RegisterAscConfig(0, new AscConfigData { Level = 3, AttrSetIds = new[] { Stats } });
            var request = RequireQueued(host.RequestCreateGASCarrier(ActorType));
            Advance(host);
            var actor = request.Results.First().CarrierId;
            AssertSucceeded(request, actor);
            Assert.That(host.TryGetGASLevel(actor, out var level) && level == 3, Is.True);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(30f));
            Assert.That(host.TryGetGASLevel(fallback, out level) && level == 1, Is.True);
        }

        /// <summary>对初始技能与单独授予执行相同预检；任何可预知的无效逻辑均不能产生孤儿实体。</summary>
        [TestCase("unregistered")]
        [TestCase("wrongBase")]
        [TestCase("missingParam")]
        [TestCase("wrongParam")]
        [TestCase("badConstructor")]
        [TestCase("missingTimeline")]
        [TestCase("duplicate")]
        public void InvalidLogicIsRejectedBeforeCreatingOrGranting(string fault)
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            var events = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(events.Add);
            var key = "test.gas.invalid." + fault;
            var type = fault switch
            {
                "wrongBase" => typeof(string),
                "badConstructor" => typeof(WrongConstructorLogic),
                "missingTimeline" => typeof(ALTimeline),
                _ => typeof(ImmediateCostLogic)
            };
            if (fault == "wrongBase")
                Assert.Throws<ArgumentException>(() => host.BattleTypes.Abilities.Register(key, type, typeof(XParamNone)));
            else if (fault != "unregistered")
                host.BattleTypes.Abilities.Register(key, type, fault switch
                {
                    "badConstructor" => typeof(XParamFloat),
                    "missingTimeline" => typeof(XParamALTimelineID),
                    _ => typeof(XParamNone)
                });
            var logic = new MCConfAbilityLogic
            {
                AbilityLogicType = key,
                Param = fault switch
                {
                    "missingParam" => null,
                    "wrongParam" => new XParamFloat(2f),
                    "badConstructor" => new XParamFloat(2f),
                    "missingTimeline" => new XParamALTimelineID(MissingConfigId),
                    _ => new XParamNone()
                }
            };
            var model = host.GetModel<ConfigModel>();
            model.RegisterAbility(ProbeAbility, fault == "duplicate"
                ? new AbilityComponentConfig[] { logic, logic } : new AbilityComponentConfig[] { logic });
            model.RegisterAscConfig(MissingConfigId, new AscConfigData { Level = 1, AbilityIds = new[] { FirstAbility, ProbeAbility } });
            var before = ReadAssemblyCounts(host, actor);
            Assert.That(host.RequestCreateGASCarrier(ActorType, MissingConfigId).State, Is.EqualTo(CarrierBatchState.Rejected));
            Assert.That(host.RequestGrantAbility(actor, ProbeAbility).State, Is.EqualTo(CarrierBatchState.Rejected));
            var activate = RequireQueued(host.RequestActivateAbility(actor, ProbeAbility));
            Advance(host);
            Assert.That(activate.Results.Single().Status, Is.EqualTo(CarrierOperationStatus.ValidationFailed));
            Assert.That(ReadAssemblyCounts(host, actor), Is.EqualTo(before));
            Assert.That(events, Is.Empty);
        }

        /// <summary>自定义逻辑在构造或注入时抛异常；技能、临时关联和已分配的费用与冷却原型都必须回收。</summary>
        [TestCase("grant", false)]
        [TestCase("grant", true)]
        [TestCase("create", false)]
        [TestCase("create", true)]
        [TestCase("effect", false)]
        [TestCase("effect", true)]
        public void ThrowingAbilityDoesNotLeavePartialState(string entry, bool throwInConstructor)
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            var events = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(events.Add);
            var type = throwInConstructor ? typeof(ThrowingConstructorLogic) : typeof(ParameterProbeLogic);
            AbilityLogicFactory.Register(type.FullName, type);
            var model = host.GetModel<ConfigModel>();
            var definition = new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = ProbeAbility, Level = 1 },
                new ConfAbilityCost { CostComponentConfigs = Subtract(Mana, 5f) },
                new ConfAbilityCooldown { Cooldown = 5, CooldownComponentConfigs = new GameplayEffectComponentConfig[]
                {
                    new ConfDuration { duration = 5, timeUnit = TimeUnit.Frame },
                    new ConfEffectGrantedTags { tags = new[] { CooldownTagCode } }
                } },
                new ConfAbilityActivationOwnedTags { tags = new[] { Shared } },
                new MCConfAbilityLogic { AbilityLogicType = type.FullName, Param = new XParamFloat(-1f) }
            };
            model.RegisterAbility(ProbeAbility, definition);
            model.RegisterAscConfig(MissingConfigId, new AscConfigData { Level = 1, AbilityIds = new[] { FirstAbility, ProbeAbility } });
            var before = ReadAssemblyCounts(host, actor);
            if (entry == "effect")
            {
                model.RegisterEffect(DamageEffect, new GameplayEffectComponentConfig[]
                {
                    new ConfDuration { duration = 3, timeUnit = TimeUnit.Frame },
                    new MCConfGrantedAbility { GrantedAbilities = new[] { new GrantedAbility
                    {
                        AbilityConfig = new NexusFramework.GAS.ECS.AbilityConfig(definition), Level = 2,
                        ActivationPolicy = GrantedAbilityActivationPolicy.WhenAdded,
                        RemovePolicy = GrantedAbilityRemovePolicy.SyncWithEffect
                    } } }
                });
                AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, actor, actor), actor);
                Advance(host);
                Assert.That(ReadAssemblyCounts(host, actor).Abilities, Is.EqualTo(before.Abilities));
                for (var i = 0; i < 5; i++) Advance(host);
            }
            else
            {
                var request = RequireQueued(entry == "grant" ? host.RequestGrantAbility(actor, ProbeAbility)
                    : host.RequestCreateGASCarrier(ActorType, MissingConfigId));
                Advance(host);
                Assert.That(request.Results.Last().Status, Is.EqualTo(CarrierOperationStatus.ValidationFailed));
                if (entry == "create")
                {
                    // 构造回调抛错发生在创建操作成功后。验证前一项的普通根未被部分启用，随后显式回收。
                    var created = request.Results.First();
                    Assert.That(created.Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
                    Assert.That(host.TryGetGASLevel(created.CarrierId, out _), Is.False);
                    var carriers = (ECSCarrierService)host.GetService<ICarrierService>();
                    Assert.That(carriers.TotalCarrierCount, Is.EqualTo(before.Carriers + 1));
                    Assert.That(carriers.TryGetStoredEntity(created.CarrierId, out var root), Is.True);
                    var manager = host.GetService<IAbilityWorldService>().EntityManager;
                    Assert.That(manager.HasComponent<CAscBasicData>(root), Is.False);
                    Assert.That(manager.HasBuffer<BAbility>(root), Is.False);
                    Assert.That(ReadAssemblyCounts(host, actor).Abilities, Is.EqualTo(before.Abilities));
                    AssertSucceededAfterAdvance(host, host.RequestDestroyGASCarrier(created.CarrierId), created.CarrierId);
                }
            }
            var activate = RequireQueued(host.RequestActivateAbility(actor, ProbeAbility));
            Advance(host);
            Assert.That(activate.Results.Single().Status, Is.EqualTo(CarrierOperationStatus.ValidationFailed));
            Assert.That(ReadAssemblyCounts(host, actor), Is.EqualTo(before));
            Assert.That(events, Is.Empty);
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, SharedTag), Is.False);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(30f));
        }

        /// <summary>没有声明逻辑的纯数据技能仍能激活；逻辑组件损坏则不能产生激活副作用。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DataOnlyAbilityIsDistinctFromMissingManagedLogic(bool broken)
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            var events = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(events.Add);
            host.GetModel<ConfigModel>().RegisterAbility(ProbeAbility, new AbilityComponentConfig[]
            {
                new ConfAbilityActivationOwnedTags { tags = new[] { Shared } }
            });
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(actor, ProbeAbility), actor);
            var entity = FindGrantedAbility(host, actor, ProbeAbility);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            Assert.That(manager.HasComponent<MCAbilityLogic>(entity), Is.False);
            if (broken) manager.AddComponentObject(entity, new MCAbilityLogic());
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, ProbeAbility), actor);
            Assert.That(manager.HasComponent<CAbilityActive>(entity), Is.EqualTo(!broken));
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, SharedTag), Is.EqualTo(!broken));
            Assert.That(events, Has.Count.EqualTo(broken ? 0 : 1));
        }

        /// <summary>入队后修改原始嵌套 MMC 和修饰器数组不影响首条命令，显式替换则供下一条命令使用。</summary>
        [Test]
        public void EffectCommandFreezesNestedMmcButNextSubmissionUsesReplacement()
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            var model = host.GetModel<ConfigModel>();
            var scale = new MmcParaFloatScale(2f, -1f);
            var effect = Subtract(Mana, 4f);
            var settings = ((MCConfModifiers)effect[0]).modifierSettings;
            settings[0].MMC = new NexusFramework.GAS.ECS.MMCConfig { MmcType = typeof(MMCScalableFloat), MmcParameter = scale };
            model.RegisterEffect(DamageEffect, effect);
            var first = RequireQueued(host.RequestApplyEffect(DamageEffect, actor, actor));
            scale.SetK(3f);
            settings[0].Magnitude = 5f;
            model.RegisterEffect(DamageEffect, Subtract(Mana, 2f));
            host.EndFrame(FixedStep);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(30f));
            Assert.That(host.TryBeginFrame(), Is.True);
            AssertSucceeded(first, actor);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(23f));
            AssertSucceededAfterAdvance(host, host.RequestApplyEffect(DamageEffect, actor, actor), actor);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(21f));
        }

        /// <summary>单独授予和初始授予都要冻结嵌套费用；第二次提交读取显式替换后的技能定义。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void QueuedGrantAndCreateUseOriginalNestedCost(bool create)
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            var model = host.GetModel<ConfigModel>();
            var cost = Subtract(Mana, 7f);
            var logic = new MCConfAbilityLogic { AbilityLogicType = typeof(ImmediateCostLogic).FullName, Param = new XParamNone() };
            model.RegisterAbility(ProbeAbility, new AbilityComponentConfig[] { logic, new ConfAbilityCost { CostComponentConfigs = cost } });
            model.RegisterAscConfig(MissingConfigId, new AscConfigData { Level = 2, AttrSetIds = new[] { Stats }, AbilityIds = new[] { ProbeAbility } });
            var first = RequireQueued(create ? host.RequestCreateGASCarrier(ActorType, MissingConfigId)
                : host.RequestGrantAbility(actor, ProbeAbility));
            ((MCConfModifiers)cost[0]).modifierSettings[0].Magnitude = 19f;
            model.RegisterAbility(ProbeAbility, new AbilityComponentConfig[]
            {
                logic, new ConfAbilityCost { CostComponentConfigs = Subtract(Mana, 3f) }
            });
            Advance(host);
            actor = first.Results.First().CarrierId;
            AssertSucceeded(first, actor);
            var second = SpawnActor(host);
            AssertSucceededAfterAdvance(host, host.RequestGrantAbility(second, ProbeAbility), second);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(actor, ProbeAbility), actor);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(second, ProbeAbility), second);
            Assert.That(ReadAttribute(host, actor, Mana), Is.EqualTo(23f));
            Assert.That(ReadAttribute(host, second, Mana), Is.EqualTo(27f));
        }

        /// <summary>技能激活输入在入队时冻结；不匹配或注入异常不得激活，后续合法输入仍可用。</summary>
        [Test]
        public void AbilityInputSnapshotAndInjectionFailuresAreIsolated()
        {
            using var host = new Host(30f, useTimeline: false);
            var actor = CreateActor(host);
            var model = host.GetModel<ConfigModel>();
            var key = typeof(ParameterProbeLogic).FullName;
            AbilityLogicFactory.Register(key, typeof(ParameterProbeLogic));
            var initial = new XParamFloat(4f);
            model.RegisterAbility(ProbeAbility, new AbilityComponentConfig[] { new MCConfAbilityLogic { AbilityLogicType = key, Param = initial } });
            var grant = RequireQueued(host.RequestGrantAbility(actor, ProbeAbility));
            initial.SetValue(18f);
            Advance(host);
            AssertSucceeded(grant, actor);
            var events = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(events.Add);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            var entity = FindGrantedAbility(host, actor, ProbeAbility);
            var instance = (ParameterProbeLogic)manager.GetComponentObject<MCAbilityLogic>(entity).logic;
            Assert.That(instance.GetParam().Value, Is.EqualTo(4f));
            foreach (var invalid in new XParam[] { new XParamNone(), new XParamFloat(-1f) })
            {
                var receipt = RequireQueued(host.RequestActivateAbility(actor, ProbeAbility, invalid));
                Advance(host);
                Assert.That(receipt.Results.Single().Status, Is.EqualTo(CarrierOperationStatus.ValidationFailed));
                Assert.That(manager.HasComponent<CAbilityActive>(entity), Is.False);
                Assert.That(events, Is.Empty);
            }
            var input = new XParamFloat(6f);
            var valid = RequireQueued(host.RequestActivateAbility(actor, ProbeAbility, input));
            input.SetValue(20f);
            Advance(host);
            AssertSucceeded(valid, actor);
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(instance.Observed, Is.EqualTo(6f));
        }

        /// <summary>已授予的时间轴持有原效果；触发前替换定义只影响之后的新授予。</summary>
        [Test]
        public void TimelineCapturesEffectsAndProtectsStartupDefinitions()
        {
            using var host = new Host(30f, useTimeline: true);
            var original = CreateActor(host);
            var model = host.GetModel<ConfigModel>();
            var timeline = model.GetTimelineAbilityParam(Timeline);
            timeline.Tracks[0].TaskClips.Clear();
            Assert.That(model.GetTimelineAbilityParam(Timeline).Tracks[0].TaskClips, Is.Not.Empty);
            var set = model.GetAttrSetDef(Stats).Value;
            set.Attributes[0].InitValue = 1f;
            Assert.That(model.GetAttrSetDef(Stats).Value.Attributes[0].InitValue, Is.EqualTo(30f));
            Assert.Throws<InvalidOperationException>(() => model.RegisterAttrSetDef(Stats, set));
            Assert.Throws<InvalidOperationException>(() => model.RegisterTagHierarchy(default));
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(original, FirstAbility), original);
            var replacement = Subtract(Health, 3f);
            model.RegisterEffect(DamageEffect, replacement);
            ((MCConfModifiers)replacement[0]).modifierSettings[0].Magnitude = 23f;
            ((MCConfModifiers)model.GetGameplayEffectConfig(DamageEffect)[0]).modifierSettings[0].Magnitude = 29f;
            var later = SpawnActor(host);
            AssertSucceededAfterAdvance(host, host.RequestActivateAbility(later, FirstAbility), later);
            for (var i = 0; i <= TaskFrame; i++) Advance(host);
            Assert.That(ReadAttribute(host, original, Health), Is.EqualTo(InitialHealth - Damage));
            Assert.That(ReadAttribute(host, later, Health), Is.EqualTo(InitialHealth - 3f));
            Assert.That(ReadAttribute(host, original, Mana), Is.EqualTo(30f - Cost));
            Assert.That(ReadAttribute(host, later, Mana), Is.EqualTo(30f - Cost));
        }

        /// <summary>统计载体、已链接技能及全 World 的技能、费用和冷却原型，识别局部构造泄漏。</summary>
        private static (int Carriers, int Links, int Abilities, int Modifiers, int Durations) ReadAssemblyCounts(Host host, int actor)
        {
            var carriers = (ECSCarrierService)host.GetService<ICarrierService>();
            Assert.That(carriers.TryGetStoredEntity(actor, out var root), Is.True);
            var manager = host.GetService<IAbilityWorldService>().EntityManager;
            using var abilities = manager.CreateEntityQuery(ComponentType.ReadOnly<CAbilityBaseInfo>());
            using var modifiers = manager.CreateEntityQuery(ComponentType.ReadOnly<MCModifiers>());
            using var durations = manager.CreateEntityQuery(ComponentType.ReadOnly<CDuration>());
            return (carriers.TotalCarrierCount, manager.GetBuffer<BAbility>(root, isReadOnly: true).Length,
                abilities.CalculateEntityCount(), modifiers.CalculateEntityCount(), durations.CalculateEntityCount());
        }

        /// <summary>读取实际激活参数，并在负数输入时模拟注入失败。</summary>
        public class ParameterProbeLogic : AbilityLogicBase<XParamFloat>
        {
            internal float Observed;

            /// <summary>绑定技能和拥有它的架构。</summary>
            public ParameterProbeLogic(Entity ability, IArchitecture architecture) : base(ability, architecture) { }

            /// <summary>在负值写入前显式抛错，避免测试探针自身修改状态。</summary>
            public override void SetParam(XParam value)
            {
                if (value is XParamFloat input && input.Value < 0f) throw new InvalidOperationException("Probe rejected input.");
                base.SetParam(value);
            }

            /// <summary>记录本次激活时读取到的值。</summary>
            public override void ActivateAbility(GlobalTimer timer) => Observed = GetParam().Value;
            /// <summary>不在取消时修改观测值。</summary>
            public override void CancelAbility(GlobalTimer timer) { }
            /// <summary>不在结束时修改观测值。</summary>
            public override void EndAbility(GlobalTimer timer) { }
            /// <summary>不在固定步里引入额外效果。</summary>
            public override void AbilityTick(GlobalTimer timer) { }
        }

        /// <summary>模拟构造函数签名正确但抛出异常的项目逻辑。</summary>
        public sealed class ThrowingConstructorLogic : ParameterProbeLogic
        {
            /// <summary>在基类完成初始化后故意抛出异常。</summary>
            public ThrowingConstructorLogic(Entity ability, IArchitecture architecture) : base(ability, architecture) =>
                throw new InvalidOperationException("Probe construction failed.");
        }

        /// <summary>模拟只有非标准构造函数的项目逻辑。</summary>
        public sealed class WrongConstructorLogic : ParameterProbeLogic
        {
            /// <summary>额外要求一个参数，禁止工厂按标准签名调用。</summary>
            public WrongConstructorLogic(Entity ability, IArchitecture architecture, int extra) : base(ability, architecture) { }
        }
    }
}
