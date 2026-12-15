using NexusFramework;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NexusFramework.GAS.Services;
using NUnit.Framework;

namespace NexusFramework.GAS.Tests.Config
{
    /// <summary>验证配置入口与生产战斗宿主之间的装配和发布。</summary>
    [TestFixture]
    public class ConfigWorkflowTests
    {
        /// <summary>
        /// 完整工作流模拟：JSON → IConfigLoader.Parse → ConfigModel.Register → Service 查询
        /// </summary>
        [Test]
        public void FullWorkflow_JsonToModelToService()
        {
            var arch = new TestArchitecture();
            arch.Initialize();
            arch.GetService<ICarrierService>().RegisterType("TestUnit");

            var model = arch.GetModel<ConfigModel>();
            // 使用 JsonConfigLoader 验证 JSON 解析链路
            var loader = new JsonConfigLoader();

            // 模拟 gen.bat 产出的 JSON 标签层级数据
            var tagJson = "{\"Code\":0,\"Name\":\"Root\",\"Children\":[10,20]}";
            var tagData = loader.ParseTagHierarchy(tagJson);
            model.RegisterTagHierarchy(tagData);
            Assert.That(model.GetTagHierarchy().Tags, Is.Not.Null, "标签层级应成功载入");

            // 验证 ConfigModel 已通过 TestArchitecture.OnInit 预填充了测试数据
            var geConfig = model.GetGameplayEffectConfig(2);
            Assert.That(geConfig, Is.Not.Null, "持续 GE 配置应已就绪");

            // 验证 Service 能通过 Model 查询到
            var source = arch.CreateGASCarrier("TestUnit");
            var target = arch.CreateGASCarrier("TestUnit");
            Assert.DoesNotThrow(() =>
            {
                arch.GetService<EffectService>().ApplyEffect(configId: 2, target: target, source: source);
            });

            arch.Dispose();
        }

        private sealed class JsonHost : GASArchitecture
        {
            protected override void OnInit()
            {
                base.OnInit();
                this.GetModel<ConfigModel>().RegisterTagHierarchy(new TagHierarchyData
                {
                    Tags = new[] { new TagNode { Code = 200, Name = "test.json.cooldown" } }
                });
            }
        }

        /// <summary>使用生产宿主的 JSON 目录解析并执行缩放、费用和冷却。</summary>
        [Test]
        public void JsonComponentsApplyMagnitudeAndChargeAbilityWithCooldown()
        {
            using var host = new JsonHost();
            host.Initialize();
            var model = host.GetModel<ConfigModel>();
            var loader = host.GetUtility<IConfigLoader>();
            host.BattleTypes.Mmcs.Register("test.json.scale", typeof(MMCScalableFloat), typeof(MmcParaFloatScale));
            host.BattleTypes.Abilities.Register("test.json.cast", typeof(Runtime.ProductionGASRegressionTests.ImmediateCostLogic), typeof(XParamNone));
            var effect = loader.ParseGameplayEffect(@"{""Modifiers"":[{""AttrSetCode"":1,""AttrCode"":2,
                ""Operation"":""Add"",""Magnitude"":4,""MMC"":{""Type"":""test.json.scale"",""K"":2,""B"":-1}}]}");
            var ability = loader.ParseAbility(@"{""Code"":9,""Type"":""test.json.cast"",""Level"":1,
                ""Cost"":{""Modifiers"":[{""AttrSetCode"":1,""AttrCode"":2,""Operation"":""Minus"",""Magnitude"":5}]},
                ""Cooldown"":{""DurationFrames"":30,""GrantedTags"":[200]}}");
            Assert.That(effect, Is.Not.Empty);
            Assert.That(ability, Is.Not.Empty);
            model.RegisterEffect(7, effect);
            model.RegisterAbility(9, ability);
            const string type = "test:json/actor";
            Assert.That(host.GetService<ICarrierService>().RegisterType(type), Is.Positive);
            var attributes = new[] { new BattleAttributeDefinition(2, 20f, 0f, 100f) };
            Assert.That(host.GetService<BattleRuntime>().RegisterAttributeSet(1, attributes), Is.True);
            Assert.That(host.TryBeginFrame(), Is.True);
            var actor = Publish(host.RequestCreateGASCarrier(type));
            Publish(host.RequestAttributeSet(actor, 1, attributes));
            Publish(host.RequestApplyEffect(7, actor, actor));
            Assert.That(host.TryGetAttribute(actor, 1, 2, out var mana), Is.True);
            Assert.That(mana, Is.EqualTo(27f));
            Publish(host.RequestGrantAbility(actor, 9));
            Publish(host.RequestActivateAbility(actor, 9));
            Assert.That(host.TryGetAttribute(actor, 1, 2, out mana), Is.True);
            Assert.That(mana, Is.EqualTo(22f));
            Assert.That(host.GetService<ITagService>().HasExactTag(actor, "test.json.cooldown"), Is.True);

            int Publish(CarrierBatchResult request)
            {
                Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
                host.EndFrame(UnityEngine.Time.fixedDeltaTime);
                Assert.That(host.TryBeginFrame(), Is.True);
                Assert.That(request.Receipt.Results[0].Success, Is.True);
                return request.Receipt.Results[0].CarrierId;
            }
        }

        /// <summary>后加载的数据覆盖先加载的（Mod 覆盖模式）</summary>
        [Test]
        public void LateRegistered_Data_Overrides_Early()
        {
            var arch = new TestArchitecture();
            arch.Initialize();

            var model = arch.GetModel<ConfigModel>();

            // 基表已通过 OnInit 预填 configId=1（瞬时 GE）
            var baseConfig = model.GetGameplayEffectConfig(1);
            Assert.That(baseConfig, Is.Not.Null);
            Assert.That(baseConfig.Length, Is.EqualTo(1), "base 包 configId=1 有 1 个组件");

            // Mod 在运行时动态注册，覆盖 configId=1
            model.RegisterEffect(1, null);
            Assert.That(model.GetGameplayEffectConfig(1), Is.Null, "Mod 覆盖为 null 后查询应返回 null");

            arch.Dispose();
        }

        /// <summary>未知配置 ID 返回 null，不抛异常</summary>
        [Test]
        public void UnknownConfigId_ReturnsNull()
        {
            var arch = new TestArchitecture();
            arch.Initialize();

            var model = arch.GetModel<ConfigModel>();
            Assert.That(model.GetGameplayEffectConfig(99999), Is.Null);
            Assert.That(model.GetAbilityConfig(99999), Is.Null);
            Assert.That(model.GetGameplayCueConfig(99999).CueType, Is.Null);

            arch.Dispose();
        }
    }
}
