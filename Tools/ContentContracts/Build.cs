using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ContentContractBuild
{
    public static void Build()
    {
        const string scene = "Assets/ContentProbe.unity";
        if (!EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene), scene))
            throw new InvalidOperationException("Failed to save the isolated smoke scene.");
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { scene },
            locationPathName = "Player/ContentProbe.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Build failed: " + report.summary.result);
        Debug.Log("NF_CONTENT_BUILD_OK " + PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone));
    }
}
