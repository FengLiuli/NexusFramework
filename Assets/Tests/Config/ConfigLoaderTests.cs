using System.IO;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NUnit.Framework;

namespace NexusFramework.GAS.Tests.Config
{
    [TestFixture]
    public class ConfigLoaderTests
    {
        /// <summary>JsonConfigLoader 可加载文件</summary>
        [Test]
        public void JsonLoader_LoadRaw_ReturnsNullForMissing()
        {
            var loader = new JsonConfigLoader();
            Assert.That(loader.LoadRaw("__nonexistent__.json"), Is.Null);
        }

        /// <summary>IConfigLoader 接口——所有方法可调用不抛异常</summary>
        [Test]
        public void IConfigLoader_All_Methods_Accessible()
        {
            IConfigLoader loader = new JsonConfigLoader();
            Assert.DoesNotThrow(() => loader.LoadRaw("x"));
            Assert.DoesNotThrow(() => loader.ParseGameplayEffect("{}"));
            Assert.DoesNotThrow(() => loader.ParseAbility("{}"));
            Assert.DoesNotThrow(() => loader.ParseTagHierarchy("{}"));
            Assert.That(loader.GetAscConfig(0), Is.Null);
            Assert.That(loader.GetAttrSetDef(2), Is.Null);
        }

        public sealed class JsonCue : GameplayCueBase<XParamFloat> { }

        [Test]
        public void JsonLoader_LoadsEffectAndAbilityThroughModel()
        {
            AbilityLogicFactory.Register("test.json.log", typeof(ALDebugLog));
            AbilityLogicFactory.RegisterAbilityLogicParam("test.json.log", typeof(XParamString));
            var model = new ConfigModel();
            var loader = new JsonConfigLoader();
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "{\"GrantedTag\":200, \"DurationFrames\":30}");
                model.LoadEffect(loader, 7, path);
                var effect = model.GetGameplayEffectConfig(7);
                var duration = (ConfDuration)effect[0];
                Assert.That((duration.duration, duration.timeUnit), Is.EqualTo((30, TimeUnit.Frame)));
                Assert.That(((ConfEffectGrantedTags)effect[1]).tags, Is.EqualTo(new[] { 200 }));

