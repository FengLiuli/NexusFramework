#if UNITY_EDITOR
using System.Collections;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NexusFramework.Config.Demo.Tests
{
    public sealed class ConfigDemoPlayModeTests
    {
        [UnityTest]
        public IEnumerator GeneratedMultisourceDemoSceneReportsValuesAndDiagnostics()
        {
            LogAssert.Expect(LogType.Log, new Regex("NF_CONFIG_DEMO_PASS .*AlreadyRegistered.*WrongRowType"));
            const string path = "Assets/ConfigDemo/ConfigDemo.unity";
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Additive));
            var scene = SceneManager.GetSceneByPath(path);
            Assert.That(scene.isLoaded, Is.True);
            yield return null;
            yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
#endif
