using System.IO;
using NexusFramework.GAS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NexusFramework.GAS.Tests.Editor
{
    [TestFixture]
    public class EditorWorkflowTests
    {
        private const string PROJ_ROOT = "Assets/Settings/GASSetting.asset";

        /// <summary>LoadOrCreate 返回有效资产</summary>
        [Test]
        public void SettingAsset_LoadOrCreate_ReturnsValid()
        {
            var asset = GASSettingAsset.LoadOrCreate();
            Assert.That(asset, Is.Not.Null);
            Assert.That(asset.TableOutputPath, Is.Not.Null.And.Not.Empty);
            Assert.That(asset.ConfigProjectPath, Is.Not.Null.And.Not.Empty);

            // 验证路径非空即可，用户可自定义路径
            Assert.That(asset.TableOutputPath, Is.Not.Null.And.Not.Empty);
            Assert.That(asset.ConfigProjectPath, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void DefaultExportUsesDemoTableAndJsonDirectories()
        {
            var settings = ScriptableObject.CreateInstance<GASSettingAsset>();
            try
            {
                Assert.That(File.Exists(settings.FullGenBatPath()), Is.True, settings.FullGenBatPath());
                Assert.That(settings.TableOutputPath, Is.EqualTo("Assets/Demo/DataGenerated/Luban/Json/GAS"));
            }
            finally { Object.DestroyImmediate(settings); }
        }

#if UNITY_EDITOR_WIN
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator EditorExportRejectsOverlapAndAllowsRetryAfterFailure()
        {
            var run = typeof(GASSettingAsset).GetMethod("RunFromEditor",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(run, Is.Not.Null);
            var root = Path.Combine(Path.GetTempPath(), "NF async " + System.Guid.NewGuid().ToString("N"));
            var settings = ScriptableObject.CreateInstance<GASSettingAsset>();
            var exits = new System.Collections.Generic.List<string>();
            void Record(string message, string trace, LogType type)
            {
                if (message.StartsWith("[NF.GAS] Luban gen.bat exited with code:")) exits.Add(message);
            }
            Application.logMessageReceived += Record;
            try
            {
                Directory.CreateDirectory(root);
                settings.ConfigProjectPath = root;
                settings.TableOutputPath = Path.Combine(root, "output");
                File.WriteAllText(Path.Combine(root, "gen.bat"),
                    "@echo off\r\necho start>>runs.txt\r\nif exist runs.ok (mkdir \"%~1\" & exit /b 0)\r\necho retry>runs.ok\r\nexit /b 17\r\n");
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, "[NF.GAS] Export already running.");
                UnityEngine.TestTools.LogAssert.Expect(LogType.Error,
                    new System.Text.RegularExpressions.Regex("gen.bat exited with code: 17"));
                run.Invoke(settings, null);
                run.Invoke(settings, null);
                var deadline = EditorApplication.timeSinceStartup + 30;
                while (exits.Count == 0 && EditorApplication.timeSinceStartup < deadline) yield return null;
                Assert.That(exits, Has.Count.EqualTo(1));
                Assert.That(Directory.Exists(settings.TableOutputPath), Is.False);
                run.Invoke(settings, null);
                while (exits.Count == 1 && EditorApplication.timeSinceStartup < deadline) yield return null;
                Assert.That(exits, Has.Count.EqualTo(2));
                Assert.That(exits[1], Does.EndWith("code: 0"));
                Assert.That(Directory.Exists(settings.TableOutputPath), Is.True);
                Assert.That(File.ReadAllLines(Path.Combine(root, "runs.txt")), Has.Length.EqualTo(2));
            }
            finally
            {
                Application.logMessageReceived -= Record;
                Object.DestroyImmediate(settings);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [TestCase(0)]
        [TestCase(17)]
        public void ExportPropagatesExitCodeAndPreservesCustomPath(int code)
        {
            var root = Path.Combine(Path.GetTempPath(), "NF export & " + System.Guid.NewGuid().ToString("N"));
            var settings = ScriptableObject.CreateInstance<GASSettingAsset>();
            try
            {
                Directory.CreateDirectory(root);
                settings.ConfigProjectPath = root;
                settings.TableOutputPath = Path.Combine(root, "custom & data");
                File.WriteAllText(Path.Combine(root, "gen.bat"),
                    "@echo off\r\nfor /L %%i in (1,1,1024) do (echo stdout-%%i & echo stderr-%%i 1>&2)\r\nmkdir \"%~1\"\r\nexit /b " + code + "\r\n");
                if (code != 0)
                    UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("gen.bat exited with code: 17"));
                settings.RunGenBat();
                Assert.That(Directory.Exists(settings.TableOutputPath), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(settings);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
#endif

        /// <summary>Settings 窗口可正常创建和关闭</summary>
        [Test]
        public void SettingsWindow_Opens_WithoutError()
        {
            var window = EditorWindow.GetWindow<GASSettingsWindow>(false, "Test");
            Assert.That(window, Is.Not.Null);
            window.Close();
        }
    }
}
