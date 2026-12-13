using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace NexusFramework.GAS.Editor
{
    public static class GasConfigOnboardingTools
    {
        private const string MenuRoot = "Tools/NexusFramework/GAS/Config Tables/";
        private const string TemplateSchemaGuid = "5f2f84c228e94762b169c8f737b1cb51";
        private const string Manifest = "config-pack.json";
        private static readonly string[] sTemplateFiles = new[]
        {
            Manifest, "luban.conf", "Tables.xml", "Overlay/luban.conf",
        }.Concat(new[]
        {
            "attribute_sets", "attributes", "ascs", "tags", "asc_tags", "grants",
            "abilities", "timelines", "effects", "cues", "mmcs"
        }.SelectMany(name => new[] { $"Data/{name}.xlsx", $"Overlay/{name}.xlsx" })).ToArray();

        [MenuItem(MenuRoot + "Create Empty Tables")]
        private static void CreateMenu()
        {
            var folder = EditorUtility.OpenFolderPanel("Select the GAS table project directory", ProjectRoot, "");
            if (folder.Length == 0) return;
            try
            {
                var counts = CreateEmptyTables(folder);
                Debug.Log($"GAS config template: {counts.Created} created, {counts.Preserved} existing files preserved in '{folder}'.");
                AssetDatabase.Refresh();
            }
            catch (Exception error) { Debug.LogException(error); }
        }

        [MenuItem(MenuRoot + "Validate Source Tables")]
        private static void ValidateMenu() => RunMenu(validateOnly: true, check: false);

        [MenuItem(MenuRoot + "Generate")]
        private static void GenerateMenu() => RunMenu(validateOnly: false, check: false);

        [MenuItem(MenuRoot + "Check Generated Files")]
        private static void CheckMenu() => RunMenu(validateOnly: false, check: true);

        /// <summary>只复制缺失文件，不启动 Python。</summary>
        public static (int Created, int Preserved) CreateEmptyTables(string destination)
        {
            var assetPath = AssetDatabase.GUIDToAssetPath(TemplateSchemaGuid);
            if (string.IsNullOrEmpty(assetPath)) throw new FileNotFoundException("The bundled GAS schema was not found.");
            var package = PackageInfo.FindForAssetPath(assetPath);
            var schemaPath = package == null ? Path.Combine(ProjectRoot, assetPath)
                : Path.Combine(package.resolvedPath, assetPath.Substring(package.assetPath.Length + 1));
            var template = Path.GetDirectoryName(schemaPath);
            var target = Path.GetFullPath(destination);

            // 在写入之前确认模板完整、目录没有同名目录或文件冲突。
            foreach (var relative in sTemplateFiles)
            {
                var source = Path.Combine(template, relative);
                if (!File.Exists(source)) throw new FileNotFoundException("A bundled GAS template file was not found.", source);
                var file = Path.Combine(target, relative);
                if (Directory.Exists(file)) throw new IOException($"A directory blocks the template file '{file}'.");
                if (File.Exists(Path.GetDirectoryName(file))) throw new IOException($"A file blocks the template directory for '{file}'.");
            }
            var created = 0;
            foreach (var relative in sTemplateFiles)
            {
                var file = Path.Combine(target, relative);
                if (File.Exists(file)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.Copy(Path.Combine(template, relative), file, overwrite: false);
                created++;
            }
            return (created, sTemplateFiles.Length - created);
        }

        /// <summary>在临时输出中执行与正式生成相同的检查，不接触现有产物。</summary>
        public static string ValidateSources(string projectRoot, string manifest, string python = "python")
        {
            var temporary = Path.Combine(Path.GetTempPath(), "nf-gas-config-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try { return Generate(projectRoot, manifest, temporary, python: python); }
            finally { Directory.Delete(temporary, recursive: true); }
        }

        /// <summary>复用通用生成器的覆盖及所有权校验；非零退出以异常报告。</summary>
        public static string Generate(string projectRoot, string manifest, string outputRoot, bool check = false, string python = "python")
        {
            projectRoot = Path.GetFullPath(projectRoot);
            var script = Path.Combine(projectRoot, "Tools", "ConfigDataPacks", "config_data_packs.py");
            if (!File.Exists(script)) throw new FileNotFoundException("Install the NF.Config data-pack tools in the Unity project.", script);
            var manifestPath = Path.GetFullPath(manifest);
            if (!File.Exists(manifestPath)) throw new FileNotFoundException("The GAS config manifest was not found.", manifestPath);
            var arguments = new[] { "-I", script, "generate", manifestPath, "--output-root", Path.GetFullPath(outputRoot) };
            var start = new ProcessStartInfo
            {
                FileName = python,
                Arguments = string.Join(" ", arguments.Select(QuoteArgument)) + (check ? " --check" : ""),
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Python could not be started.");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            var details = (output.GetAwaiter().GetResult() + Environment.NewLine + errors.GetAwaiter().GetResult()).Trim();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Config generator exited with code {process.ExitCode}.{Environment.NewLine}{details}");
            return details;
        }

        private static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);
        private static bool sRunning;

        private static async void RunMenu(bool validateOnly, bool check)
        {
            if (sRunning) return;
            var projectRoot = ProjectRoot;
            var manifest = EditorUtility.OpenFilePanel("Select config-pack.json", projectRoot, "json");
            if (manifest.Length == 0) return;
            var output = validateOnly ? null : EditorUtility.OpenFolderPanel("Select the generated output directory", Application.dataPath, "");
            if (!validateOnly && output.Length == 0) return;
            sRunning = true;
            try
            {
                var details = await Task.Run(() => validateOnly ? ValidateSources(projectRoot, manifest)
                    : Generate(projectRoot, manifest, output, check));
                Debug.Log(details);
                if (!validateOnly && !check) AssetDatabase.Refresh();
            }
            catch (Exception error) { Debug.LogException(error); }
            finally { sRunning = false; }
        }

        // 转义引号前和参数末尾的反斜线，避免带空格/尾斜线的路径吞并下个参数。
        private static string QuoteArgument(string value) =>
            "\"" + Regex.Replace(value, "(\\\\*)(\"|$)", m =>
                new string('\\', 2 * m.Groups[1].Length + (m.Groups[2].Length == 0 ? 0 : 1)) + m.Groups[2].Value) + "\"";
    }
}
