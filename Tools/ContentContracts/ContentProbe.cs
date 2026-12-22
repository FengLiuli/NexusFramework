using System;
using System.IO;
using NexusFramework.Config.Demo;
using NexusFramework.ContentPacks;
using UnityEngine;
using static NexusFramework.Config.Demo.LocalContentDemoSample;

public static class ContentProbe
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Check()
    {
        try
        {
            var root = Path.Combine(Application.streamingAssetsPath, "ContentProbe");
            var host = new LocalContentDemoHost(root);
            var catalog = CreateCatalog();
            var bindings = CreateBindings(root);
            Require(host.Start(catalog, DefaultEnabled, bindings).Success, "first start");
            Require(host.Current.ResourceLabel == "Potion", "resource");
            Require(host.Current.DisplayLabels[CorePackId] == "[Patch] Large Potion [DLC] [Local]", "overlay");
            Require(host.Current.Text.Get(CoreTextKey) == "Large Potion", "translation");
            Require(host.Stop().Success, "first stop");
            Stopped();

            // 对隔离工程自己的内容副本注入重复成员，随后恢复用于相同宿主的第二次启动。
            var path = Path.Combine(root, CorePackId, TextKeyTable + ".json");
            var original = File.ReadAllBytes(path);
            string malformed = File.ReadAllText(path).Replace("\"is_void\"", "\"is_void\":true,\"is_void\"");
            try
            {
                File.WriteAllText(path, malformed);
                var failure = host.Start(catalog, DefaultEnabled, bindings);
                Require(!failure.Success && failure.Failures.Count == 1 &&
                    failure.Failures[0].Stage == "Mount" && failure.Failures[0].SourceId == CorePackId &&
                    failure.Failures[0].Message.Contains("LoadFailed"), "duplicate member");
                Stopped();
            }
            finally { File.WriteAllBytes(path, original); }

            Require(host.Start(catalog, new[] { CorePackId }, bindings).Success, "base restart");
            string label = host.Current.DisplayLabels[CorePackId];
            Require(host.ActivePackIds.Count == 1 && host.ActivePackIds[0] == CorePackId &&
                label == "Potion" && host.Current.Text.Get(CoreTextKey) == "Potion",
                "base only, label=" + label);
            Require(host.Stop().Success, "final stop");
            Stopped();
            Debug.Log("NF_CONTENT_PLAYER_OK overlay=LargePotion duplicate=Mount/LoadFailed restart=Potion closed=3");
            Application.Quit(0);

            void Stopped()
            {
                Require(host.Current == null && host.ActivePackIds.Count == 0 && host.State == PackState.Stopped, "active state");
                using var stream = new FileStream(Path.Combine(root, "Potion.txt"),
                    FileMode.Open, FileAccess.Read, FileShare.None);
                Require(stream.Length > 0, "released resource");
            }
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Application.Quit(3);
        }
    }

    private static void Require(bool passed, string stage)
    {
        if (!passed) throw new InvalidOperationException("Content probe failed at " + stage);
    }
}
