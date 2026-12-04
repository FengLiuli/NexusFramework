using NexusFramework;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NexusFramework.GAS.Services;
using NUnit.Framework;
using Unity.Entities;

namespace NexusFramework.GAS.Tests.Smoke
{
    [TestFixture]
    public class GASSmokeTests
    {
        private TestArchitecture _arch;

        [SetUp]
        public void SetUp()
        {
            _arch = new TestArchitecture();
            _arch.Initialize();
            _arch.GetService<ICarrierService>().RegisterType("TestUnit");
        }

        [TearDown]
        public void TearDown()
        {
            _arch?.Dispose();
            _arch = null;
        }

        // ── 架构初始化 ──────────────────────────────

        [Test]
        public void Architecture_Initializes_WithoutError()
        {
            Assert.That(_arch, Is.Not.Null);
            Assert.That(_arch.State, Is.EqualTo(ArchitectureState.Initialized));
        }

        [Test]
        public void ArchitectureType_Is_GAS()
        {
            Assert.That(_arch.ArchitectureType, Is.EqualTo("GAS"));
        }

        // ── ECS World ───────────────────────────────

        [Test]
        public void World_IsCreated_AfterInit()
        {
            var ws = _arch.GetService<WorldService>();
            Assert.That(ws.IsInitialized, Is.True);
            Assert.That(ws.ExWorld.IsCreated, Is.True);
        }

        // ── 服务可访问性 ────────────────────────────

        [Test]
        public void All_Services_Are_Accessible()
        {
            Assert.That(_arch.GetService<WorldService>(), Is.Not.Null);
            Assert.That(_arch.GetService<ITagService>(), Is.Not.Null);
            Assert.That(_arch.GetService<EffectService>(), Is.Not.Null);
            Assert.That(_arch.GetService<AbilityService>(), Is.Not.Null);
            Assert.That(_arch.GetService<CueService>(), Is.Not.Null);
            Assert.That(_arch.GetService<EventBridgeService>(), Is.Not.Null);
            Assert.That(_arch.GetService<TimerService>(), Is.Not.Null);
        }

        [Test]
        public void EntityMapModel_Is_Accessible()
        {
            Assert.That(_arch.GetModel<GASEntityMapModel>(), Is.Not.Null);
        }

        // ── Carrier 与 Entity 绑定 ───────────────────

        [Test]
        public void CreateCarrier_Creates_And_Maps_Entity()
        {
            var carrierId = _arch.CreateGASCarrier("TestUnit");
            var model = _arch.GetModel<GASEntityMapModel>();
            var em = _arch.GetService<WorldService>().EntityManager;

            Assert.That(carrierId > 0, Is.True);
            Assert.That(model.ContainsCarrier(carrierId), Is.True);

            var entity = model.GetGASEntity(carrierId);
            Assert.That(entity, Is.Not.EqualTo(Entity.Null));
            Assert.That(em.Exists(entity), Is.True);
        }

