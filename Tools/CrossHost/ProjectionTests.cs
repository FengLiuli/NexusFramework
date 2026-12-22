using System;
using System.Collections.Generic;
using NexusFramework;
using NexusFramework.DataCarrier;
using NUnit.Framework;
using UnityEngine;
#if NF_TABLES
using NexusFramework.Config;
#endif
#if NF_FRAME
using NexusFramework.ECS;
using NexusFramework.Identity;
using Unity.Entities;
#endif
#if NF_BATTLE
using NexusFramework.GAS;
using NexusFramework.GAS.ECS;
#endif

namespace CrossHost.Tests
{
#if NF_FRAME
    [DisableAutoCreation]
    public partial class ProjectionSystem : SystemBase
    {
        protected override void OnUpdate() { }
    }
#endif

    public sealed class ProjectionTests
    {
        private const string TypeKey = "sample:unit", Effect = "sample:boost";
        private const string Key = "Value";
        private static CarrierModifier Plus(double amount) => new(CarrierModifierOperation.BaseAdd, amount);

        [Serializable]
        public sealed class Stats : DataTrait
        {
#if NF_FRAME
            public double Value;
#else
            public NumericData Value;
#endif
        }

#if NF_BATTLE
        private sealed class Host : GASArchitecture { }
#else
        private sealed class Host : Architecture
        {
            public override string ArchitectureType => "cross-host";
            protected override void RegisterComponents()
            {
#if NF_FRAME
                var runtime = new ECSRuntimeService();
                RegisterService(runtime);
                RegisterService<ICarrierService>(new ECSCarrierService(runtime));
                RegisterService<ITagService>(new ECSTagService(runtime));
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
#else
                RegisterCoreDefaults();
#endif
            }
        }
#endif

