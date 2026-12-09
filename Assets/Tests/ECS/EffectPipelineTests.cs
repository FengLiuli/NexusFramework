using System.Collections.Generic;
using NexusFramework;
using Unity.Collections;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NexusFramework.GAS.Services;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace NexusFramework.GAS.Tests.ECS
{
    [TestFixture]
    public class EffectPipelineTests
    {
        private TestArchitecture _arch;
        private EffectService _effectService;
        private EntityManager _em;
        private World _world;
        private int _expirationTarget;

        [SetUp]
        public void SetUp()
        {
            _arch = new TestArchitecture();
            _arch.Initialize();
            _arch.GetService<ICarrierService>().RegisterType("TestUnit");
            _effectService = _arch.GetService<EffectService>();
            var ws = _arch.GetService<WorldService>();
            _em = ws.EntityManager;
            _world = ws.ExWorld;
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (_expirationTarget != 0)
                    _arch.DestroyGASCarrier(_expirationTarget);
            }
            finally
            {
                _expirationTarget = 0;
                _arch?.Dispose();
                _arch = null;
            }
        }

        // ═══════════════════════════════════════════
        // Test 1: 瞬时 GE 创建——component 验证
        // ═══════════════════════════════════════════

        [Test]
        public void InstantGE_IsCreated_With_WipTags()
        {
            var src = _arch.CreateGASCarrier("TestUnit");
            var tgt = _arch.CreateGASCarrier("TestUnit");
            _effectService.ApplyEffect(configId: 1, target: tgt, source: src);

            var q = _em.CreateEntityQuery(
                ComponentType.ReadOnly<CEffectInUsage>(),
                ComponentType.ReadOnly<WipInstantiateEffect>(),
                ComponentType.ReadOnly<MCModifiers>());
            var list = q.ToEntityArray(Allocator.Temp);
            Assert.That(list.Length, Is.EqualTo(1), "应有一 GE 实体");
            list.Dispose();
            q.Dispose();
        }

        // ═══════════════════════════════════════════
        // Test 2: 瞬时 GE 完整生命周期
        // ═══════════════════════════════════════════

        [Test]
        public void InstantGE_RunsToDestruction()
        {
            var src = _arch.CreateGASCarrier("TestUnit");
            var tgt = _arch.CreateGASCarrier("TestUnit");
            _effectService.ApplyEffect(configId: 1, target: tgt, source: src);

            var q = _em.CreateEntityQuery(ComponentType.ReadOnly<WipInstantiateEffect>());
            var list = q.ToEntityArray(Allocator.Temp);
            Assume.That(list.Length, Is.EqualTo(1));
            var ge = list[0];
            list.Dispose();
            q.Dispose();

            // 多帧推进
            for (int f = 0; f < 5; f++)
            {
                _world.Update();
                Debug.Log($"[Pipeline Frame {f}] WipInst={_em.HasComponent<WipInstantiateEffect>(ge)} WipApply={_em.HasComponent<WipApplyEffect>(ge)} Destroy={_em.HasComponent<CEffectDestroy>(ge)} Exists={_em.Exists(ge)}");
            }

            Assert.That(_em.Exists(ge), Is.False, "瞬时 GE 应最终被销毁");
        }

        // ═══════════════════════════════════════════
        // Test 3: 持续 GE 施加 → 属性 +10
        // ═══════════════════════════════════════════

        [Test]
        public void DurationalEffect_Updates_Attribute()
        {
            var src = _arch.CreateGASCarrier("TestUnit");
            var tgt = _arch.CreateGASCarrier("TestUnit");
            var tgtEntity = _arch.GetModel<GASEntityMapModel>().GetGASEntity(tgt);
            SetupAttribute(tgtEntity, attrSetCode: 1, attrCode: 1, baseValue: 100f);

            _effectService.ApplyEffect(configId: 2, target: tgt, source: src);
            TickWorld(10);

            Assert.That(GetAttrValue(tgtEntity, 1, 1),
                Is.EqualTo(110f).Within(0.01f), "BaseValue(100) + Add(10) = 110");
        }

        // ═══════════════════════════════════════════
        // Test 4: 移除 GE → 属性重算回落
        // ═══════════════════════════════════════════

        [Test]
        public void RemoveEffect_Recalculates_Attribute()
        {
            var src = _arch.CreateGASCarrier("TestUnit");
            var tgt = _arch.CreateGASCarrier("TestUnit");
            var tgtEntity = _arch.GetModel<GASEntityMapModel>().GetGASEntity(tgt);
            SetupAttribute(tgtEntity, attrSetCode: 1, attrCode: 1, baseValue: 100f);

            _effectService.ApplyEffect(configId: 2, target: tgt, source: src);
            TickWorld(10);
            Assert.That(GetAttrValue(tgtEntity, 1, 1), Is.EqualTo(110f).Within(0.01f));

            // 销毁所有 GE → 标记属性 Dirty → 重算
            DestroyAllEffects(tgtEntity);
            MarkAttrDirty(tgtEntity, 1, 1);
            _em.AddComponent<CAttributeIsDirty>(tgtEntity);
            TickWorld(10);

            Assert.That(GetAttrValue(tgtEntity, 1, 1),
                Is.EqualTo(100f).Within(0.01f), "GE 移除后应回落至 BaseValue=100");
        }
        [TestCase(TimeUnit.Frame)]
        [TestCase(TimeUnit.Turn)]
        public void NaturalExpirationRemovesEffectTagAndModifierAndPublishesChanges(TimeUnit unit)
        {
            const int effectCode = 101;
            const int duration = 12;
            const string tagKey = "State.Burning";
            var tags = _arch.GetService<ITagService>();
            var attributes = _arch.GetService<AttributeService>();
            var timer = _arch.GetService<TimerService>();
            _arch.GetModel<ConfigModel>().RegisterEffect(effectCode, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = duration, timeUnit = unit },
                new TestModConfig(attrSetCode: 1, attrCode: 1, magnitude: 10f),
                new TestGrantedTagConfig(new[] { tags.InternTag(tagKey) })
            });
            var source = _arch.CreateGASCarrier("TestUnit");
            var target = _expirationTarget = _arch.CreateGASCarrier("TestUnit");
            var entity = _arch.GetModel<GASEntityMapModel>().GetGASEntity(target);
            SetupAttribute(entity, attrSetCode: 1, attrCode: 1, baseValue: 100f);
            var removals = new List<Entity>();
            var changes = new List<(Entity Target, int Set, int Attribute, float Before, float After)>();
            _arch.RegisterEvent<GERemovedEvent>(evt => removals.Add(evt.Target));
            _arch.RegisterEvent<AttributeChangedEvent>(evt =>
                changes.Add((evt.Target, evt.AttrSetCode, evt.AttrCode, evt.OldValue, evt.NewValue)));

            _effectService.ApplyEffect(effectCode, target, source);
            TickWorld(3);
            var effects = _em.GetBuffer<BGameplayEffect>(entity);
            Assert.That(effects.Length, Is.EqualTo(1));
            var effect = effects[0].GameplayEffect;
            var activeTime = _em.GetComponentData<CDuration>(effect).activeTime;
            Assert.That(attributes.GetCurrentValue(target, 1, 1), Is.EqualTo(110f));
            Assert.That(tags.HasTag(target, tagKey), Is.True);

            if (unit == TimeUnit.Turn)
            {
                TickWorld(duration + 2);
                Assert.That(timer.CurrentTurn, Is.Zero);
                Assert.That(_em.Exists(effect), Is.True);
                Assert.That(removals, Is.Empty);
                timer.SetTurn(activeTime + duration - 1);
                TickWorld(1);
            }
            else
            {
                var framesUntilLastActive = activeTime + duration - 1 - timer.CurrentFrame;
                Assert.That(framesUntilLastActive, Is.Positive);
                TickWorld(framesUntilLastActive);
            }

            Assert.That(_em.GetComponentData<CDuration>(effect).active, Is.True);
            Assert.That(attributes.GetCurrentValue(target, 1, 1), Is.EqualTo(110f));
            Assert.That(tags.HasTag(target, tagKey), Is.True);
            Assert.That(removals, Is.Empty);
            Assert.That(changes, Is.EqualTo(new[] { (entity, 1, 1, 100f, 110f) }));

            if (unit == TimeUnit.Turn)
                timer.NextTurn();
            TickWorld(1);
            Assert.That(_em.HasComponent<WipRemoveEffect>(effect), Is.True);

            TickWorld(3);
            Assert.That(_em.Exists(effect), Is.False);
            Assert.That(_em.GetBuffer<BGameplayEffect>(entity).Length, Is.Zero);
            Assert.That(attributes.GetCurrentValue(target, 1, 1), Is.EqualTo(100f));
            Assert.That(tags.HasTag(target, tagKey), Is.False);
            Assert.That(removals, Is.EqualTo(new[] { entity }));
            Assert.That(changes, Is.EqualTo(new[] { (entity, 1, 1, 100f, 110f), (entity, 1, 1, 110f, 100f) }));
        }

        [Test]
        public void DestroyingSourceReclaimsActiveEffectAndPendingRequestOnSurvivingTarget()
        {
            const int code = 102;
            const string tag = "State.Burning";
            var tags = _arch.GetService<ITagService>();
            _arch.GetModel<ConfigModel>().RegisterEffect(code, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 50, timeUnit = TimeUnit.Frame },
                new TestModConfig(attrSetCode: 1, attrCode: 1, magnitude: 10f),
                new TestGrantedTagConfig(new[] { tags.InternTag(tag) })
            });
            var source = _arch.CreateGASCarrier("TestUnit");
            var target = _expirationTarget = _arch.CreateGASCarrier("TestUnit");
            var map = _arch.GetModel<GASEntityMapModel>();
            var sourceEntity = map.GetGASEntity(source);
            var targetEntity = map.GetGASEntity(target);
            SetupAttribute(targetEntity, 1, 1, 100f);
            _effectService.ApplyEffect(code, target, source);
            TickWorld(3);
            var active = _em.GetBuffer<BGameplayEffect>(targetEntity)[0].GameplayEffect;
            Assert.That(_em.GetComponentData<CDuration>(active).active, Is.True);
            Assert.That(tags.HasTag(target, tag), Is.True);
            Assert.That(GetAttrValue(targetEntity, 1, 1), Is.EqualTo(110f));

            _effectService.ApplyEffect(1, target, source);
            using var pendingQuery = _em.CreateEntityQuery(ComponentType.ReadOnly<WipInstantiateEffect>());
            var pending = pendingQuery.GetSingletonEntity();
            _arch.DestroyGASCarrier(source);

            Assert.That(_em.Exists(sourceEntity), Is.False);
            Assert.That(_em.Exists(active), Is.False);
            Assert.That(_em.Exists(pending), Is.False);
            Assert.That(map.ContainsCarrier(source), Is.False);
            Assert.That(_em.Exists(targetEntity), Is.True);
            Assert.That(_em.GetBuffer<BGameplayEffect>(targetEntity).Length, Is.Zero);
            Assert.That(tags.HasTag(target, tag), Is.False);
            Assert.That(GetAttrValue(targetEntity, 1, 1), Is.EqualTo(100f));
            TickWorld(3);
            Assert.That(GetAttrValue(targetEntity, 1, 1), Is.EqualTo(100f));
        }

        [Test]
        public void PeriodicEffectCreatesIndependentInstancesAndReclaimsItsPrototype()
        {
            const int code = 103;
            _arch.GetModel<ConfigModel>().RegisterEffect(code, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 0, timeUnit = TimeUnit.Frame },
                new ConfPeriod
                {
                    Period = 2,
                    GameplayEffectSettings = new[]
                    {
                        new GameplayEffectComponentConfig[]
                        {
                            new ConfAssetTags { tags = new[] { 11 } },
                            new TestModConfig(attrSetCode: 1, attrCode: 1, magnitude: 10f)
                        }
                    }
                }
            });
            var source = _arch.CreateGASCarrier("TestUnit");
            var target = _expirationTarget = _arch.CreateGASCarrier("TestUnit");
            var root = _arch.GetModel<GASEntityMapModel>().GetGASEntity(target);
            SetupAttribute(root, 1, 1, 100f);
            _effectService.ApplyEffect(code, target, source);

            TickWorld(3);
            var effect = _em.GetBuffer<BGameplayEffect>(root)[0].GameplayEffect;
            var prototype = _em.GetComponentData<CPeriod>(effect).GameplayEffects[0];
            TickWorld(8);
            Assert.That(GetAttrValue(root, 1, 1), Is.GreaterThanOrEqualTo(120f));
            Assert.That(_em.GetComponentData<CEffectAssetTags>(prototype).tags[0], Is.EqualTo(11));

            _arch.DestroyGASCarrier(source);
            Assert.That(_em.Exists(effect), Is.False);
            Assert.That(_em.Exists(prototype), Is.False);
            Assert.That(_em.Exists(root), Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RemovingEffectReleasesOnlyItsSynchronizedGrantedAbility(bool destroySource)
        {
            const int effectCode = 104;
            const int abilityCode = 105;
            var config = new AbilityConfig(new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = abilityCode, Level = 1 },
                new TestAbilityLogicConfig()
            });
            _arch.GetModel<ConfigModel>().RegisterEffect(effectCode, new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = destroySource ? 50 : 5, timeUnit = TimeUnit.Frame },
                new MCConfGrantedAbility
                {
                    GrantedAbilities = new[]
                    {
                        new GrantedAbility { AbilityConfig = config, Level = 2, RemovePolicy = GrantedAbilityRemovePolicy.SyncWithEffect },
                        new GrantedAbility { AbilityConfig = config, Level = 1, RemovePolicy = GrantedAbilityRemovePolicy.None }
                    }
                }
            });
            var source = _arch.CreateGASCarrier("TestUnit");
            var target = _expirationTarget = _arch.CreateGASCarrier("TestUnit");
            var root = _arch.GetModel<GASEntityMapModel>().GetGASEntity(target);
            _effectService.ApplyEffect(effectCode, target, source);
            TickWorld(3);
            var effect = _em.GetBuffer<BGameplayEffect>(root)[0].GameplayEffect;
            var abilities = _em.GetBuffer<BAbility>(root);
            Assert.That(abilities.Length, Is.EqualTo(2));
            var linked = abilities[0].Ability;
            var retained = abilities[1].Ability;
            Assert.That(_em.GetComponentData<CGrantedByEffect>(linked).SourceEffect, Is.EqualTo(effect));
            Assert.That(_em.GetComponentData<CAbilityBaseInfo>(linked).Level, Is.EqualTo(2));

            if (destroySource) _arch.DestroyGASCarrier(source);
            else TickWorld(8);

            Assert.That(_em.Exists(effect), Is.False);
            Assert.That(_em.Exists(linked), Is.False);
            Assert.That(_em.Exists(retained), Is.True);
            Assert.That(_em.HasComponent<CGrantedByEffect>(retained), Is.False);
            Assert.That(_em.GetBuffer<BAbility>(root).Length, Is.EqualTo(1));
        }

        // ── 辅助 ────────────────────────────────────

        private void TickWorld(int frames)
        {
            for (int i = 0; i < frames; i++)
                _world.Update();
        }

        private void SetupAttribute(Entity e, int attrSetCode, int attrCode, float baseValue)
        {
            var buf = _em.GetBuffer<BEAttrSet>(e);
            var attrs = new NativeArray<CAttributeData>(1, Allocator.Persistent);
            attrs[0] = new CAttributeData { Code = attrCode, BaseValue = baseValue, CurrentValue = baseValue };
            buf.Add(new BEAttrSet { Code = attrSetCode, Attributes = attrs });
        }

        private float GetAttrValue(Entity e, int attrSetCode, int attrCode)
        {
            var buf = _em.GetBuffer<BEAttrSet>(e);
            for (int i = 0; i < buf.Length; i++)
                if (buf[i].Code == attrSetCode)
                    for (int j = 0; j < buf[i].Attributes.Length; j++)
                        if (buf[i].Attributes[j].Code == attrCode)
                            return buf[i].Attributes[j].CurrentValue;
            return 0f;
        }

        private void DestroyAllEffects(Entity target)
        {
            if (!_em.HasBuffer<BGameplayEffect>(target)) return;
            var buf = _em.GetBuffer<BGameplayEffect>(target);
            var list = new System.Collections.Generic.List<Entity>();
            for (int i = 0; i < buf.Length; i++)
                if (_em.Exists(buf[i].GameplayEffect) && !_em.HasComponent<CEffectDestroy>(buf[i].GameplayEffect))
                    list.Add(buf[i].GameplayEffect);
            foreach (var ge in list)
                if (_em.Exists(ge))
                    _em.AddComponent<CEffectDestroy>(ge);
        }

        private void MarkAttrDirty(Entity e, int attrSetCode, int attrCode)
        {
            var buf = _em.GetBuffer<BEAttrSet>(e);
            for (int i = 0; i < buf.Length; i++)
            {
                if (buf[i].Code != attrSetCode) continue;
                var set = buf[i];
                var attrs = set.Attributes;
                for (int j = 0; j < attrs.Length; j++)
                {
                    if (attrs[j].Code == attrCode)
                    {
                        var d = attrs[j]; d.Dirty = true; attrs[j] = d;
                        set.Attributes = attrs; buf[i] = set;
                        return;
                    }
                }
            }
        }
    }
}
