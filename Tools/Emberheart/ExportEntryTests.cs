using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NexusFramework.GAS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

// Copied only to the isolated verification project. The runner records the button's
// repaint bounds and successful Refresh calls in that copy of the editor assembly.
public sealed class ExportEntryTests
{
    private const string Menu = "NF.GAS/导出 Luban JSON 表";
    private const string Settings = "NF.GAS/Settings";

    [UnityTest] public IEnumerator MenuExportsAndRejectsReentry() => Check(false, true);
    [UnityTest] public IEnumerator MenuFailureDoesNotRefresh() => Check(false, false);
    [UnityTest] public IEnumerator WindowExportsAndRejectsReentry() => Check(true, true);
    [UnityTest] public IEnumerator WindowFailureDoesNotRefresh() => Check(true, false);

    private static IEnumerator Check(bool window, bool valid)
    {
        Assert.IsTrue(File.Exists("Probe/isolated.marker"));
        var settings = GASSettingAsset.LoadOrCreate();
        var original = (settings.ConfigProjectPath, settings.TableOutputPath, settings.LubanConfigLoaderOutputPath);
        var output = "Probe/Output " + Guid.NewGuid().ToString("N");
        var path = valid ? "Probe/Work/Good Path" : "Probe/Work/Bad Path";
        var custom = "Probe/Keep my bridge.cs";
        var trace = new List<string>();
        void Observe(string message, string stack, LogType type)
        {
            if (message.StartsWith("[NF.GAS]") || message.StartsWith("NF_EXPORT_REFRESH"))
                trace.Add(message);
        }
        GASSettingsWindow editor = null;
        Application.logMessageReceived += Observe;
        try
        {
            settings.ConfigProjectPath = path;
            settings.TableOutputPath = output;
            settings.LubanConfigLoaderOutputPath = custom;
            Assert.IsTrue(File.Exists(settings.FullGenBatPath()));
            Vector2 position = default;
            if (window)
            {
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(Settings));
                editor = EditorWindow.GetWindow<GASSettingsWindow>();
                editor.position = new Rect(50, 50, 700, 520);
                editor.wantsMouseMove = true;
                editor.Focus();
                yield return null;
                for (var i = 0; i < 32 && editor.ProbeBounds.height == 0; i++)
                {
                    editor.Repaint();
                    yield return null;
                }
                Assert.Greater(editor.ProbeBounds.height, 0, "Window did not receive a repaint");
                position = editor.ProbeBounds.center;
                editor.ObservedMouse = null;
                editor.SendEvent(new Event { type = EventType.MouseMove, mousePosition = position });
                if (editor.ObservedMouse.HasValue)
                    position += position - editor.ObservedMouse.Value;
                Debug.Log($"NF_BUTTON target={position} bounds={editor.ProbeBounds} window={editor.position}");
            }
            if (!valid) LogAssert.Expect(LogType.Error, new Regex(@"Luban gen.bat exited with code: -?[1-9]"));
            void Invoke()
            {
                if (!window)
                {
                    Assert.IsTrue(EditorApplication.ExecuteMenuItem(Menu));
                    return;
                }
                editor.SendEvent(new Event { type = EventType.MouseDown, mousePosition = position, button = 0, clickCount = 1 });
                editor.SendEvent(new Event { type = EventType.MouseUp, mousePosition = position, button = 0, clickCount = 1 });
            }
            Invoke();
            Invoke();
            if (window) Assert.IsTrue(trace.Any(m => m.Contains("already running")), "Button did not receive both clicks");
            int updates = 0;
            var deadline = EditorApplication.timeSinceStartup + 80;
            while (!trace.Any(m => m.Contains("exited with code")))
            {
                Assert.Less(EditorApplication.timeSinceStartup, deadline, "No process completion in 80 seconds");
                updates++;
                yield return null;
            }
            yield return null;
            Assert.Greater(updates, 0);
            Assert.AreEqual(1, trace.Count(m => m.Contains("already running")));
            Assert.AreEqual(1, trace.Count(m => m.Contains("exited with code")));
            Assert.AreEqual(valid ? 1 : 0, trace.Count(m => m.StartsWith("NF_EXPORT_REFRESH")));
            Assert.AreEqual(valid, trace.Any(m => m.EndsWith("code: 0")));
            Assert.AreEqual(valid, File.Exists(Path.Combine(output, "exgas_tbasc.json")));
            Assert.AreEqual((path, output, custom),
                (settings.ConfigProjectPath, settings.TableOutputPath, settings.LubanConfigLoaderOutputPath));
            Debug.Log($"NF_EXPORT window={window} valid={valid} updates={updates} duplicate=1 refresh={(valid ? 1 : 0)}");
        }
        finally
        {
            Application.logMessageReceived -= Observe;
            if (editor != null) editor.Close();
            (settings.ConfigProjectPath, settings.TableOutputPath, settings.LubanConfigLoaderOutputPath) = original;
        }
    }
}
