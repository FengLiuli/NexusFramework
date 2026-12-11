using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NexusFramework.Core.Tests
{
    /// <summary>
    ///     最小 Architecture，供 ArchitectureFactory 的 ID 分配 / 回收测试使用。
    ///     同时暴露 (byte) 构造器以支持工厂的 Activator 创建。
    /// </summary>
    internal class FactoryTestArchitecture : Architecture
    {
        public FactoryTestArchitecture() : base() { }
        public FactoryTestArchitecture(byte id) : base(id) { }

        public override string ArchitectureType => "FactoryTest";

        protected override void RegisterComponents() => RegisterCoreDefaults();
    }

    /// <summary>
    ///     ArchitectureFactory 的架构ID分配器契约：自动分配、固定ID、回收与复用、
    ///     碰撞拒绝、显式保留、池耗尽。
    ///     架构ID为 byte（上限256），与 Carrier 实例 id 无关。
    /// </summary>
    [TestFixture]
    public class ArchitectureFactoryIdTests
    {
        [SetUp]
        public void SetUp()
        {
            ArchitectureFactory.Reset();
            ArchitectureFactory.RegisterArchitecture<FactoryTestArchitecture>("FactoryTest");
        }

        [TearDown]
        public void TearDown()
        {
            ArchitectureFactory.Reset();
        }

        [Test]
        public void AutoAssign_StartsFromOne_AndIncrements()
        {
            var a = ArchitectureFactory.CreateArchitecture("FactoryTest");
            var b = ArchitectureFactory.CreateArchitecture("FactoryTest");

            Assert.That(a.ArchitectureId, Is.EqualTo((byte)1), "自动分配应从1开始（0保留给常驻框架）");
            Assert.That(b.ArchitectureId, Is.EqualTo((byte)2));
        }

        [Test]
        public void ExplicitId_Occupies_ThenAutoSkipsIt()
        {
            var fixedArch = ArchitectureFactory.CreateArchitecture("FactoryTest", 0);
            Assert.That(fixedArch.ArchitectureId, Is.EqualTo((byte)0));

            var auto = ArchitectureFactory.CreateArchitecture("FactoryTest");
            Assert.That(auto.ArchitectureId, Is.EqualTo((byte)1));
        }

        [Test]
        public void Create_DuplicateId_Rejected_AndKeepsOriginal()
        {
            var first = ArchitectureFactory.CreateArchitecture("FactoryTest", 0);

            LogAssert.Expect(LogType.Error, new Regex(@"架构ID 0 已被占用"));
            var second = ArchitectureFactory.CreateArchitecture("FactoryTest", 0);

            Assert.That(second, Is.Null, "重复ID应被拒绝");
            Assert.That(ArchitectureFactory.GetArchitecture(0), Is.SameAs(first), "原实例应保留");
        }

        [Test]
        public void Destroy_ReleasesId_AndNextAllocationReusesIt()
        {
            var a = ArchitectureFactory.CreateArchitecture("FactoryTest"); // 1
            var b = ArchitectureFactory.CreateArchitecture("FactoryTest"); // 2

            Assert.That(ArchitectureFactory.DestroyArchitecture(a.ArchitectureId), Is.True);
            Assert.That(ArchitectureFactory.IsIdOccupied(a.ArchitectureId), Is.False, "销毁后ID应归还");

            var c = ArchitectureFactory.CreateArchitecture("FactoryTest");
            Assert.That(c.ArchitectureId, Is.EqualTo(a.ArchitectureId), "应复用被释放的最小ID");
            Assert.That(ArchitectureFactory.GetArchitecture(b.ArchitectureId), Is.SameAs(b));
        }

        [Test]
        public void ReserveId_Occupies_AndReleaseFrees()
        {
            ArchitectureFactory.ReserveId(1);

            Assert.That(ArchitectureFactory.IsIdOccupied(1), Is.True);
            Assert.That(ArchitectureFactory.TryAllocateId(out var first), Is.True);
            Assert.That(first, Is.EqualTo((byte)2), "被保留的ID不参与分配");

            ArchitectureFactory.ReleaseId(1);
            Assert.That(ArchitectureFactory.TryAllocateId(out var second), Is.True);
            Assert.That(second, Is.EqualTo((byte)1), "释放后该ID重新可用");
        }

        [Test]
        public void ReserveId_Duplicate_LogsWarning()
        {
            ArchitectureFactory.ReserveId(3);

            LogAssert.Expect(LogType.Warning, new Regex(@"架构ID 3 被重复保留"));
            ArchitectureFactory.ReserveId(3);
        }

        [Test]
        public void IdPool_ExhaustsAt255_ThenRejects()
        {
            // 自动分配可用 1..255 共 255 个槽位。
            for (var i = 0; i < 255; i++)
                Assert.That(ArchitectureFactory.CreateArchitecture("FactoryTest"), Is.Not.Null, $"第{i + 1}次分配应成功");

            LogAssert.Expect(LogType.Error, new Regex(@"池已耗尽"));
            Assert.That(ArchitectureFactory.TryAllocateId(out _), Is.False, "池耗尽后应拒绝分配");
        }

        [Test]
        public void Reset_ClearsIdAllocation()
        {
            var a = ArchitectureFactory.CreateArchitecture("FactoryTest"); // 1
            Assert.That(ArchitectureFactory.IsIdOccupied(a.ArchitectureId), Is.True);

            ArchitectureFactory.Reset();

            Assert.That(ArchitectureFactory.IsIdOccupied(1), Is.False, "Reset 应清空ID占用");
        }
    }

    /// <summary>
    ///     每个架构持有独立的 IdRegistry：同为 "Test" 的类型在各自架构内都从 1 起编号，
    ///     互不共享载体命名空间。
    /// </summary>
    [TestFixture]
    public class ArchitectureCarrierNamespaceTests
    {
        [SetUp]
        public void SetUp()
        {
            ArchitectureFactory.Reset();
            ArchitectureFactory.RegisterArchitecture<FactoryTestArchitecture>("FactoryTest");
        }

        [TearDown]
        public void TearDown()
        {
            ArchitectureFactory.Reset();
        }

        [Test]
        public void Carrier_UsesRuntimeId_FromManagerAllocator()
        {
            var arch = ArchitectureFactory.CreateArchitecture("FactoryTest", 7);
            var manager = arch.GetService<ICarrierService>();
            manager.RegisterType("Test");

            var carrier = manager.CreateCarrier("Test");

            Assert.That(carrier > 0, Is.True);
            Assert.That(carrier, Is.EqualTo(1));
            Assert.That(manager.IsCarrierValid(carrier), Is.True);
        }

        [Test]
        public void TwoArchitectures_AllocateIndependently()
        {
            var a = ArchitectureFactory.CreateArchitecture("FactoryTest", 3);
            var b = ArchitectureFactory.CreateArchitecture("FactoryTest", 4);

            var managerA = a.GetService<ICarrierService>();
            var managerB = b.GetService<ICarrierService>();
            managerA.RegisterType("Test");
            managerB.RegisterType("Test");

            var carrierA = managerA.CreateCarrier("Test");
            var carrierB = managerB.CreateCarrier("Test");

            Assert.That(carrierA > 0, Is.True);
            Assert.That(carrierB > 0, Is.True);
            Assert.That(managerA.TotalCarrierCount, Is.EqualTo(1));
            Assert.That(managerB.TotalCarrierCount, Is.EqualTo(1));
        }

        [Test]
        public void Restart_OldCarrierIdsAreInvalid()
        {
            var a = ArchitectureFactory.CreateArchitecture("FactoryTest", 5);
            var managerA = a.GetService<ICarrierService>();
            managerA.RegisterType("Test");
            var oldId = managerA.CreateCarrier("Test");
            Assert.That(oldId, Is.EqualTo(1));

            ArchitectureFactory.DestroyArchitecture(a.ArchitectureId);

            var b = ArchitectureFactory.CreateArchitecture("FactoryTest", 5);
            var managerB = b.GetService<ICarrierService>();
            managerB.RegisterType("Test");

            Assert.That(managerA.IsCarrierValid(oldId), Is.False, "架构关闭后旧 id 必须失效");
            Assert.That(managerB.IsCarrierValid(oldId), Is.False, "新架构不得沿用旧 id");
            Assert.That(managerB.CreateCarrier("Test"), Is.EqualTo(1), "新架构从 1 重新发号");
        }
    }

    [TestFixture]
    public class ArchitectureCompositionTests
    {
        private const string FactoryType = "CompositionTest";

        [SetUp]
        public void SetUp()
        {
            ArchitectureFactory.Reset();
            ArchitectureFactory.RegisterArchitecture<TestArchitecture>(FactoryType);
        }

        [TearDown]
        public void TearDown() => ArchitectureFactory.Reset();

        [Test]
        public void CoreDefaults_AreNotInstalledImplicitly()
        {
            var service = new TestService();
            using var architecture = new TestArchitecture
            {
                InstallCoreDefaults = false,
                Assemble = a =>
                {
                    Assert.That(a.GetService<ICarrierService>(), Is.Null);
                    Assert.That(a.GetService<ITagService>(), Is.Null);
                    Assert.That(a.GetService<IIDService>(), Is.Null);
                    a.RegisterService(service);
                }
            };

            var error = Assert.Throws<InvalidOperationException>(architecture.Initialize);

            Assert.That(error.Message, Does.Contain(nameof(ICarrierService))
                .Or.Contain(nameof(ITagService)).Or.Contain(nameof(IIDService)));
            Assert.That(service.InitCount, Is.Zero);
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.InitializationFailed));
        }

        [TestCase(typeof(ICarrierService))]
        [TestCase(typeof(ITagService))]
        [TestCase(typeof(IIDService))]
        public void EachCoreContract_IsRequiredBeforeInitialization(Type missingContract)
        {
            var component = new TestService();
            using var architecture = new TestArchitecture
            {
                InstallCoreDefaults = false,
                Assemble = a =>
                {
                    if (missingContract != typeof(ICarrierService))
                        a.RegisterService<ICarrierService>(new BaseCarrierService());
                    if (missingContract != typeof(ITagService))
                        a.RegisterService<ITagService>(new BaseTagService());
                    if (missingContract != typeof(IIDService))
                        a.RegisterService<IIDService>(new IDService());
                    a.RegisterService(component);
                },
                Start = () => Assert.Fail("Architecture OnInit must not run for invalid composition.")
            };

            var error = Assert.Throws<InvalidOperationException>(architecture.Initialize);
            Assert.That(error.Message, Does.Contain(missingContract.FullName));
            Assert.That(component.InitCount, Is.Zero);
        }

        [TestCase(typeof(IIDModel), typeof(IDService))]
        [TestCase(typeof(ICarrierModel), typeof(BaseCarrierService))]
        [TestCase(typeof(ITagModel), typeof(BaseTagService))]
        [TestCase(typeof(IMMCUtility), typeof(BaseCarrierService))]
        public void MissingBackingComponent_FailsBeforeInitialization(Type missingContract, Type dependent)
        {
            var probe = new TestService();
            using var architecture = new TestArchitecture
            {
                InstallCoreDefaults = false,
                Assemble = a =>
                {
                    RegisterBackingComponents(a, missingContract);
                    a.RegisterService<IIDService>(new IDService());
                    a.RegisterService<ICarrierService>(new BaseCarrierService());
                    a.RegisterService<ITagService>(new BaseTagService());
                    a.RegisterService(probe);
                }
            };

            var error = Assert.Throws<InvalidOperationException>(architecture.Initialize);

            Assert.That(error.Message, Does.Contain(missingContract.FullName).And.Contain(dependent.FullName));
            Assert.That(probe.InitCount, Is.Zero);
        }

        [Test]
        public void AlternateIdService_DoesNotRequireDefaultIdModel()
        {
            var selected = new TestIdService();
            using var architecture = new TestArchitecture
            {
                InstallCoreDefaults = false,
                Assemble = a =>
                {
                    RegisterBackingComponents(a, typeof(IIDModel));
                    a.RegisterService<IIDService>(selected);
                    a.RegisterService<ICarrierService>(new BaseCarrierService());
                    a.RegisterService<ITagService>(new BaseTagService());
                }
            };

            architecture.Initialize();

            Assert.That(architecture.GetService<IIDService>(), Is.SameAs(selected));
            Assert.That(architecture.GetModel<IIDModel>(), Is.Null);
            Assert.That(selected.Initialized, Is.True);
            Assert.That(selected.Reservations.IsReserved("carrier.instance/app:future"), Is.True);
            Assert.That(selected.Reservations.IsReserved("core.tag"), Is.True);
            Assert.That(selected.Reservations.IsReserved("gas.tag"), Is.False);
        }

        [TestCase(typeof(IDService), typeof(IIDService))]
        [TestCase(typeof(BaseCarrierService), typeof(ICarrierService))]
        [TestCase(typeof(BaseTagService), typeof(ITagService))]
        public void AdditionalDefaultService_CannotAttachToTheSameModel(Type additional, Type selectedContract)
        {
            using var architecture = new TestArchitecture
            {
                Assemble = a =>
                {
                    if (additional == typeof(IDService)) a.RegisterService(new IDService());
                    if (additional == typeof(BaseCarrierService)) a.RegisterService(new BaseCarrierService());
                    if (additional == typeof(BaseTagService)) a.RegisterService(new BaseTagService());
                }
            };

            var error = Assert.Throws<InvalidOperationException>(architecture.Initialize);

            Assert.That(error.Message, Does.Contain(additional.Name));
            Assert.That(error.Message, Does.Contain(additional == typeof(IDService) ? selectedContract.Name : "overlaps"));
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.InitializationFailed));
        }

        [Test]
        public void PreviouslyStandaloneIdService_RetainsAllocationsAfterComposition()
        {
            var ids = new IDService();
            var initial = ids.Intern("app.items", "app:apple");
            Assert.That(initial, Is.Positive);
            using var architecture = new TestArchitecture
            {
                InstallCoreDefaults = false,
                Assemble = a =>
                {
                    RegisterBackingComponents(a);
                    a.RegisterService<IIDService>(ids);
                    a.RegisterService<ICarrierService>(new BaseCarrierService());
                    a.RegisterService<ITagService>(new BaseTagService());
                }
            };
            architecture.Initialize();

            Assert.That(ids.TryGetId("app.items", "app:apple", out var result), Is.True);
            Assert.That(result, Is.EqualTo(initial));
            Assert.That(ids.Allocate("app.items"), Is.Not.EqualTo(initial));
            architecture.Shutdown();
            Assert.That(ids.TryGetId("app.items", "app:apple", out _), Is.False);
            Assert.That(ids.Allocate("app.items"), Is.Zero);
        }

        [TestCase("app.bound", false, "app.bound", false)]
        [TestCase("app.bound/", true, "app.bound/child", false)]
        [TestCase("app.bound/child/", true, "app.bound/", true)]
        public void DomainDeclarationOverlap_FailsBeforeBindingOrInitialization(
            string firstName, bool firstPrefix, string secondName, bool secondPrefix)
        {
            var first = new IdDomainTestOwner(new IdDomainDeclaration(firstName, isPrefix: firstPrefix));
            var second = new IdDomainTestOwner(new IdDomainDeclaration(secondName, isPrefix: secondPrefix));
            using var architecture = new TestArchitecture
            {
                Assemble = a =>
                {
                    a.RegisterService(first);
                    a.RegisterService<IService>(second);
                }
            };

            var error = Assert.Throws<InvalidOperationException>(architecture.Initialize);
            Assert.That(error.Message, Does.Contain(firstName).And.Contain(secondName).And.Contain("overlaps"));
            Assert.That(first.BindCount, Is.Zero);
            Assert.That(second.BindCount, Is.Zero);
            Assert.That(first.Initialized, Is.False);
        }

        [Test]
        public void DomainOwnerRegisteredUnderTwoContracts_BindsOnceAndRevokesOnShutdown()
        {
            const string scope = "app.owners/";
            const string child = scope + "key";
            var owner = new IdDomainTestOwner(new IdDomainDeclaration(scope, isPrefix: true));
            using var architecture = new TestArchitecture
            {
                Assemble = a =>
                {
                    a.RegisterService(owner);
                    a.RegisterService<IService>(owner);
                }
            };
            architecture.Initialize();
            var ids = architecture.GetService<IIDService>();

            Assert.That(owner.BindCount, Is.EqualTo(1));
            Assert.That(ids.Allocate(child), Is.Zero);
            Assert.That(ids.Allocate(child, access: owner.Access), Is.Positive);
            architecture.Shutdown();
            Assert.That(owner.Access.Allows(ids, child), Is.False);
            Assert.That(ids.Allocate(child, access: owner.Access), Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FailedStartup_RevokesDeliveredDomainAccess(bool failDuringBinding)
        {
            const string domain = "app.owned";
            var owner = new IdDomainTestOwner(new IdDomainDeclaration(domain));
            IIDService ids = null;
            var triesBeforeInit = -1;
            using var architecture = new TestArchitecture
            {
                Assemble = a =>
                {
                    ids = a.GetService<IIDService>();
                    a.RegisterService(owner);
                },
                Ready = () => throw new InvalidOperationException("Stop in OnInitialized.")
            };
            owner.OnBind = () =>
            {
                triesBeforeInit = ids.Allocate(domain, access: owner.Access);
                if (failDuringBinding) throw new InvalidOperationException("Stop during domain binding.");
            };

            Assert.Throws<InvalidOperationException>(architecture.Initialize);
            Assert.That(triesBeforeInit, Is.Zero);
            Assert.That(owner.BindCount, Is.EqualTo(1));
            Assert.That(owner.Access.Allows(ids, domain), Is.False);
            Assert.That(ids.Allocate(domain, access: owner.Access), Is.Zero);
            Assert.That(ids.Allocate(domain), Is.Zero);
            Assert.That(ids.IsAlive(domain, 1), Is.False);
        }

        [Test]
        public void DefaultDomainConsumers_RejectAccessFromAnotherIdService()
        {
            var other = new IDService();
            var otherTag = new IdDomainTestOwner(new IdDomainDeclaration("core.tag"));
            var otherCarrier = new IdDomainTestOwner(new IdDomainDeclaration("carrier.instance/", isPrefix: true, shareNewIds: true));
            IdDomainTestOwner.BindStandalone(other, otherTag, otherCarrier);
            var probe = new IdDomainTestOwner(new IdDomainDeclaration("app.probe"));
            var rejectedDuringBinding = false;
            using var architecture = new TestArchitecture
            {
                Assemble = a =>
                {
                    var tag = (IIdDomainConsumer)a.GetService<ITagService>();
                    probe.OnBind = () => rejectedDuringBinding =
                        Assert.Throws<ArgumentException>(() => tag.BindIdDomain(other, otherTag.Access)) != null;
                    a.RegisterService(probe);
                }
            };
            architecture.Initialize();
            Assert.That(rejectedDuringBinding, Is.True);
            var carriers = architecture.GetService<ICarrierService>();
            var first = carriers.CreateCarrier("app:actor");
            Assert.Throws<ArgumentException>(() => ((IIdDomainConsumer)carriers).BindIdDomain(other, otherCarrier.Access));
            Assert.That(first, Is.Positive);
            Assert.That(carriers.CreateCarrier("app:actor"), Is.GreaterThan(first));
            Assert.That(architecture.GetService<ITagService>().InternTag("app.live"), Is.Positive);
            Assert.That(other.IsAlive("core.tag", 1), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AppDomainWriteBeforeIdInit_IsMigratedOrClearedOnRollback(bool failEarly)
        {
            const string domain = "app.early";
            var ids = new IDService();
            var allocated = 0;
            var first = new TestService
            {
                Start = () =>
                {
                    allocated = ids.Intern(domain, "app:key");
                    if (failEarly) throw new InvalidOperationException("Stop before ID Init.");
                }
            };
            using var architecture = new TestArchitecture
            {
                InstallCoreDefaults = false,
                Assemble = a =>
                {
                    a.RegisterService(first);
                    RegisterBackingComponents(a);
                    a.RegisterService<IIDService>(ids);
                    a.RegisterService<ICarrierService>(new BaseCarrierService());
                    a.RegisterService<ITagService>(new BaseTagService());
                }
            };
            if (failEarly)
            {
                Assert.Throws<InvalidOperationException>(architecture.Initialize);
                Assert.That(ids.TryGetId(domain, "app:key", out _), Is.False);
                Assert.That(ids.Intern(domain, "app:key"), Is.Zero);
            }
            else
            {
                architecture.Initialize();
                Assert.That(ids.TryGetId(domain, "app:key", out var mapped), Is.True);
                Assert.That(mapped, Is.EqualTo(allocated));
                Assert.That(ids.Allocate(domain), Is.GreaterThan(allocated));
            }
            Assert.That(allocated, Is.Positive);
        }

        [TestCase("core.tag")]
        [TestCase("carrier.instance/app:stolen")]
        public void ExistingStandaloneDomainOverlapsReservation_RejectsWithoutChangingState(string preclaimed)
        {
            var ids = new IDService();
            var allocated = ids.Intern(preclaimed, "app:claimed");
            Assert.That(allocated, Is.Positive);
            using var architecture = new TestArchitecture
            {
                InstallCoreDefaults = false,
                Assemble = a =>
                {
                    RegisterBackingComponents(a);
                    a.RegisterService<IIDService>(ids);
                    a.RegisterService<ICarrierService>(new BaseCarrierService());
                    a.RegisterService<ITagService>(new BaseTagService());
                }
            };

            var error = Assert.Throws<InvalidOperationException>(architecture.Initialize);
            Assert.That(error.Message, Does.Contain(preclaimed));
            Assert.That(ids.TryGetId(preclaimed, "app:claimed", out var after), Is.True);
            Assert.That(after, Is.EqualTo(allocated));
            Assert.That(ids.Architecture, Is.Null);
        }

        private static void RegisterBackingComponents(TestArchitecture architecture, Type omitted = null)
        {
            if (omitted != typeof(IIDModel)) architecture.RegisterModel<IIDModel>(new IDModel());
            if (omitted != typeof(ICarrierModel)) architecture.RegisterModel<ICarrierModel>(new BaseCarrierModel());
            if (omitted != typeof(ITagModel)) architecture.RegisterModel<ITagModel>(new BaseTagModel());
            if (omitted != typeof(IMMCUtility)) architecture.RegisterUtility<IMMCUtility>(new MMCUtility());
        }

        [Test]
        public void Factory_PublishesAfterInit_BeforeRegisteringInstance()
        {
            var calls = new List<string>();
            var service = new TestService { Start = () => calls.Add("Component.Init") };
            IArchitecture duringAfterInit = null;
            TestService serviceDuringOnInit = null;
            var stateDuringAfterInit = ArchitectureState.NotInitialized;
            byte afterInitId = 0;
            bool occupiedDuringAfterInit = false;
            IArchitecture duplicate = null;
            LogAssert.Expect(LogType.Warning, new Regex(@"架构ID 1 被重复保留"));
            LogAssert.Expect(LogType.Error, new Regex(@"架构ID 1 已被占用"));

            var created = CreateFromFactory(a =>
            {
                a.Assemble = architecture =>
                {
                    calls.Add("RegisterComponents");
                    architecture.RegisterService(service);
                };
                a.Start = () =>
                {
                    serviceDuringOnInit = a.GetService<TestService>();
                    calls.Add("OnInit");
                };
                a.Ready = () => calls.Add("OnInitialized");
                a.RegisterEvent<ArchitectureBeforeInitEvent>(_ => calls.Add("BeforeInit"));
                a.RegisterEvent<ArchitectureAfterInitEvent>(e =>
                {
                    calls.Add("AfterInit");
                    afterInitId = e.ArchitectureId;
                    stateDuringAfterInit = a.State;
                    duringAfterInit = ArchitectureFactory.GetArchitecture(a.ArchitectureId);
                    ArchitectureFactory.ReleaseId(afterInitId);
                    occupiedDuringAfterInit = ArchitectureFactory.IsIdOccupied(afterInitId);
                    ArchitectureFactory.ReserveId(afterInitId);
                    ArchitectureFactory.ReleaseId(afterInitId);
                    duplicate = CreateFromFactory(null, afterInitId);
                });
            });

            Assert.That(calls, Is.EqualTo(new[]
            {
                "BeforeInit", "RegisterComponents", "Component.Init", "OnInit", "OnInitialized", "AfterInit"
            }));
            Assert.That(serviceDuringOnInit, Is.SameAs(service));
            Assert.That(stateDuringAfterInit, Is.EqualTo(ArchitectureState.Initialized));
            Assert.That(duringAfterInit, Is.Null);
            Assert.That(occupiedDuringAfterInit, Is.True);
            Assert.That(duplicate, Is.Null);
            Assert.That(created, Is.Not.Null);
            Assert.That(afterInitId, Is.EqualTo(created.ArchitectureId));
            Assert.That(ArchitectureFactory.GetArchitecture(created.ArchitectureId), Is.SameAs(created));
            Assert.That(created.GetService<ICarrierService>(), Is.Not.Null);
            Assert.That(created.GetService<ITagService>(), Is.Not.Null);
            Assert.That(created.GetService<IIDService>(), Is.Not.Null);
        }

        [Test]
        public void Composition_RejectsDuplicateKeys_AndFreezesBeforeComponentInit()
        {
            var rejected = new TestService();
            var selected = new TestService();
            using var architecture = new TestArchitecture();
            architecture.Assemble = a =>
            {
                a.RegisterService<IPrimaryTestService>(selected);
                Assert.Throws<InvalidOperationException>(() => a.RegisterService<IPrimaryTestService>(rejected));
            };
            selected.Start = RejectFrozenChanges;
            architecture.Start = RejectFrozenChanges;

            architecture.Initialize();
            RejectFrozenChanges();

            Assert.That(architecture.GetService<IPrimaryTestService>(), Is.SameAs(selected));
            Assert.That(architecture.GetService<ISecondaryTestService>(), Is.Null);
            Assert.That(architecture.GetService<TestService>(), Is.Null, "查找只能命中显式注册键");
            Assert.That(selected.InitCount, Is.EqualTo(1));
            Assert.That(rejected.InitCount, Is.Zero);

            void RejectFrozenChanges()
            {
                Assert.Throws<InvalidOperationException>(() => architecture.RegisterService<ISecondaryTestService>(rejected));
                Assert.Throws<InvalidOperationException>(architecture.RequirePrimaryService);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AdditionalRequirements_ArePerInstance_AndMatchExactKeys(bool requireDuringAssembly)
        {
            var wrongKey = new TestService();
            using var missing = CreateWithRequirement(a => a.RegisterService(wrongKey));
            using var unrelated = new TestArchitecture();
            var matching = new TestService();
            using var complete = CreateWithRequirement(a => a.RegisterService<IPrimaryTestService>(matching));

            var error = Assert.Throws<InvalidOperationException>(missing.Initialize);
            Assert.That(error.Message, Does.Contain(nameof(IPrimaryTestService)));
            Assert.That(wrongKey.InitCount, Is.Zero);

            unrelated.Initialize();
            complete.Initialize();

            Assert.That(unrelated.State, Is.EqualTo(ArchitectureState.Initialized));
            Assert.That(unrelated.GetService<IPrimaryTestService>(), Is.Null);
            Assert.That(complete.State, Is.EqualTo(ArchitectureState.Initialized));
            Assert.That(matching.InitCount, Is.EqualTo(1));

            TestArchitecture CreateWithRequirement(Action<TestArchitecture> register) => new()
            {
                AdditionalRequirements = requireDuringAssembly ? Array.Empty<Type>() : new[] { typeof(IPrimaryTestService) },
                Assemble = a =>
                {
                    if (requireDuringAssembly) a.RequirePrimaryService();
                    register(a);
                }
            };
        }

        [Test]
        public void ComponentDependencies_AreValidatedBeforeInitialization_ByExactKey()
        {
            var dependent = new TestService { RequiredContracts = new[] { typeof(ISecondaryTestService) } };
            var independent = new TestService();
            using var missing = new TestArchitecture
            {
                Assemble = a =>
                {
                    a.RegisterService(independent);
                    a.RegisterService<IPrimaryTestService>(dependent);
                }
            };

            var error = Assert.Throws<InvalidOperationException>(missing.Initialize);

            Assert.That(error.Message, Does.Contain(typeof(TestService).FullName).And.Contain(nameof(ISecondaryTestService)));
            Assert.That(dependent.InitCount, Is.Zero);
            Assert.That(independent.InitCount, Is.Zero);

            var provided = new TestService();
            var ready = new TestService { RequiredContracts = dependent.RequiredContracts };
            using var complete = new TestArchitecture
            {
                Assemble = a =>
                {
                    a.RegisterService<IPrimaryTestService>(ready);
                    a.RegisterService<ISecondaryTestService>(provided);
                }
            };

            complete.Initialize();

            Assert.That(ready.InitCount, Is.EqualTo(1));
            Assert.That(provided.InitCount, Is.EqualTo(1));
        }

        [Test]
        public void SameComponentUnderTwoKeys_UsesOwnedLifecycle_NotInitializedFlag()
        {
            var service = new TestService { Initialized = true };
            using var architecture = new TestArchitecture
            {
                Assemble = a =>
                {
                    a.RegisterService<IPrimaryTestService>(service);
                    a.RegisterService<ISecondaryTestService>(service);
                }
            };

            architecture.Initialize();
            Assert.That(architecture.GetService<IPrimaryTestService>(), Is.SameAs(service));
            Assert.That(architecture.GetService<ISecondaryTestService>(), Is.SameAs(service));
            Assert.That(service.InitCount, Is.EqualTo(1));
            Assert.That(service.Architecture, Is.SameAs(architecture));

            service.Initialized = false;
            service.Stop = () => Assert.That(service.Architecture, Is.SameAs(architecture));
            architecture.Shutdown();

            Assert.That(service.DeinitCount, Is.EqualTo(1));
            Assert.That(service.Architecture, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Factory_ComponentInitFails_CleansOnlySuccessfulComponents_AndReleasesId(bool useFixedId)
        {
            const string failure = "Startup component failed.";
            var initAttempts = new List<TestService>();
            var cleanedUp = new List<TestService>();
            var components = new[] { CreateComponent(), CreateComponent(), CreateComponent() };
            var architectureCallbacks = new List<string>();
            TestArchitecture failed = null;
            byte? fixedId = useFixedId ? (byte)7 : null;

            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(failure)));
            var result = CreateFromFactory(a =>
            {
                failed = a;
                a.Assemble = architecture =>
                {
                    architecture.RegisterService<IPrimaryTestService>(components[0]);
                    architecture.RegisterService<ISecondaryTestService>(components[1]);
                    architecture.RegisterService(components[2]);
                };
                a.Start = () => architectureCallbacks.Add("OnInit");
                a.Ready = () => architectureCallbacks.Add("OnInitialized");
                a.RegisterEvent<ArchitectureAfterInitEvent>(_ => architectureCallbacks.Add("AfterInit"));
            }, fixedId);

            var id = fixedId ?? 1;
            Assert.That(result, Is.Null);
            Assert.That(failed, Is.Not.Null);
            Assert.That(failed.State, Is.EqualTo(ArchitectureState.InitializationFailed));
            Assert.That(architectureCallbacks, Is.Empty);
            Assert.That(initAttempts, Has.Count.EqualTo(2));
            Assert.That(initAttempts[1], Is.Not.SameAs(initAttempts[0]));
            Assert.That(cleanedUp, Is.EqualTo(new[] { initAttempts[0] }));
            foreach (var component in components) Assert.That(component.Architecture, Is.Null);
            Assert.That(ArchitectureFactory.GetArchitecture(id), Is.Null);
            Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.False);

            var replacement = CreateFromFactory(null, fixedId);
            Assert.That(replacement, Is.Not.Null);
            Assert.That(replacement.ArchitectureId, Is.EqualTo(id));

            TestService CreateComponent()
            {
                var component = new TestService { Initialized = true };
                component.Start = () =>
                {
                    initAttempts.Add(component);
                    if (initAttempts.Count == 2) throw new InvalidOperationException(failure);
                };
                component.Stop = () => cleanedUp.Add(component);
                return component;
            }
        }

        [Test]
        public void StartupRollback_ReversesHookSideEffects_WhenOnInitializedFails()
        {
            var externalResources = new List<string>();
            var undoOrder = new List<string>();
            var service = new TestService();
            using var architecture = new TestArchitecture { Assemble = a => a.RegisterService(service) };
            var failure = new InvalidOperationException("Late initialization failed.");
            architecture.Start = () => Acquire("OnInit");
            architecture.Ready = () =>
            {
                Acquire("OnInitialized");
                throw failure;
            };

            Assert.That(Assert.Throws<InvalidOperationException>(architecture.Initialize), Is.SameAs(failure));
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.InitializationFailed));
            Assert.That(externalResources, Is.Empty);
            Assert.That(undoOrder, Is.EqualTo(new[] { "OnInitialized", "OnInit" }));
            Assert.That(service.DeinitCount, Is.EqualTo(1));

            void Acquire(string name)
            {
                externalResources.Add(name);
                architecture.UndoOnFailure(() =>
                {
                    externalResources.Remove(name);
                    undoOrder.Add(name);
                });
            }
        }

        [Test]
        public void LifecycleCallbacks_CannotReenterTransitions()
        {
            var attempts = new List<string>();
            var started = new HashSet<string>();
            var service = new TestService();
            using var architecture = new TestArchitecture { Assemble = a => a.RegisterService(service) };
            architecture.Start = () => Reenter("OnInit");
            architecture.Ready = () => Reenter("OnInitialized");
            architecture.RegisterEvent<ArchitectureBeforeInitEvent>(_ => Reenter("BeforeInit"));
            architecture.RegisterEvent<ArchitectureAfterInitEvent>(_ => Reenter("AfterInit"));
            architecture.RegisterEvent<ArchitectureBeforePauseEvent>(_ => Reenter("BeforePause"));
            architecture.RegisterEvent<ArchitectureBeforeResumeEvent>(_ => Reenter("BeforeResume"));
            architecture.RegisterEvent<ArchitectureBeforeShutdownEvent>(_ => Reenter("BeforeShutdown"));

            architecture.Initialize();
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.Initialized));
            architecture.Pause();
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.Paused));
            architecture.Resume();
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.Initialized));
            architecture.Shutdown();
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.Shutdown));
            Assert.That(service.InitCount, Is.EqualTo(1));
            Assert.That(service.DeinitCount, Is.EqualTo(1));
            Assert.That(attempts, Is.EqualTo(new[]
            {
                "BeforeInit", "OnInit", "OnInitialized", "AfterInit", "BeforePause", "BeforeResume", "BeforeShutdown"
            }));

            void Reenter(string phase)
            {
                attempts.Add(phase);
                // 即使重入保护回归，也把递归限制为每个阶段一次。
                if (!started.Add(phase)) return;
                architecture.Initialize();
                architecture.Pause();
                architecture.Resume();
                architecture.Shutdown();
            }
        }

        [Test]
        public void ShutdownBeforeInitialization_DoesNotPublishAfterShutdown()
        {
            using var architecture = new TestArchitecture();
            var calls = 0;
            architecture.RegisterEvent<ArchitectureAfterShutdownEvent>(_ => calls++);

            architecture.Shutdown();

            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.Shutdown));
            Assert.That(calls, Is.Zero);
        }

        [Test]
        public void ShutdownFailure_IsTerminal_AndDoesNotSkipOtherComponents()
        {
            var failure = new InvalidOperationException("Component cleanup failed.");
            var failing = new TestService { Stop = () => throw failure };
            var other = new TestService();
            var architecture = new TestArchitecture
            {
                Assemble = a =>
                {
                    a.RegisterService<IPrimaryTestService>(failing);
                    a.RegisterService<ISecondaryTestService>(other);
                }
            };
            architecture.Initialize();
            var afterCalls = 0;
            architecture.RegisterEvent<ArchitectureAfterShutdownEvent>(_ => afterCalls++);

            var error = Assert.Throws<AggregateException>(architecture.Shutdown);

            Assert.That(afterCalls, Is.Zero);
            Assert.That(error.Flatten().InnerExceptions, Has.Member(failure));
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.ShutdownFailed));
            Assert.Throws<InvalidOperationException>(architecture.Initialize);
            Assert.That(failing.DeinitCount, Is.EqualTo(1));
            Assert.That(other.DeinitCount, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Factory_StartupRollbackFailure_QuarantinesId_AndRemainsTerminal(bool failUndo)
        {
            const byte id = 1;
            var startupError = new InvalidOperationException("Startup failed.");
            var cleanupError = new InvalidOperationException("Rollback cleanup failed.");
            var undoCount = 0;
            var service = new TestService();
            if (!failUndo) service.Stop = () => throw cleanupError;
            TestArchitecture failed = null;

            try
            {
                LogAssert.Expect(LogType.Error, new Regex(@"Startup failed\."));
                var created = CreateFromFactory(a =>
                {
                    failed = a;
                    a.Assemble = target => target.RegisterService(service);
                    a.Start = () =>
                    {
                        a.UndoOnFailure(() => undoCount++);
                        if (failUndo) a.UndoOnFailure(() => throw cleanupError);
                        throw startupError;
                    };
                }, id);

                Assert.That(created, Is.Null);
                Assert.That(failed.State, Is.EqualTo(ArchitectureState.InitializationFailed));
                var repeated = Assert.Throws<InvalidOperationException>(failed.Shutdown);
                var rollback = (AggregateException)repeated.InnerException;
                Assert.That(rollback.Flatten().InnerExceptions, Is.EquivalentTo(new[] { startupError, cleanupError }));
                Assert.That(undoCount, Is.EqualTo(1));
                Assert.That(service.DeinitCount, Is.EqualTo(1));
                Assert.That(ArchitectureFactory.GetArchitecture(id), Is.Null);
                ArchitectureFactory.ReleaseId(id);
                Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.True);
                LogAssert.Expect(LogType.Error, new Regex(@"架构ID 1 已被占用"));
                Assert.That(CreateFromFactory(null, id), Is.Null);
                Assert.That(CreateFromFactory(null).ArchitectureId, Is.EqualTo((byte)2));

                var reset = Assert.Throws<AggregateException>(ArchitectureFactory.Reset);
                Assert.That(reset.InnerExceptions, Has.Member(rollback));
                Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.True);
                Assert.That(ArchitectureFactory.IsIdOccupied(2), Is.False);
            }
            finally { ClearTerminalFactoryState(id); }
        }

        [Test]
        public void Factory_ProtectedExecutionDoesNotRemoveInstanceOrReleaseId()
        {
            const byte id = 1;
            var architecture = CreateFromFactory(null, id);
            using (((IArchitectureLifecycleCoordinator)architecture).ProtectExecution())
            {
                Assert.That(ArchitectureFactory.DestroyArchitecture(id), Is.False);
                Assert.Throws<InvalidOperationException>(ArchitectureFactory.Reset);
                Assert.That(ArchitectureFactory.GetArchitecture(id), Is.SameAs(architecture));
                Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.True);
            }
            Assert.That(ArchitectureFactory.DestroyArchitecture(id), Is.True);
            Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.False);
        }

        [Test]
        public void ProtectedNotificationKeepsCurrentListenersAndDefersOneShutdown()
        {
            const byte id = 1;
            var stopCount = 0;
            var architecture = CreateFromFactory(a => a.Stop = () => stopCount++, id);
            var coordinator = (IArchitectureLifecycleCoordinator)architecture;
            var calls = new List<int>();
            Action<ProtectedTestEvent> first = _ => calls.Add(1);
            architecture.RegisterEvent(first);
            architecture.RegisterEvent<ProtectedTestEvent>(_ =>
            {
                calls.Add(2);
                architecture.UnregisterEvent(first);
            });

            ShutdownRequest shutdown;
            ShutdownRequest destroy;
            using (coordinator.ProtectNotification())
            {
                coordinator.SendProtectedEvent(new ProtectedTestEvent());
                coordinator.SendProtectedEvent(new ProtectedTestEvent());
                architecture.Pause();
                Assert.That(architecture.State, Is.EqualTo(ArchitectureState.Paused));
                Assert.Throws<InvalidOperationException>(architecture.Shutdown);
                Assert.That(ArchitectureFactory.DestroyArchitecture(id), Is.False);
                shutdown = coordinator.RequestShutdown();
                destroy = ArchitectureFactory.RequestDestroyArchitecture(id);
                Assert.That(shutdown.State, Is.EqualTo(ShutdownRequestState.Queued));
                Assert.That(destroy.State, Is.EqualTo(ShutdownRequestState.Queued));
                Assert.That(coordinator.IsClosing, Is.True);
                Assert.That(destroy.IsCompleted, Is.False);
                Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.True);
            }

            Assert.That(calls, Is.EqualTo(new[] { 2, 1, 2 }));
            Assert.That(stopCount, Is.EqualTo(1));
            Assert.That(shutdown.Success && destroy.Success, Is.True);
            Assert.That(ArchitectureFactory.GetArchitecture(id), Is.Null);
            Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.False);
        }

        [Test]
        public void DeferredFactoryCleanupFailureCompletesRequestAndKeepsRegistration()
        {
            const byte id = 1;
            var expected = new InvalidOperationException("Deferred cleanup failed.");
            try
            {
                var architecture = CreateFromFactory(a => a.Stop = () => throw expected, id);
                var coordinator = (IArchitectureLifecycleCoordinator)architecture;
                var scope = coordinator.ProtectExecution();
                var request = ArchitectureFactory.RequestDestroyArchitecture(id);
                Assert.That(request.IsCompleted, Is.False);
                Assert.DoesNotThrow(scope.Dispose);
                Assert.That(request.IsCompleted, Is.True);
                Assert.That(request.Success, Is.False);
                Assert.That(((AggregateException)request.Error).Flatten().InnerExceptions, Has.Member(expected));
                Assert.That(ArchitectureFactory.GetArchitecture(id), Is.SameAs(architecture));
                Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.True);
            }
            finally { ClearTerminalFactoryState(id); }
        }

        private struct ProtectedTestEvent { }

        [TestCase(false)]
        [TestCase(true)]
        public void Factory_ReentrantDestroy_KeepsInstanceAndIdUntilShutdownCompletes(bool viaFactory)
        {
            const byte id = 1;
            var reentries = new List<(ArchitectureState State, bool Removed, IArchitecture Instance, bool Occupied)>();
            var afterShutdownCalls = 0;
            byte observedId = 0;
            IArchitecture ownerAfter = null;
            var removedListenerCalls = 0;
            var lateListenerCalls = 0;
            var service = new TestService();
            var architecture = CreateFromFactory(a =>
            {
                a.Assemble = target => target.RegisterService(service);
                a.Stop = () => AttemptDestroy(a);
                var removedListener = a.RegisterEvent<ArchitectureAfterShutdownEvent>(_ => removedListenerCalls++);
                service.Stop = () =>
                {
                    AttemptDestroy(a);
                    removedListener.UnRegister();
                };
                a.RegisterEvent<ArchitectureBeforeShutdownEvent>(_ => AttemptDestroy(a));
                a.RegisterEvent<ArchitectureAfterShutdownEvent>(e =>
                {
                    afterShutdownCalls++;
                    observedId = e.ArchitectureId;
                    ownerAfter = service.Architecture;
                    AttemptDestroy(a);
                });
                a.RegisterEvent<ArchitectureAfterShutdownEvent>(_ =>
                {
                    a.RegisterEvent<ArchitectureAfterShutdownEvent>(_ => lateListenerCalls++);
                    a.RegisterEvent<ProtectedTestEvent>(_ => lateListenerCalls++);
                    throw new InvalidOperationException("After listener failed.");
                });
            }, id);

            LogAssert.Expect(LogType.Error, "Error handling event ArchitectureAfterShutdownEvent: After listener failed.");

            if (viaFactory) Assert.That(ArchitectureFactory.DestroyArchitecture(id), Is.True);
            else architecture.Shutdown();

            Assert.That(reentries, Is.EqualTo(new[]
            {
                (ArchitectureState.Initialized, false, architecture, true),
                (ArchitectureState.Shutting, false, architecture, true),
                (ArchitectureState.Shutting, false, architecture, true),
                (ArchitectureState.Shutdown, false, architecture, true)
            }));
            Assert.That(afterShutdownCalls, Is.EqualTo(1));
            Assert.That(removedListenerCalls, Is.Zero);
            Assert.That(observedId, Is.EqualTo(id));
            Assert.That(ownerAfter, Is.Null);
            Assert.That(architecture.State, Is.EqualTo(ArchitectureState.Shutdown));
            // 直接检查事件总线；公开派发的终态门控会掩盖残留订阅。
            var eventField = typeof(Architecture).GetField("mTypeEventService", BindingFlags.Instance | BindingFlags.NonPublic);
            var eventService = (TypeEventService)eventField.GetValue(architecture);
            eventService.Send(new ArchitectureAfterShutdownEvent { ArchitectureId = id });
            eventService.Send(new ProtectedTestEvent());
            Assert.That(afterShutdownCalls, Is.EqualTo(1));
            Assert.That(lateListenerCalls, Is.Zero);
            if (!viaFactory)
            {
                Assert.That(ArchitectureFactory.GetArchitecture(id), Is.SameAs(architecture));
                Assert.That(ArchitectureFactory.DestroyArchitecture(id), Is.True);
            }
            Assert.That(ArchitectureFactory.GetArchitecture(id), Is.Null);
            Assert.That(ArchitectureFactory.IsIdOccupied(id), Is.False);
            Assert.That(service.DeinitCount, Is.EqualTo(1));

            void AttemptDestroy(IArchitecture target)
            {
                var removed = ArchitectureFactory.DestroyArchitecture(id);
                ArchitectureFactory.ReleaseId(id);
                reentries.Add((target.State, removed, ArchitectureFactory.GetArchitecture(id), ArchitectureFactory.IsIdOccupied(id)));
            }
        }

        [Test]
        public void Factory_Reset_ContinuesAfterCleanupFailure_AndKeepsFailedId()
        {
            const byte failedId = 1;
            const byte healthyId = 2;
            var cleanupError = new InvalidOperationException("Shutdown failed.");
            var failing = new TestService { Stop = () => throw cleanupError };
            var healthy = new TestService();

            try
            {
                var failed = CreateFromFactory(a => a.Assemble = target => target.RegisterService(failing), failedId);
                var closed = CreateFromFactory(a => a.Assemble = target => target.RegisterService(healthy), healthyId);
                ArchitectureFactory.ReserveId(3);

                var reset = Assert.Throws<AggregateException>(ArchitectureFactory.Reset);
                Assert.That(reset.Flatten().InnerExceptions, Has.Member(cleanupError));
                Assert.That(failed.State, Is.EqualTo(ArchitectureState.ShutdownFailed));
                Assert.That(closed.State, Is.EqualTo(ArchitectureState.Shutdown));
                Assert.That(healthy.Architecture, Is.Null);
                Assert.That(ArchitectureFactory.GetArchitecture(failedId), Is.SameAs(failed));
                Assert.That(ArchitectureFactory.GetArchitecture(healthyId), Is.Null);
                Assert.That(ArchitectureFactory.IsIdOccupied(healthyId), Is.False);
                Assert.That(ArchitectureFactory.IsIdOccupied(3), Is.False);
                Assert.That(ArchitectureFactory.IsFrameTypeRegistered(FactoryType), Is.False);

                ArchitectureFactory.ReleaseId(failedId);
                Assert.That(ArchitectureFactory.IsIdOccupied(failedId), Is.True);
                var repeated = Assert.Throws<InvalidOperationException>(() => ArchitectureFactory.DestroyArchitecture(failedId));
                Assert.That(repeated.InnerException, Is.SameAs(reset.InnerExceptions[0]));
                Assert.Throws<AggregateException>(ArchitectureFactory.Reset);
                Assert.That(failing.DeinitCount, Is.EqualTo(1));
                Assert.That(healthy.DeinitCount, Is.EqualTo(1));
            }
            finally { ClearTerminalFactoryState(failedId); }
        }

        private static void ClearTerminalFactoryState(byte id)
        {
            // 测试独立隔离终态；生产入口不允许遗忘清理失败的占用。
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var factory = typeof(ArchitectureFactory);
            ((IDictionary)factory.GetField("mFailedCreations", flags).GetValue(null)).Remove(id);
            ((IDictionary)factory.GetField("ArchitectureInstances", flags).GetValue(null)).Remove(id);
            ArchitectureFactory.ReleaseId(id);
        }

        private static IArchitecture CreateFromFactory(Action<TestArchitecture> configure, byte? id = null)
        {
            TestArchitecture.ConfigureFactoryInstance = configure;
            try { return ArchitectureFactory.CreateArchitecture(FactoryType, id); }
            finally { TestArchitecture.ConfigureFactoryInstance = null; }
        }

        internal sealed class TestArchitecture : Architecture
        {
            internal static Action<TestArchitecture> ConfigureFactoryInstance;

            public TestArchitecture() { }
            public TestArchitecture(byte id) : base(id) => ConfigureFactoryInstance?.Invoke(this);

            public override string ArchitectureType => FactoryType;
            internal bool InstallCoreDefaults { get; set; } = true;
            internal Action<TestArchitecture> Assemble { get; set; }
            internal Action Start { get; set; }
            internal Action Ready { get; set; }
            internal Action Stop { get; set; }
            internal IReadOnlyCollection<Type> AdditionalRequirements { get; set; } = Array.Empty<Type>();

            internal void RequirePrimaryService() => Require<IPrimaryTestService>();
            internal void UndoOnFailure(Action undo) => OnStartupRollback(undo);

            protected override void RegisterComponents()
            {
                if (InstallCoreDefaults) RegisterCoreDefaults();
                Assemble?.Invoke(this);
            }

            protected override IEnumerable<Type> GetAdditionalRequiredContracts() => AdditionalRequirements;
            protected override void OnInit() => Start?.Invoke();
            protected override void OnInitialized() => Ready?.Invoke();
            protected override void OnShutdown() => Stop?.Invoke();
        }

        private sealed class TestIdService : AbstractService, IIDService
        {
            internal IdDomainReservations Reservations { get; private set; }
            public void BindDomainReservations(IdDomainReservations reservations) => Reservations = reservations;
            public bool TryOpenDomain(string domain, IdDomainAccess access) =>
                Reservations.TryGetWritePolicy(this, domain, access, out var policy) && policy != null;
            public bool TryGetId(string domain, string key, out int id) => throw new NotSupportedException();
            public bool TryGetKey(string domain, int id, out string key) => throw new NotSupportedException();
            public bool IsAlive(string domain, int id) => throw new NotSupportedException();
            public bool TryGetTypeId(string domain, int id, out int typeId) => throw new NotSupportedException();
            public int Intern(string domain, string key, IdDomainAccess access = null) => throw new NotSupportedException();
            public bool TryBind(string domain, string key, int id, IdDomainAccess access = null) => throw new NotSupportedException();
            public int Allocate(string domain, int typeId = 0, IdDomainAccess access = null) => throw new NotSupportedException();
            public bool Release(string domain, int id, IdDomainAccess access = null) => throw new NotSupportedException();
            public bool Release(string domain, string key, IdDomainAccess access = null) => throw new NotSupportedException();
            protected override void OnInit() { }
            protected override void OnDeinit() { }
        }

        private interface IPrimaryTestService : IService { }
        private interface ISecondaryTestService : IService { }

        private sealed class TestService : IPrimaryTestService, ISecondaryTestService, IComponentDependencies
        {
            public IArchitecture Architecture { get; set; }
            public bool Initialized { get; set; }
            public IReadOnlyCollection<Type> RequiredContracts { get; set; } = Array.Empty<Type>();
            internal Action Start { get; set; }
            internal Action Stop { get; set; }
            internal int InitCount { get; private set; }
            internal int DeinitCount { get; private set; }

            public void Init()
            {
                InitCount++;
                Start?.Invoke();
            }

            public void Deinit()
            {
                DeinitCount++;
                Stop?.Invoke();
            }
        }
    }
}
