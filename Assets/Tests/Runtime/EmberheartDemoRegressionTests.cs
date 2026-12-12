using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.Demo;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NexusFramework.GAS.Tests.Runtime
{
    public sealed class EmberheartDemoRegressionTests
    {
        [UnityTest]
        public IEnumerator FireballPublishesSelfDamageAndManaCostInEmberheartScene()
        {
            yield return new EnterPlayMode();

            const string scenePath = "Assets/Demo/Scenes/EmberheartDemo.unity";
            var logs = new List<string>();
            void Capture(string message, string stack, LogType type) => logs.Add(message);
            Application.logMessageReceived += Capture;
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(scenePath,
                    new LoadSceneParameters(LoadSceneMode.Additive));
                var scene = SceneManager.GetSceneByPath(scenePath);
                var demo = scene.GetRootGameObjects().Select(root => root.GetComponentInChildren<DemoSceneManager>())
                    .Single(manager => manager != null);
                var deadline = Time.realtimeSinceStartup + 10f;
                while (!logs.Any(line => line.StartsWith("[Demo] Demo ready!")) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(logs.Any(line => line.StartsWith("[Demo] Demo ready!")), Is.True);

                var emptyParameters = logs.Count(line => line.Contains("[NF.GAS]") && line.Contains("参数为空"));
                demo.SimulateF1();
                AssertStatus(logs, demo, 500, 200);
                logs.Clear();

                demo.SimulateQ();
                deadline = Time.realtimeSinceStartup + 10f;
                var hpEvent = $"[Demo] {demo.playerName} HP: 500 → 450";
                while (!logs.Contains(hpEvent) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                // 再跨一个发布机会，避免用调用当帧的快照验证扣费或事件次数。
                yield return null;
                yield return null;
                demo.SimulateF1();

                Assert.That(logs.Count(line => line == "[Demo] Skill #1001 requested."), Is.EqualTo(1));
                Assert.That(logs.Count(line => line == "[Demo] ✓ Fireball"), Is.EqualTo(1));
                Assert.That(logs.Count(line => line == hpEvent), Is.EqualTo(1));
                Assert.That(logs.Any(line => line.StartsWith($"[Demo] {demo.enemyName} HP:")), Is.False);
                AssertStatus(logs, demo, 450, 170);
                Assert.That(logs.Count(line => line == $"[Demo] {demo.playerName} MP: 200 → 170"), Is.EqualTo(1));
                Assert.That(emptyParameters, Is.Zero);
                yield return SceneManager.UnloadSceneAsync(scene);
            }
            finally
            {
                Application.logMessageReceived -= Capture;
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void FireballDoesNotActivateWhenManaIsBelowConfiguredCost()
        {
            using var host = new DemoGameArchitecture();
            host.Initialize();
            Assert.That(host.GetService<ICarrierService>().RegisterType("test:demo/actor"), Is.Positive);
            Assert.That(host.TryBeginFrame(), Is.True);
            var actor = Publish(host.RequestCreateGASCarrier("test:demo/actor"), 0f).Results[0].CarrierId;
            Publish(host.RequestAttributeSet(actor, 1, new[]
            {
                new BattleAttributeDefinition(1, 500f, 0f, 9999f),
                new BattleAttributeDefinition(2, 29f, 0f, 9999f)
            }), 0f);
            Publish(host.RequestGrantAbility(actor, 1001), 0f);

            var activations = new List<GASAbilityActivatedEvent>();
            var changes = new List<GASAttributeChangedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activations.Add);
            host.RegisterEvent<GASAttributeChangedEvent>(changes.Add);
            Publish(host.RequestActivateAbility(actor, 1001), Time.fixedDeltaTime);
            Advance(Time.fixedDeltaTime);

            Assert.That(activations, Is.Empty);
            Assert.That(changes, Is.Empty);
            Assert.That(host.TryGetAttribute(actor, 1, 1, out var hp), Is.True);
            Assert.That(hp, Is.EqualTo(500f));
            Assert.That(host.TryGetAttribute(actor, 1, 2, out var mp), Is.True);
            Assert.That(mp, Is.EqualTo(29f));

            CarrierBatchReceipt Publish(CarrierBatchResult request, float elapsed)
            {
                Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
                Advance(elapsed);
                Assert.That(request.Receipt.IsCompleted, Is.True);
                Assert.That(request.Receipt.Results.Select(item => item.Status),
                    Is.All.EqualTo(CarrierOperationStatus.Succeeded));
                return request.Receipt;
            }

            void Advance(float elapsed)
            {
                host.EndFrame(elapsed);
                Assert.That(host.TryBeginFrame(), Is.True);
            }
        }

        private static void AssertStatus(List<string> logs, DemoSceneManager demo, int hp, int mp)
        {
            var player = $"[Demo] {demo.playerName}: HP={hp}/500 MP={mp}/200 ";
            Assert.That(logs.Any(line => line.StartsWith(player)), Is.True, string.Join("\n", logs));
            Assert.That(logs.Contains($"[Demo] {demo.enemyName}: HP=500/500"), Is.True);
        }
    }
}
