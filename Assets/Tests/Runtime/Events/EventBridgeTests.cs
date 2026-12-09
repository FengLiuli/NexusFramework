using System.Collections.Generic;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Services;
using NUnit.Framework;
using Unity.Entities;

namespace NexusFramework.GAS.Tests
{
    [TestFixture]
    public class EventBridgeTests
    {
        [Test]
        public void EnqueueEvent_DoesNotThrow()
        {
            var bridge = new GASInternalBridge();
            Assert.DoesNotThrow(() =>
            {
                bridge.Enqueue(new GEActivatedEvent { Target = default, EffectCode = 1 });
                bridge.Enqueue(new AttributeChangedEvent { Target = default, AttrSetCode = 1, AttrCode = 1, OldValue = 0, NewValue = 10 });
                bridge.Enqueue(new EffectStackChangedEvent { EffectEntity = default, OldStackCount = 1, NewStackCount = 2 });
                bridge.Enqueue(new AbilityActivatedEvent { Owner = default, AbilityCode = 1 });
            });
        }

        [Test]
        public void Drain_Calls_OnEventEnqueued()
        {
            var bridge = new GASInternalBridge();
            var delivered = new List<object>();
            bridge.OnEventEnqueued += delivered.Add;
            var activated = new GEActivatedEvent { EffectCode = 1 };
            var removed = new GERemovedEvent { EffectCode = 2 };

            bridge.Enqueue(activated);
            bridge.Enqueue(removed);
            Assert.That(delivered, Is.Empty);

            bridge.Drain();
            bridge.Drain();
            Assert.That(delivered, Is.EqualTo(new object[] { activated, removed }));
        }

        [Test]
        public void Drain_Calls_OnBeforeDrain()
        {
            var bridge = new GASInternalBridge();
            var calls = new List<string>();
            bridge.OnBeforeDrain += () => calls.Add("Before");
            bridge.OnEventEnqueued += _ => calls.Add("Event");

            bridge.Enqueue(new GEActivatedEvent { EffectCode = 1 });
            bridge.Drain();
            bridge.Drain();

            Assert.That(calls, Is.EqualTo(new[] { "Before", "Event" }));
        }

        [Test]
        public void Forwarder_DispatchesOnlyItsWorld_AndShutdownKeepsOtherWorldQueue()
        {
            using var first = new TestArchitecture(1);
            using var second = new TestArchitecture(2);
            first.Initialize();
            second.Initialize();
            var firstWorld = first.GetService<WorldService>();
            var secondWorld = second.GetService<WorldService>();
            var firstBridge = firstWorld.EventBridge;
            var secondBridge = secondWorld.EventBridge;
            Assert.That(firstBridge, Is.Not.SameAs(secondBridge));

            var firstEvents = new List<int>();
            var secondEvents = new List<int>();
            first.RegisterEvent<GEActivatedEvent>(evt => firstEvents.Add(evt.EffectCode));
            second.RegisterEvent<GEActivatedEvent>(evt => secondEvents.Add(evt.EffectCode));
            var firstForwarder = firstWorld.ExWorld.GetExistingSystem<SEventForwarder>();
            var secondForwarder = secondWorld.ExWorld.GetExistingSystem<SEventForwarder>();

            firstBridge.Enqueue(new GEActivatedEvent { EffectCode = 1 });
            secondBridge.Enqueue(new GEActivatedEvent { EffectCode = 2 });
            firstForwarder.Update(firstWorld.ExWorld.Unmanaged);
            Assert.That(firstEvents, Is.EqualTo(new[] { 1 }));
            Assert.That(secondEvents, Is.Empty);

            var staleCallbacks = 0;
            firstBridge.OnBeforeDrain += () => staleCallbacks++;
            firstBridge.OnEventEnqueued += _ => staleCallbacks++;
            firstBridge.Enqueue(new GEActivatedEvent { EffectCode = 3 });
            first.Shutdown();
            Assert.That(firstWorld.EventBridge, Is.Null);

            // 保留旧桥引用，仅用于验证 World 销毁时清空了队列与旧订阅。
            var drainedAfterShutdown = new List<int>();
            firstBridge.OnEventEnqueued += evt => drainedAfterShutdown.Add(((GEActivatedEvent)evt).EffectCode);
            firstBridge.Enqueue(new GEActivatedEvent { EffectCode = 4 });
            firstBridge.Drain();
            Assert.That(drainedAfterShutdown, Is.EqualTo(new[] { 4 }));
            Assert.That(staleCallbacks, Is.Zero);

            secondForwarder.Update(secondWorld.ExWorld.Unmanaged);
            Assert.That(secondEvents, Is.EqualTo(new[] { 2 }));
        }
    }
}