                File.WriteAllText(path, "{\"Code\":9,\"Type\":\"test.json.log\",\"Value\":\"ready\"}");
                model.LoadAbility(loader, 9, path);
                var ability = model.GetAbilityConfig(9);
                Assert.That(((ConfAbilityBaseInfo)ability[0]).Code, Is.EqualTo(9));
                var logic = (MCConfAbilityLogic)ability[1];
                Assert.That(logic.AbilityLogicType, Is.EqualTo("test.json.log"));
                Assert.That(((XParamString)logic.Param).Value, Is.EqualTo("ready"));
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void JsonLoader_CreatesCueAndCalculatesMagnitude()
        {
            CueHelper.RegisterCue<JsonCue>("test.json.cue", typeof(XParamFloat));
            GasMmcHelper.RegisterMmc("test.json.scale", typeof(MMCScalableFloat), typeof(MmcParaFloatScale));
            var loader = new JsonConfigLoader();
            var cue = loader.ParseGameplayCue("{\"Type\":\"test.json.cue\",\"Value\":1.5}");
            var runtimeCue = new NexusFramework.GAS.ECS.GameplayCueConfig(CueHelper.GetCueType(cue.CueType), cue.Param);
            Assert.That(((JsonCue)runtimeCue.CreateCue()).Parameter.Value, Is.EqualTo(1.5f));
            var mmc = loader.ParseMmc("{\"Type\":\"test.json.scale\",\"K\":2,\"B\":-1}");
            var runtimeMmc = new NexusFramework.GAS.ECS.MMCConfig
            {
                MmcType = GasMmcHelper.GetMmcType(mmc.MmcType), MmcParameter = mmc.Param
            };
            Assert.That(runtimeMmc.CreateMmc().CalculateMagnitude(null, 4f), Is.EqualTo(7f));
            Assert.That(loader.ParseMmc("{\"Type\":\"test.json.scale\",\"K\":1e99,\"B\":0}").MmcType, Is.Null);
            Assert.That(loader.ParseGameplayCue("{\"Type\":\"test.json.cue\",\"Value\":\"1\"}").CueType, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void JsonReloadPreservesInvalidEntriesAndReplacesValidOnes(bool directory)
        {
            var folder = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var loader = new JsonConfigLoader();
                var model = new ConfigModel();
                AbilityLogicFactory.Register("test.reload.log", typeof(ALDebugLog));
                AbilityLogicFactory.RegisterAbilityLogicParam("test.reload.log", typeof(XParamString));
                var path = Path.Combine(folder, "9.json");
                File.WriteAllText(path, "{\"DurationFrames\":30,\"GrantedTag\":200}");
                model.LoadEffect(loader, 9, path);
                File.WriteAllText(path, "{\"Code\":9,\"Type\":\"test.reload.log\",\"Value\":\"old\"}");
                model.LoadAbility(loader, 9, path);
                var effect = model.GetGameplayEffectConfig(9);
                var ability = model.GetAbilityConfig(9);
                Assert.That(effect, Is.Not.Empty);
                Assert.That(ability, Is.Not.Empty);
                foreach (var invalid in new[] { " ", "{}", "not json",
                             "{\"Code\":10,\"Type\":\"test.reload.log\",\"Value\":\"wrong id\"}",
                             "{\"Code\":9,\"Type\":\"test.reload.log\",\"Value\":\"bad\",\"Cooldown\":{\"GrantedTag\":1}}",
                             "{\"DurationFrames\":45,\"GrantedTags\":[1,1]}",
                             "{\"DurationFrames\":45,\"GrantedTag\":1,\"Modifiers\":[{\"Operation\":\"Add\"}]}" })
                {
                    File.WriteAllText(path, invalid);
                    Reload();
                    Assert.That(model.GetGameplayEffectConfig(9), Is.SameAs(effect));
                    Assert.That(model.GetAbilityConfig(9), Is.SameAs(ability));
                }
                File.WriteAllText(path, "{\"DurationFrames\":45,\"GrantedTag\":200}");
                Reload();
                Assert.That(((ConfDuration)model.GetGameplayEffectConfig(9)[0]).duration, Is.EqualTo(45));
                Assert.That(model.GetAbilityConfig(9), Is.SameAs(ability));
                File.WriteAllText(path, "{\"Code\":9,\"Type\":\"test.reload.log\",\"Value\":\"new\"}");
                Reload();
                var logic = (MCConfAbilityLogic)model.GetAbilityConfig(9)[1];
                Assert.That(((XParamString)logic.Param).Value, Is.EqualTo("new"));
                Assert.That(((ConfDuration)model.GetGameplayEffectConfig(9)[0]).duration, Is.EqualTo(45));

                void Reload()
                {
                    if (directory)
                    {
                        model.LoadEffectsFromDir(loader, folder);
                        model.LoadAbilitiesFromDir(loader, folder);
                    }
                    else
                    {
                        model.LoadEffect(loader, 9, path);
                        model.LoadAbility(loader, 9, path);
                    }
                }
            }
            finally { Directory.Delete(folder, true); }
        }

        [Test]
        public void JsonLoader_RejectsUnknownTypesAndMalformedRows()
        {
            var loader = new JsonConfigLoader();
            AbilityLogicFactory.RegisterAbilityLogicParam("test.json.orphan", typeof(XParamNone));
            Assert.That(loader.ParseAbility("{\"Code\":9,\"Type\":\"test.json.orphan\"}"), Is.Null);
            Assert.That(loader.ParseAbility("{\"Code\":9,\"Type\":\"System.String\"}"), Is.Null);
            Assert.That(loader.ParseGameplayCue("{\"Type\":\"System.String\"}").CueType, Is.Null);
            Assert.That(loader.ParseMmc("{\"Type\":\"System.String\",\"K\":2,\"B\":1}").MmcType, Is.Null);
            foreach (var json in new[] { null, "[]", "{}", "{\"DurationFrames\":0,\"GrantedTag\":1}",
                         "{\"DurationFrames\":1,\"GrantedTag\":2,\"GrantedTag\":3}",
                         "{\"DurationFrames\":1,\"GrantedTag\":2,\"Other\":3}",
                         "{\"DurationFrames\":1,\"GrantedTag\":2} trailing" })
                Assert.That(loader.ParseGameplayEffect(json), Is.Null, json);
        }

        /// <summary>ConfigModel 注册和查询</summary>
        [Test]
        public void ConfigModel_RegisterAndQuery_Works()
        {
            var model = new ConfigModel();
            MockConfigLoader.Populate(model);

            Assert.That(model.GetGameplayEffectConfig(1), Is.Not.Null, "configId=1 应有配置");
            Assert.That(model.GetGameplayEffectConfig(999), Is.Null);
            Assert.That(model.GetAbilityConfig(1), Is.Not.Null, "abilityCode=1 应有配置");
            Assert.That(model.GetAbilityConfig(999), Is.Null);
        }

        /// <summary>后注册覆盖先注册</summary>
        [Test]
        public void ConfigModel_ReRegister_Overrides()
        {
            var model = new ConfigModel();
            MockConfigLoader.Populate(model);

            // 重新注册 configId=1 为空
            model.RegisterEffect(1, null);
            Assert.That(model.GetGameplayEffectConfig(1), Is.Null, "重注册 null 应覆盖原有配置");
        }
    }
}
