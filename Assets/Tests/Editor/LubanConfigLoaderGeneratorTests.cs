using System.IO;
using System.Reflection;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NexusFramework.GAS.Tests.Editor
{
    using ECS = global::NexusFramework.GAS.ECS;

    /// <summary>通过真实生成类验证表格参数、宿主目录和生成器产物。</summary>
    [TestFixture]
    public class LubanConfigLoaderGeneratorTests
    {
        private const string GeneratedFilePath = "Assets/Demo/Emberheart/GAS/Generated/LubanConfigLoader.cs";

        private static ECS.XParam ReadParameter(string methodName, object row)
        {
            var method = typeof(LubanConfigLoader).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(method, Is.Not.Null);
            return (ECS.XParam)method.Invoke(new LubanConfigLoader(), new[] { row });
        }

        /// <summary>验证真实生成器通过所属目录而非全局注册解析任务、Cue 与嵌套参数。</summary>
        [Test]
        public void GeneratedLoaderResolvesOnlyItsOwnRegistry()
        {
            using var local = new ECS.BattleTypeRegistry();
            using var empty = new ECS.BattleTypeRegistry();
            local.Tasks.Register(nameof(ECS.TaskDebug), typeof(ECS.TaskDebug), typeof(ECS.XParamString));
            local.Cues.Register(nameof(ECS.CueLog), typeof(ECS.CueLog), typeof(ECS.XParamString));
            var task = new cfg.TaskDebug(Luban.SimpleJSON.JSON.Parse("{\"Param\":{\"Value\":\"local-task\"}}"));
            var cue = new cfg.CueLog(Luban.SimpleJSON.JSON.Parse("{\"Param\":{\"Value\":\"local-cue\"}}"));
            var loader = new LubanConfigLoader(local);
            var missing = new LubanConfigLoader(empty);
            var taskMethod = typeof(LubanConfigLoader).GetMethod("CreateAbilityTaskParam", BindingFlags.NonPublic | BindingFlags.Instance);
            var cueMethod = typeof(LubanConfigLoader).GetMethod("CreateCueParam", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(((ECS.XParamString)taskMethod.Invoke(loader, new object[] { task })).Value, Is.EqualTo("local-task"));
            Assert.That(((ECS.XParamString)cueMethod.Invoke(loader, new object[] { cue })).Value, Is.EqualTo("local-cue"));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("LubanConfigLoader.*AbilityTask 'TaskDebug'"));
            Assert.That(taskMethod.Invoke(missing, new object[] { task }), Is.Null);
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("LubanConfigLoader.*Cue 'CueLog'"));
            Assert.That(cueMethod.Invoke(missing, new object[] { cue }), Is.Null);
            Assert.That(((ECS.XParamString)taskMethod.Invoke(loader, new object[] { task })).Value, Is.EqualTo("local-task"));
        }

        [Test]
        public void GeneratedMmcBridgeExecutesConfiguredScaleAndOffset()
        {
            var row = new cfg.MMCScalableFloat(Luban.SimpleJSON.JSON.Parse("{\"Param\":{\"K\":2.5,\"B\":-3}}"));
            var name = row.GetType().Name;
            var previousType = ECS.GasMmcHelper.GetMmcType(name);
            var previousParam = ECS.GasMmcHelper.GetMmcParamType(name);
            try
            {
                ECS.GasMmcHelper.RegisterMmc(name, typeof(ECS.MMCScalableFloat), typeof(ECS.MmcParaFloatScale));
                var config = new ECS.MMCConfig
                {
                    MmcType = ECS.GasMmcHelper.GetMmcType(name),
                    MmcParameter = ReadParameter("CreateMmcParam", row)
                };
                Assert.That(config.CreateMmc().CalculateMagnitude(default, 8f), Is.EqualTo(17f));
            }
            finally { ECS.GasMmcHelper.RegisterMmc(name, previousType, previousParam); }
        }

        [Test]
        public void GeneratedTaskBridgeExecutesNestedStringAndRejectsWrongShape()
        {
            var row = new cfg.TaskDebug(Luban.SimpleJSON.JSON.Parse("{\"Param\":{\"Value\":\"task-probe\"}}"));
            var name = row.GetType().Name;
            var previous = ECS.AbilityLogicFactory.GetAbilityTaskParamType(name);
            try
            {
                ECS.AbilityLogicFactory.RegisterAbilityTaskParam(name, typeof(ECS.XParamString));
                var task = new ECS.TaskDebug(null);
                task.InitParameters(ReadParameter("CreateAbilityTaskParam", row));
                UnityEngine.TestTools.LogAssert.Expect(LogType.Log, new System.Text.RegularExpressions.Regex("7: task-probe$"));
                task.Begin(7);
                ECS.AbilityLogicFactory.RegisterAbilityTaskParam(name, typeof(ECS.XParamEffectIDs));
                UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("XParamFiller.*IDs"));
                Assert.That(ReadParameter("CreateAbilityTaskParam", row), Is.Null);
            }
            finally { ECS.AbilityLogicFactory.RegisterAbilityTaskParam(name, previous); }
        }

        [Test]
        public void GeneratedCueBridgePlaysNestedMessage()
        {
            var row = new cfg.CueLog(Luban.SimpleJSON.JSON.Parse("{\"Param\":{\"Value\":\"cue-probe\"}}"));
            ECS.CueHelper.RegisterCue<ECS.CueLog>(nameof(ECS.CueLog), typeof(ECS.XParamString));
            var cue = new ECS.CueLog();
            cue.InitParameters(ReadParameter("CreateCueParam", row));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Log, new System.Text.RegularExpressions.Regex("Msg:cue-probe$"));
            cue.OnPreview(null, 1, 0, 2);
        }

        [Test]
        public void GeneratedAbilityBridgeReadsNestedEffectIds()
        {
            var logic = new cfg.ALApplyEffect(Luban.SimpleJSON.JSON.Parse("{\"Param\":{\"IDs\":[17,23]}}"));
            var name = logic.GetType().Name;
            var previous = NexusFramework.GAS.ECS.AbilityLogicFactory.GetAbilityLogicParamType(name);
            try
            {
                NexusFramework.GAS.ECS.AbilityLogicFactory.RegisterAbilityLogicParam(name, typeof(NexusFramework.GAS.ECS.XParamEffectIDs));
                var method = typeof(LubanConfigLoader).GetMethod("CreateAbilityLogicParam",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.That(method, Is.Not.Null);
                var param = (NexusFramework.GAS.ECS.XParamEffectIDs)method.Invoke(new LubanConfigLoader(), new object[] { logic });
                Assert.That(param.IDs, Is.EqualTo(new[] { 17, 23 }));
            }
            finally { NexusFramework.GAS.ECS.AbilityLogicFactory.RegisterAbilityLogicParam(name, previous); }
        }

        /// <summary>
        /// 执行生成器不抛异常
        /// </summary>
        [Test]
        public void Generator_Execute_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => LubanConfigLoaderGenerator.Generate());
        }

        /// <summary>
        /// 执行后输出文件存在且非空
        /// </summary>
        [Test]
        public void Generator_OutputFile_ExistsAndNotEmpty()
        {
            LubanConfigLoaderGenerator.Generate();
            var fullPath = Path.GetFullPath(GeneratedFilePath);
            Assert.That(File.Exists(fullPath), Is.True, "生成文件应存在");
            var content = File.ReadAllText(fullPath);
            Assert.That(content, Is.Not.Empty, "生成文件不应为空");
        }

        /// <summary>
        /// 生成的 LubanConfigLoader 可实例化
        /// </summary>
        [Test]
        public void Generated_Loader_CanInstantiate()
        {
            var loader = new LubanConfigLoader();
            Assert.That(loader, Is.Not.Null);
            Assert.That(loader.Initialized, Is.False, "新实例 Initialized 应为 false");
        }

        /// <summary>
        /// 不存在的 ID 返回 null 不抛异常
        /// </summary>
        [Test]
        public void GetEffectConfig_UnknownId_ReturnsNull()
        {
            var result = new LubanConfigLoader().GetEffectConfig(99999);
            Assert.That(result, Is.Null);
        }

        /// <summary>
        /// 不存在的 Ability ID 返回 null 不抛异常
        /// </summary>
        [Test]
        public void GetAbilityConfig_UnknownId_ReturnsNull()
        {
            var result = new LubanConfigLoader().GetAbilityConfig(99999);
            Assert.That(result, Is.Null);
        }

        /// <summary>
        /// 不存在的 Cue ID 返回 null 不抛异常
        /// </summary>
        [Test]
        public void GetCueConfig_UnknownId_ReturnsDefault()
        {
            var result = new LubanConfigLoader().GetCueConfig(99999);
            Assert.That(result, Is.Null);
        }

        /// <summary>
        /// 生成的代码中 LoadTablesForEditor 只依赖 string 参数，不依赖 GASSettingAsset
        /// </summary>
        [Test]
        public void LoadTablesForEditor_Signature_NoAssetDependency()
        {
            var method = typeof(LubanConfigLoader).GetMethod(
                "LoadTablesForEditor",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string) },
                null);
            Assert.That(method, Is.Not.Null,
                "LoadTablesForEditor(string jsonDir) 应存在且只接受一个 string 参数");
        }

        /// <summary>
        /// GetTagHierarchyData 不抛异常（编译期验证——只要编译通过就正确）
        /// </summary>
        [Test]
        public void GetTagHierarchyData_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => new LubanConfigLoader().GetTagHierarchyData());
        }
    }
}
