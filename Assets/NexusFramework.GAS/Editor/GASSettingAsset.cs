using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace NexusFramework.GAS.Editor
{
    public class GASSettingAsset : ScriptableObject
    {
        private const string SETTING_PATH = "Assets/Settings/GASSetting.asset";

        public const string DEFAULT_TABLE_OUTPUT_PATH = "Assets/Demo/DataGenerated/Luban/Json/GAS";
        public const string DEFAULT_CONFIG_PROJECT_PATH = "Assets/Demo/Table";
        public const string DEFAULT_LUBAN_CONFIG_LOADER_PATH = "Assets/Demo/Emberheart/GAS/Generated/LubanConfigLoader.cs";

        [Header("表导出路径（Luban JSON 输出）")]
        public string TableOutputPath = DEFAULT_TABLE_OUTPUT_PATH;

        [Header("配置表工程路径（含 Datas/ 和 gen.bat）")]
        public string ConfigProjectPath = DEFAULT_CONFIG_PROJECT_PATH;

        [Header("LubanConfigLoader 输出路径")]
        public string LubanConfigLoaderOutputPath = DEFAULT_LUBAN_CONFIG_LOADER_PATH;

        public string GetLubanConfigLoaderOutputPath()
        {
            var projectRoot = Application.dataPath.Substring(0, Application.dataPath.Length - 6);
            return System.IO.Path.Combine(projectRoot, LubanConfigLoaderOutputPath);
        }

        public string FullGenBatPath()
        {
            var projectRoot = Application.dataPath.Substring(0, Application.dataPath.Length - 6);
            return Path.Combine(projectRoot, ConfigProjectPath, "gen.bat");
        }

        private static bool exporting;

        public void RunGenBat() => RunExport(false).GetAwaiter().GetResult();

        internal async void RunFromEditor() => await RunExport(true);

        private async System.Threading.Tasks.Task RunExport(bool background)
        {
            if (exporting)
            {
                UnityEngine.Debug.LogWarning("[NF.GAS] Export already running.");
                return;
            }
            var bat = FullGenBatPath();
            if (!File.Exists(bat))
            {
                UnityEngine.Debug.LogError($"[NF.GAS] gen.bat not found: {bat}");
                return;
            }
            var projectRoot = Application.dataPath.Substring(0, Application.dataPath.Length - 6);
            var jsonOutputPath = Path.Combine(projectRoot, TableOutputPath);
            exporting = true;
            try
            {
                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = bat,
                        Arguments = $"\"{Path.GetFullPath(jsonOutputPath)}\"",
                        WorkingDirectory = Path.GetDirectoryName(bat),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    }
                };
                process.Start();
                // 两条管道都要先开始读取，避免子进程写满缓冲区后阻塞。
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (background) await System.Threading.Tasks.Task.Run(() => process.WaitForExit());
                else process.WaitForExit();
                var message = $"[NF.GAS] Luban gen.bat exited with code: {process.ExitCode}";
                var details = output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
                if (process.ExitCode != 0)
                {
                    UnityEngine.Debug.LogError($"{message}\n{details}");
                    return;
                }
                UnityEngine.Debug.Log(message);
                AssetDatabase.Refresh();
            }
            catch (System.Exception ex)
            {
                UnityEngine.Debug.LogException(ex);
            }
            finally { exporting = false; }
        }

        [MenuItem("NF.GAS/导出 Luban JSON 表")]
        private static void MenuGenJson()
        {
            LoadOrCreate().RunFromEditor();
        }

        public static GASSettingAsset LoadOrCreate()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GASSettingAsset>(SETTING_PATH);
            if (asset != null) return asset;

            var dir = Path.GetDirectoryName(SETTING_PATH);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            asset = CreateInstance<GASSettingAsset>();
            AssetDatabase.CreateAsset(asset, SETTING_PATH);
            AssetDatabase.SaveAssets();
            return asset;
        }
    }
}
