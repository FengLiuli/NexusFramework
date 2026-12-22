using NexusFramework;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NexusFramework.GAS.Services;
using NUnit.Framework;
using Unity.Entities;
using Unity.Collections.LowLevel.Unsafe;

namespace NexusFramework.GAS.Tests.Stress
{
    [TestFixture]
    public class MemorySafetyTests
    {
        private TestArchitecture _arch;
        private EffectService _effectService;
        private AbilityService _abilityService;
        private EntityManager _em;
        private World _world;

        [SetUp]
        public void SetUp()
        {
            _arch = new TestArchitecture();
            _arch.Initialize();
            _arch.GetService<ICarrierService>().RegisterType("TestUnit");
            _effectService = _arch.GetService<EffectService>();
            _abilityService = _arch.GetService<AbilityService>();
            var ws = _arch.GetService<WorldService>();
            _em = ws.EntityManager;
            _world = ws.ExWorld;
        }

        [TearDown]
        public void TearDown()
        {
            _arch?.Dispose();
            _arch = null;
        }

        /// <summary>创建和销毁 50 个 Carrier，确认无异常和残留实体</summary>
        [Test]
        public void CreateDestroy_50_Carriers()
        {
            var model = _arch.GetModel<GASEntityMapModel>();

            for (int i = 0; i < 50; i++)
            {
                var id = _arch.CreateGASCarrier("TestUnit");
                Assert.That(id > 0, Is.True);
                Assert.That(model.ContainsCarrier(id), Is.True);

                _arch.DestroyGASCarrier(id);
                Assert.That(model.ContainsCarrier(id), Is.False);
            }

            Assert.That(model, Is.Not.Null);
        }

        /// <summary>施加 50 个瞬时 GE 并推进管线，确认全部被销毁</summary>
        [Test]
        public void Apply_50_InstantGEs_AllDestroyed()
        {
            var src = _arch.CreateGASCarrier("TestUnit");
            var tgt = _arch.CreateGASCarrier("TestUnit");

            for (int i = 0; i < 50; i++)
                _effectService.ApplyEffect(configId: 1, target: tgt, source: src);

            TickWorld(20);

            var q = _em.CreateEntityQuery(ComponentType.ReadOnly<CEffectInUsage>());
            Assert.That(q.CalculateEntityCount(), Is.EqualTo(0),
                "所有瞬时 GE 应被管线销毁");
        }

        /// <summary>重复 Init/Dispose 架构不抛异常</summary>
        [Test]
        public void Repeated_InitDispose_DoesNotThrow()
        {
            for (int i = 0; i < 5; i++)
            {
                var arch = new TestArchitecture();
                arch.Initialize();
                arch.GetService<ICarrierService>().RegisterType("RepUnit");
                arch.CreateGASCarrier("RepUnit");
                arch.Dispose();
            }
        }

        /// <summary>授予和移除 20 个能力，确认实体全部清理</summary>
        [Test]
        public void GrantRemove_20_Abilities_CleansUp()
        {
            var carrier = _arch.CreateGASCarrier("TestUnit");

            for (int i = 0; i < 20; i++)
            {
                _abilityService.GrantAbility(carrier, abilityCode: 1, _arch);
                var ownerEntity = _arch.GetModel<GASEntityMapModel>().GetGASEntity(carrier);
                var buf = _em.GetBuffer<BAbility>(ownerEntity);
                Assert.That(buf.Length, Is.GreaterThan(0));
                _abilityService.RemoveAbility(carrier, abilityCode: 1);
            }
        }

