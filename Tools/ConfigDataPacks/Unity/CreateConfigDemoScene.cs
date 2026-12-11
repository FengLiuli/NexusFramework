using System;
using NexusFramework.Config.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ConfigDemoSceneBuilder
{
    private const string ScenePath = "Assets/ConfigDemo/ConfigDemo.unity";

    public static string Create()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
            return ScenePath;

        // 仅写入新示例场景；加法打开并关闭，不保存用户当前场景或改 Build Settings。
        var original = SceneManager.GetActiveScene();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        try
        {
            SceneManager.SetActiveScene(scene);
            new GameObject("Config Demo").AddComponent<ConfigDemoRunner>();
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save the Config demo scene.");
            return ScenePath;
        }
        finally
        {
            if (original.IsValid() && original.isLoaded) SceneManager.SetActiveScene(original);
            EditorSceneManager.CloseScene(scene, true);
        }
    }
}
