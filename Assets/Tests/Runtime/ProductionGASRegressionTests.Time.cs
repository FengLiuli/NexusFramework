using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NUnit.Framework;
using Unity.Entities;

namespace NexusFramework.GAS.Tests.Runtime
{
    public sealed partial class ProductionGASRegressionTests
    {
        [TestCase(4)]
        [TestCase(80)]
        public void ElapsedTimePreservesStepsRemainderAndCostAcrossLongAndShortFrames(int steps)
        {
            var longFrame = Run(false);
            var shortFrames = Run(true);
            Assert.AreEqual(shortFrames, longFrame);
            Assert.AreEqual(steps, longFrame.steps);
            Assert.AreEqual(30 - Cost, longFrame.mana);
            Assert.AreEqual(InitialHealth - Damage, longFrame.health);
            Assert.AreEqual(steps < CooldownFrames, longFrame.cooldown);
            Assert.AreEqual(1, longFrame.activations);

            (int steps, float mana, float health, bool cooldown, int activations) Run(bool split)
            {
                using var host = new Host(30, useTimeline: true, useCooldown: true);
                int actor = CreateActor(host);
                var tags = host.GetService<ITagService>();
                var manager = host.GetService<IAbilityWorldService>().EntityManager;
                using var timer = manager.CreateEntityQuery(ComponentType.ReadOnly<GlobalTimer>());
                int Frame() => timer.GetSingleton<GlobalTimer>().Frame;
                var activations = new List<GASAbilityActivatedEvent>();
                host.RegisterEvent<GASAbilityActivatedEvent>(activations.Add);
                var first = RequireQueued(host.RequestActivateAbility(actor, FirstAbility));
                Advance(host);
                AssertSucceeded(first, actor);
                int start = Frame();
                int frames = split ? steps : 1;
                for (int i = 0; i < frames; i++)
                {
                    float elapsed = split ? FixedStep : steps * FixedStep;
                    if (i == frames - 1) elapsed += FixedStep / 2;
                    host.EndFrame(elapsed);
                    if (i == 0) Assert.AreEqual(30, ReadAttribute(host, actor, Mana));
                    Assert.IsTrue(host.TryBeginFrame());
                }
                var count = Frame() - start;
                var mana = ReadAttribute(host, actor, Mana);
                var health = ReadAttribute(host, actor, Health);
                bool cooldown = tags.HasExactTag(actor, CooldownTag);
                // 前一帧的半步不能丢失或提前进位。
                host.EndFrame(FixedStep / 2);
                Assert.IsTrue(host.TryBeginFrame());
                Assert.AreEqual(steps + 1, Frame() - start);
                Assert.AreEqual(mana, ReadAttribute(host, actor, Mana));
                Assert.AreEqual(health, ReadAttribute(host, actor, Health));
                return (count, mana, health, cooldown, activations.Count);
            }
        }
    }
}