        [Test]
        public void CreateCarrier_Adds_Required_GAS_Buffers()
        {
            var carrierId = _arch.CreateGASCarrier("TestUnit");
            var entity = _arch.GetModel<GASEntityMapModel>().GetGASEntity(carrierId);
            var em = _arch.GetService<WorldService>().EntityManager;

            Assert.That(em.HasBuffer<BEAttrSet>(entity), Is.True);
            Assert.That(em.HasBuffer<BGameplayEffect>(entity), Is.True);
            Assert.That(em.HasBuffer<BAbility>(entity), Is.True);
            Assert.That(em.HasBuffer<BFixedTag>(entity), Is.True);
            Assert.That(em.HasBuffer<BTemporaryTag>(entity), Is.True);
            Assert.That(em.HasComponent<CAscBasicData>(entity), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreateCarrier_Invalid_Type_Does_Not_Create_Entity(bool useAscConfig)
        {
            const int ascId = 91;
            if (useAscConfig)
                _arch.GetModel<ConfigModel>().RegisterAscConfig(ascId, new AscConfigData { Level = 1 });

            var carriers = _arch.GetService<ICarrierService>();
            var model = _arch.GetModel<GASEntityMapModel>();
            var em = _arch.GetService<WorldService>().EntityManager;
            var entityCount = em.UniversalQuery.CalculateEntityCount();
            var carrierCount = carriers.TotalCarrierCount;

            var carrierId = useAscConfig
                ? _arch.CreateGASCarrier(string.Empty, ascId)
                : _arch.CreateGASCarrier(string.Empty);

            Assert.That(carrierId, Is.Zero);
            Assert.That(carriers.TotalCarrierCount, Is.EqualTo(carrierCount));
            Assert.That(model.ContainsCarrier(0), Is.False);
            Assert.That(em.UniversalQuery.CalculateEntityCount(), Is.EqualTo(entityCount));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GenericDestroy_Rejects_Bound_Carrier_And_Allows_Unbound_Carrier(bool useBatch)
        {
            var carriers = _arch.GetService<ICarrierService>();
            var model = _arch.GetModel<GASEntityMapModel>();
            var em = _arch.GetService<WorldService>().EntityManager;
            var boundCarrier = _arch.CreateGASCarrier("TestUnit");
            var entity = model.GetGASEntity(boundCarrier);
            var unboundCarrier = carriers.CreateCarrier("TestUnit");
            Assert.That(carriers.IsCarrierValid(unboundCarrier), Is.True);

            if (useBatch)
            {
                var result = carriers.Submit(new[]
                {
                    CarrierOperation.DestroyCarrier(boundCarrier),
                    CarrierOperation.DestroyCarrier(unboundCarrier)
                });
                Assert.That(result.State, Is.EqualTo(CarrierBatchState.Executed));
                Assert.That(result.Results[0].Success, Is.False);
                Assert.That(result.Results[1].Success, Is.True);
            }
            else
            {
                Assert.That(carriers.DestroyCarrier(boundCarrier), Is.False);
                Assert.That(carriers.DestroyCarrier(unboundCarrier), Is.True);
            }

            Assert.That(carriers.IsCarrierValid(boundCarrier), Is.True);
            Assert.That(carriers.IsCarrierValid(unboundCarrier), Is.False);
            Assert.That(model.GetGASEntity(boundCarrier), Is.EqualTo(entity));
            Assert.That(em.Exists(entity), Is.True);

            _arch.DestroyGASCarrier(boundCarrier);

            Assert.That(carriers.IsCarrierValid(boundCarrier), Is.False);
            Assert.That(model.ContainsCarrier(boundCarrier), Is.False);
            Assert.That(em.Exists(entity), Is.False);
        }

        [Test]
        public void CreateCarrier_From_Config_Can_Activate_Ability_And_Destroy_Asc()
        {
            const int ascId = 91;
            const int attrSetId = 1;
            const int attrCode = 1;
            const int abilityCode = 1;
            const int tagCode = 11;
            var config = _arch.GetModel<ConfigModel>();
            config.RegisterAscConfig(ascId, new AscConfigData
            {
                Level = 3,
                Tags = new[] { tagCode },
                AttrSetIds = new[] { attrSetId },
                AbilityIds = new[] { abilityCode }
            });
            config.RegisterAttrSetDef(attrSetId, new AttrSetDef
            {
                AttrSetCode = attrSetId,
                Attributes = new[] { new AttrInitDef { Code = attrCode, InitValue = 25f } }
            });

            var carrierId = _arch.CreateGASCarrier("TestUnit", ascId);
            var model = _arch.GetModel<GASEntityMapModel>();
            var entity = model.GetGASEntity(carrierId);
            var world = _arch.GetService<WorldService>();
            var em = world.EntityManager;
            try
            {
                Assert.That(em.GetComponentData<CAscBasicData>(entity).Level, Is.EqualTo(3));
                Assert.That(em.GetBuffer<BFixedTag>(entity)[0].tag, Is.EqualTo(tagCode));
                Assert.That(em.GetBuffer<BEAttrSet>(entity)[0].Attributes[0].CurrentValue, Is.EqualTo(25f));

                var abilities = _arch.GetService<AbilityService>();
                Assert.That(abilities.TryActivate(carrierId, abilityCode), Is.True);
                // 直接运行能力组，不依赖固定步进计时或其它玩法系统。
                world.ExWorld.GetExistingSystemManaged<SGAbility>().Update();
                Assert.That(abilities.IsActive(carrierId, abilityCode), Is.True);
            }
            finally
            {
                _arch.DestroyGASCarrier(carrierId);
            }

            Assert.That(_arch.GetService<ICarrierService>().IsCarrierValid(carrierId), Is.False);
            Assert.That(model.ContainsCarrier(carrierId), Is.False);
            Assert.That(em.Exists(entity), Is.False);
        }

        [Test]
        public void DestroyCarrier_CleansUp_Entity_And_Map()
        {
            var carrierId = _arch.CreateGASCarrier("TestUnit");
            var model = _arch.GetModel<GASEntityMapModel>();
            var entity = model.GetGASEntity(carrierId);
            var em = _arch.GetService<WorldService>().EntityManager;

            _arch.DestroyGASCarrier(carrierId);

            Assert.That(model.ContainsCarrier(carrierId), Is.False);
            Assert.That(em.Exists(entity), Is.False);
        }

        // ── 生命周期 ─────────────────────────────────

        [Test]
        public void Dispose_ShutsDown_World()
        {
            var ws = _arch.GetService<WorldService>();
            _arch.CreateGASCarrier("TestUnit");

            _arch.Dispose();
            _arch = null;

            Assert.That(ws.IsInitialized, Is.False);
        }

        [Test]
        public void Multiple_Carriers_Dont_Conflict()
        {
            var c1 = _arch.CreateGASCarrier("TestUnit");
            var c2 = _arch.CreateGASCarrier("TestUnit");
            var model = _arch.GetModel<GASEntityMapModel>();

            Assert.That(model.GetGASEntity(c1), Is.Not.EqualTo(Entity.Null));
            Assert.That(model.GetGASEntity(c2), Is.Not.EqualTo(Entity.Null));
            Assert.That(model.GetGASEntity(c1), Is.Not.EqualTo(model.GetGASEntity(c2)));
        }
    }
}