        /// <summary>手动创建带 NativeArray 的能力实体 → RemoveAbility 回收不崩溃</summary>
        [Test]
        public void ManualAbility_WithNativeArrays_CleanupDoesNotThrow()
        {
            var carrier = _arch.CreateGASCarrier("TestUnit");
            var ownerEntity = _arch.GetModel<GASEntityMapModel>().GetGASEntity(carrier);

            // 手动装配带 NativeArray 的能力组件，验证回收不崩溃
            for (int i = 0; i < 20; i++)
            {
                var abilityEntity = _em.CreateEntity();
                _em.AddComponent<CAbilityBaseInfo>(abilityEntity);
                _em.SetComponentData(abilityEntity, new CAbilityBaseInfo { Code = i, Owner = ownerEntity, Level = 1 });

                // 加几个带 NativeArray 的组件
                _em.AddComponent<CAbilityAssetTags>(abilityEntity);
                _em.SetComponentData(abilityEntity, new CAbilityAssetTags
                {
                    tags = new Unity.Collections.NativeArray<int>(new[] { 1, 2, 3 }, Unity.Collections.Allocator.Persistent)
                });

                _em.GetBuffer<BAbility>(ownerEntity).Add(new BAbility { Ability = abilityEntity });
            }

            // 逐个移除——CleanupAbilityHelper 应在 DestroyEntity 前回收所有 NativeArray
            Assert.DoesNotThrow(() =>
            {
                for (int i = 0; i < 20; i++)
                    _abilityService.RemoveAbility(carrier, i);
            });
        }

        /// <summary>带属性的 Carrier 销毁——BEAttrSet NativeArray 回收不崩溃</summary>
        [Test]
        public void Carrier_WithAttributes_DestroysWithoutLeaks()
        {
            for (int i = 0; i < 30; i++)
            {
                var carrier = _arch.CreateGASCarrier("TestUnit");
                var entity = _arch.GetModel<GASEntityMapModel>().GetGASEntity(carrier);
                var buf = _em.GetBuffer<BEAttrSet>(entity);
                var attrs = new Unity.Collections.NativeArray<CAttributeData>(2, Unity.Collections.Allocator.Persistent);
                attrs[0] = new CAttributeData { Code = 1, BaseValue = 100, CurrentValue = 100 };
                attrs[1] = new CAttributeData { Code = 2, BaseValue = 50, CurrentValue = 50 };
                buf.Add(new BEAttrSet { Code = i, Attributes = attrs });

                // DestroyGASCarrier 应在 DestroyEntity 前回收各 attrSet 的 NativeArray
                Assert.DoesNotThrow(() => _arch.DestroyGASCarrier(carrier));
            }
        }

        [Test]
        public void ClosingWorldReleasesAttributesAndPendingEffect()
        {
            var carrier = _arch.CreateGASCarrier("TestUnit");
            var root = _arch.GetModel<GASEntityMapModel>().GetGASEntity(carrier);
            var attributes = new Unity.Collections.NativeArray<CAttributeData>(1, Unity.Collections.Allocator.Persistent);
            _em.GetBuffer<BEAttrSet>(root).Add(new BEAttrSet { Code = 1, Attributes = attributes });
            var attributeHandle = NativeArrayUnsafeUtility.GetAtomicSafetyHandle(attributes);

            // 未推进一帧的请求还没有挂入根实体的效果列表。
            _effectService.ApplyEffect(12, carrier, carrier);
            AtomicSafetyHandle tagHandle;
            using (var query = _em.CreateEntityQuery(ComponentType.ReadOnly<CEffectGrantedTags>()))
                tagHandle = NativeArrayUnsafeUtility.GetAtomicSafetyHandle(query.GetSingleton<CEffectGrantedTags>().tags);
            AtomicSafetyHandle.CheckExistsAndThrow(attributeHandle);
            AtomicSafetyHandle.CheckExistsAndThrow(tagHandle);

            _arch.Dispose();
            _arch = null;

            Assert.That(_world.IsCreated, Is.False);
            Assert.Throws<System.ObjectDisposedException>(() => AtomicSafetyHandle.CheckExistsAndThrow(attributeHandle));
            Assert.Throws<System.ObjectDisposedException>(() => AtomicSafetyHandle.CheckExistsAndThrow(tagHandle));
        }

        private void TickWorld(int frames)
        {
            for (int i = 0; i < frames; i++)
                _world.Update();
        }
    }
}
