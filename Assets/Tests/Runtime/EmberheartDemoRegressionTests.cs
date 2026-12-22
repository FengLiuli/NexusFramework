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
    /// <summary>通过 Emberheart 场景与真实表格验证技能、控制和角色初始化。</summary>
    public sealed class EmberheartDemoRegressionTests
    {
        [UnityTest]
        public IEnumerator FireballPublishesSelfDamageAndManaCostInEmberheartScene()
        {
            yield return new EnterPlayMode();
            yield return VerifyFireballInPlayMode();
            yield return new ExitPlayMode();
        }

        // 日志闭包不能跨 EnterPlayMode 的域重载。
        private static IEnumerator VerifyFireballInPlayMode()
        {

            const string scenePath = "Assets/Demo/Scenes/EmberheartDemo.unity";
            var logs = new List<string>();
            void Capture(string message, string stack, LogType type) => logs.Add(message);
            Application.logMessageReceived += Capture;
            try
            {
                var load = EditorSceneManager.LoadSceneAsyncInPlayMode(scenePath,
                    new LoadSceneParameters(LoadSceneMode.Additive));
                while (!load.isDone) yield return null;
                var scene = SceneManager.GetSceneByPath(scenePath);
                Assert.That(scene.isLoaded, Is.True);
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
        }

        private sealed class TableHost : GASArchitecture
        {
            protected override void OnInit()
            {
                base.OnInit();
                DemoTableAbilities.Register();
                var loader = new NexusFramework.GAS.Config.LubanConfigLoader();
                loader.LoadTablesForEditor(Application.dataPath + "/Demo/DataGenerated/Luban/Json/GAS");
                NexusFramework.GAS.Config.RequiredBattleTables.RegisterRequiredActor(loader, GetModel<Models.ConfigModel>(), 0);
            }
        }

        /// <summary>验证真实表格定义的零号角色、位置和朝向技能，并拒绝未知非零角色。</summary>
        [Test]
        public void TableAscGrantsMovementAndPublishesConfiguredState()
        {
            var view = new GameObject("Table actor");
            try
            {
                using var host = new TableHost();
                host.Initialize();
                var model = host.GetModel<Models.ConfigModel>();
                var asc = model.GetAscConfig(0).Value;
                Assert.That(asc.AbilityIds, Does.Contain(1001));
                var hp = model.GetAttrSetDef(2).Value.Attributes.Single(a => a.Code == 1);
                Assert.That(hp.UseMinValue && hp.UseMaxValue, Is.True);
                Assert.That((hp.MinValue, hp.MaxValue), Is.EqualTo((0f, 999f)));
                const string type = "test:table/actor";
                Assert.That(host.GetService<ICarrierService>().RegisterType(type), Is.Positive);
                Assert.That(host.TryBeginFrame(), Is.True);
                var actor = Publish(host.RequestCreateGASCarrier(type, 0, view));
                Assert.That(host.TryGetGASLevel(actor, out var level) && level == 3, Is.True);
                Assert.That(host.GetService<ITagService>().HasExactTag(actor, "Ability"), Is.True);
                Assert.That(host.TryGetAttribute(actor, 2, 1, out var value), Is.True);
                Assert.That(value, Is.EqualTo(100f));
                view.transform.position = Vector3.one;
                Publish(host.RequestActivateAbility(actor, 1001));
                Assert.That(view.transform.position, Is.EqualTo(Vector3.zero));
                Publish(host.RequestActivateAbility(actor, 1002, new XParamVector3(Vector3.right)));
                Assert.That(view.transform.position, Is.EqualTo(Vector3.right));
                Publish(host.RequestActivateAbility(actor, 1003, new XParamFloat(90f)));
                Assert.That(Vector3.Distance(view.transform.forward, Vector3.right), Is.LessThan(0.001f));
                var carriers = host.GetService<ICarrierService>();
                var before = carriers.TotalCarrierCount;
                Assert.That(host.RequestCreateGASCarrier(type, 999999).State, Is.EqualTo(CarrierBatchState.Rejected));
                host.EndFrame(Time.fixedDeltaTime);
                Assert.That(host.TryBeginFrame(), Is.True);
                Assert.That(carriers.TotalCarrierCount, Is.EqualTo(before));
                Assert.That(host.TryGetGASLevel(actor, out level) && level == 3, Is.True);

                int Publish(CarrierBatchResult request)
                {
                    Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
                    host.EndFrame(Time.fixedDeltaTime);
                    Assert.That(host.TryBeginFrame(), Is.True);
                    Assert.That(request.Receipt.Results.Select(r => r.Status), Is.All.EqualTo(CarrierOperationStatus.Succeeded));
                    return request.Receipt.Results[0].CarrierId;
                }
            }
            finally { Object.DestroyImmediate(view); }
        }

        [TestCase(1001, 30, "Cooldown")]
        [TestCase(1002, 20, "CooldownHeal")]
        [TestCase(1003, 40, "CooldownPoisonStrike")]
        [TestCase(1004, 60, "CooldownPowerBuff")]
        public void DemoAbilityCanReactivateAfterCooldown(int code, int duration, string tag)
        {
            using var host = new DemoGameArchitecture();
            host.Initialize();
            const string type = "test:demo/actor";
            Assert.That(host.GetService<ICarrierService>().RegisterType(type), Is.Positive);
            Assert.That(host.TryBeginFrame(), Is.True);
            var actor = Publish(host.RequestCreateGASCarrier(type), 0f).Results[0].CarrierId;
            Publish(host.RequestAttributeSet(actor, 1, new[]
            {
                new BattleAttributeDefinition(1, 500f, 0f, 9999f),
                new BattleAttributeDefinition(2, 200f, 0f, 9999f),
                new BattleAttributeDefinition(3, 30f, 0f, 9999f)
            }), 0f);
            Publish(host.RequestGrantAbility(actor, code), 0f);
            var activations = new List<GASAbilityActivatedEvent>();
            host.RegisterEvent<GASAbilityActivatedEvent>(activations.Add);
            var tags = host.GetService<ITagService>();
            Publish(host.RequestActivateAbility(actor, code), Time.fixedDeltaTime);
            Assert.That(activations, Has.Count.EqualTo(1));
            var started = tags.HasExactTag(actor, tag);
            Publish(host.RequestActivateAbility(actor, code), Time.fixedDeltaTime);
            Assert.That(activations, Has.Count.EqualTo(1));
            for (var i = 0; i < duration + 2; i++) Advance(Time.fixedDeltaTime);
            Assert.That(tags.HasExactTag(actor, tag), Is.False);
            Publish(host.RequestActivateAbility(actor, code), Time.fixedDeltaTime);
            Assert.That(activations, Has.Count.EqualTo(2));
            Assert.That(started, Is.True);
            Assert.That(tags.HasExactTag(actor, tag), Is.True);
            if (code == 1001)
            {
                Assert.That(host.TryGetAttribute(actor, 1, 2, out var mp), Is.True);
                Assert.That(mp, Is.EqualTo(140f));
            }

            CarrierBatchReceipt Publish(CarrierBatchResult request, float elapsed)
            {
                Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
                Advance(elapsed);
                Assert.That(request.Receipt.Results.All(item => item.Success), Is.True);
                return request.Receipt;
            }

            void Advance(float elapsed)
            {
                host.EndFrame(elapsed);
                Assert.That(host.TryBeginFrame(), Is.True);
            }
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
