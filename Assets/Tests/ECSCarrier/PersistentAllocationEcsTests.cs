using System;
using System.Reflection;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.ECS;
using NexusFramework.Identity;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace NexusFramework.ECS.Tests
{
    [Category("PersistentAllocation")]
    public sealed class PersistentAllocationEcsTests
    {
        [TestCase(1), TestCase(10)]
        public void PureWorld(int rounds) => Sample(rounds, () =>
        {
            var world = new World("LeakControl");
            using (world) Assert.That(world.IsCreated, Is.True);
            Assert.That(world.IsCreated, Is.False);
        });

        [TestCase(1), TestCase(10)]
        public void CarrierWorld(int rounds) => Sample(rounds, () =>
            new ECSFrameTests().KeyedSetsRejectPartialGroupsAndPublishOnlyMountedFields());

        [TestCase(1), TestCase(10)]
        public void BattleWorld(int rounds) => Sample(rounds, () =>
        {
            World world;
            AtomicSafetyHandle safety;
            using (var host = new BattleHost())
            {
                host.Initialize();
                Assert.That(host.Runtime.TryBeginFrame(), Is.True);
                var create = host.Battle.Create(BattleHost.Actor);
                host.Runtime.EndFrame();
                Assert.That(host.Runtime.TryBeginFrame(), Is.True);
                Assert.That(create.Receipt.Results[0].Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
                var manager = host.Runtime.Entities;
                world = manager.World;
                using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<SingletonGameplayTagMap>());
                var map = query.GetSingleton<SingletonGameplayTagMap>().Map;
                Assert.That(map.IsCreated, Is.True);
                // 值拷贝的 IsCreated 不反映原容器释放；只保留安全句柄，不读已释放的指针。
                var field = map.GetType().GetField("m_Safety", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(field, Is.Not.Null, "Requires Collections safety checks and the 2.5.7 safety field.");
                safety = (AtomicSafetyHandle)field.GetValue(map);
                AtomicSafetyHandle.CheckExistsAndThrow(safety);
            }
            Assert.That(world.IsCreated, Is.False);
            Assert.Throws<ObjectDisposedException>(() => AtomicSafetyHandle.CheckExistsAndThrow(safety));
        });

        private static void Sample(int rounds, Action run)
        {
            var previous = NativeLeakDetection.Mode;
            try
            {
                NativeLeakDetection.Mode = NativeLeakDetectionMode.EnabledWithStackTrace;
                Assert.That(NativeLeakDetection.Mode, Is.EqualTo(NativeLeakDetectionMode.EnabledWithStackTrace));
                for (var round = 1; round <= rounds; round++)
                {
                    var worlds = new World[World.All.Count];
                    for (var i = 0; i < worlds.Length; i++) worlds[i] = World.All[i];
                    var sequence = World.NextSequenceNumber;
                    run();
                    Assert.That(World.NextSequenceNumber, Is.GreaterThan(sequence), $"No World created in round {round}.");
                    Assert.That(World.All.Count, Is.EqualTo(worlds.Length), $"World count changed in round {round}.");
                    foreach (var existing in worlds) Assert.That(World.All.Contains(existing), Is.True);
                }
            }
            finally
            {
                NativeLeakDetection.Mode = previous;
                Assert.That(NativeLeakDetection.Mode, Is.EqualTo(previous));
            }
        }

        private sealed class BattleHost : Architecture
        {
            internal const string Actor = "core:allocation-test/actor";
            internal readonly ECSRuntimeService Runtime = new();
            internal readonly BattleRuntime Battle;
            public override string ArchitectureType => "allocation-battle-test";

            internal BattleHost() => Battle = new BattleRuntime(Runtime);

            protected override void RegisterComponents()
            {
                RegisterService(Runtime);
                RegisterService<ICarrierService>(new ECSCarrierService(Runtime));
                RegisterService<ITagService>(new ECSTagService(Runtime));
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
                RegisterService(Battle);
                RegisterService<IAbilityWorldService>(Battle);
            }

            protected override void OnInit()
            {
                Battle.Install(0.125f, configuration: null);
                Assert.That(GetService<ICarrierService>().RegisterType(Actor), Is.Positive);
            }
        }
    }
}