        [TestCase(NumericRefresh.Capture, 250, 250)]
        [TestCase(NumericRefresh.Dynamic, 250, 300)]
        [TestCase(NumericRefresh.Automatic, 300, 300)]
        public void SameInput(NumericRefresh policy, double changed, double forced)
        {
            using var host = new Host();
            host.Initialize();
            var trace = new List<double>();
#if NF_FRAME
            var runtime = host.GetService<ECSRuntimeService>();
            var store = (ECSCarrierService)host.GetService<ICarrierService>();
            Assert.Positive(store.RegisterType(TypeKey));
#if NF_BATTLE
            Assert.IsTrue(host.RegisterGameplayTrait(91, new[] { new BattleAttributeDefinition(Key, 1, 100) },
                fields => new Stats { Value = fields[Key] }));
#else
            Assert.IsTrue(store.RegisterAttributeSet(new Dictionary<string, double> { [Key] = 100 },
                fields => new Stats { Value = fields[Key] }));
#endif
            int source = 0, target = 0;
            int phase = 0;
            // ECS projection is an explicit project rule. Capture retains its input. Dynamic
            // reads it on explicit recalculation. Automatic refreshes every published frame.
            runtime.RegisterSystem<ProjectionSystem>(collect: (_, frame) =>
            {
                if (phase == 0) return;
                if (phase == 1 && !frame.SetBaseValue<Stats>(target, Key, 200))
                    throw new InvalidOperationException("Cannot initialize target");
                if (phase == 4)
                {
                    if (!frame.SetContribution<Stats>(target, Key, Effect, null))
                        throw new InvalidOperationException("Cannot remove contribution");
                    return;
                }
                if (phase == 1 || policy == NumericRefresh.Automatic || phase == 3 && policy == NumericRefresh.Dynamic)
                {
                    if (!frame.TryGetValue<Stats>(source, Key, out double value) ||
                        !frame.SetContribution<Stats>(target, Key, Effect, Plus(value * .5)))
                        throw new InvalidOperationException("Cannot update contribution");
                }
            });
            Assert.IsTrue(runtime.TryBeginFrame());
            var a = new CarrierPendingReference();
            var b = new CarrierPendingReference();
            var created = store.Submit(new[]
            {
                CarrierOperation.CreateCarrier(TypeKey, a), CarrierOperation.AddTrait(a, typeof(Stats)),
                CarrierOperation.CreateCarrier(TypeKey, b), CarrierOperation.AddTrait(b, typeof(Stats))
            }).Receipt;
            Advance();
            source = created.Results[0].CarrierId;
            target = created.Results[2].CarrierId;
            Assert.AreNotEqual(source, target);
            phase = 1;
            Advance();
            Read(250);
            phase = 2;
            var upgrade = store.Submit(new[] { CarrierOperation.ModifyValue(source, typeof(Stats), Key, new[] { Plus(100) }) });
            Assert.AreEqual(CarrierBatchState.Queued, upgrade.State);
            runtime.EndFrame();
            Assert.IsFalse(upgrade.Receipt.IsCompleted);
            Assert.AreEqual(100, store.GetTrait<Stats>(source).Value);
            Assert.AreEqual(250, store.GetTrait<Stats>(target).Value);
            Assert.IsTrue(runtime.TryBeginFrame());
            Assert.AreEqual(CarrierOperationStatus.Succeeded, upgrade.Receipt.Results[0].Status);
            Assert.AreEqual(200, store.GetTrait<Stats>(source).Value);
            Read(changed);
            phase = 3;
            Advance();
            Read(forced);
            phase = 4;
            Advance();
            Read(200);
            void Advance() { runtime.EndFrame(); Assert.IsTrue(runtime.TryBeginFrame()); }
            void Read(double expected)
            {
                var current = store.GetTrait<Stats>(target).Value;
                Assert.AreEqual(expected, current);
                trace.Add(current);
            }
#else
            var store = (BaseCarrierService)host.GetService<ICarrierService>();
#if NF_TABLES
            var builder = new PresetBuilder();
            var row = new PresetKey("units", "core:unit.regular");
            builder.Set(row, new Stats { Value = new NumericData(100) });
            using var book = builder.Build(store, MissingPresetPolicy.RejectCatalog);
            int Spawn()
            {
                Assert.IsTrue(book.TryCreate(row, TypeKey, id => new IDataTrait[]
                    { new Stats { Value = new NumericData(store.GetTrait<Stats>(id).Value.BaseValue) } }, out int value));
                return value;
            }
#else
            int Spawn()
            {
                int id = store.CreateCarrier(TypeKey);
                Assert.IsTrue(store.AddTrait(id, typeof(Stats), new Stats { Value = new NumericData(100) }.ToJson()));
                return id;
            }
#endif
            int source = Spawn(), target = Spawn();
            Assert.AreNotEqual(source, target);
            var input = new CarrierField(source, typeof(Stats), Key);
            var output = new CarrierField(target, typeof(Stats), Key);
            void Upgrade(int id) => Assert.IsTrue(store.ModifyValue(id, typeof(Stats), Key, new[] { Plus(100) }));
            Upgrade(target);
            Assert.IsTrue(store.AddContribution(output, Effect, Plus(.5), new NumericInput(input, NumericValueKind.Base, policy)));
            Read(250);
            Upgrade(source);
            Read(changed);
            Assert.IsTrue(store.Recalculate(output));
            Read(forced);
            var save = store.SerializeCarrier(target);
            Assert.IsTrue(store.RemoveContribution(output, Effect));
            Read(200);
            using var restored = new Host();
            restored.Initialize();
            var copies = (BaseCarrierService)restored.GetService<ICarrierService>();
            int next = copies.DeserializeCarrier(save);
            Assert.AreEqual(200, copies.GetTrait<Stats>(next).Value.CurrentValue);
            Assert.IsTrue(copies.AddContribution(new CarrierField(next, typeof(Stats), Key), Effect, Plus(forced - 200)));
            Assert.AreEqual(forced, copies.GetTrait<Stats>(next).Value.CurrentValue);
            void Read(double expected)
            {
                Assert.IsTrue(store.TryGetNumeric(output, out var value));
                Assert.AreEqual(200, value.BaseValue);
                Assert.AreEqual(expected, value.CurrentValue);
                trace.Add(value.CurrentValue);
            }
#endif
            Debug.Log($"NF_CROSS {policy} {string.Join(",", trace)}");
        }
    }
}
