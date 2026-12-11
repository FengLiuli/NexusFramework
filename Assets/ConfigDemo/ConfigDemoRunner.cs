using System;
using System.Collections.Generic;
using configdemo;
using UnityEngine;

namespace NexusFramework.Config.Demo
{
    /// <summary>独立 Config 示例：使用构建期生成的包入口，不依赖 GAS 或内容包编排。</summary>
    public sealed partial class ConfigDemoRunner : MonoBehaviour
    {
        private const string TableName = "tbconfigdemoprobe";
        private const string PassMarker = "NF_CONFIG_DEMO_PASS";

        private void Start()
        {
            var verifyPlayer = Array.IndexOf(Environment.GetCommandLineArgs(), "-nf-config-verify") >= 0;
            try
            {
                Debug.Log(Verify(new ResourcesDataPackSource()));
                RunBenchmarkIfRequested();
                if (verifyPlayer && !Application.isEditor) Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogError($"NF_CONFIG_DEMO_FAILED: {error}");
                if (verifyPlayer && !Application.isEditor) Application.Quit(1);
            }
        }

        /// <summary>用指定数据源执行相同的注册、读表及拒绝探针；失败抛出异常。</summary>
        public static string Verify(IDataPackDataSource source)
        {
            using var architecture = new DemoArchitecture(source);
            architecture.Initialize();
            var model = architecture.GetModel<TableModel>();
            var results = ConfigPackRegistration.RegisterAll(model);
            Require(results.Length == 2, "Expected a base pack and one overlay.");
            RequireTable(results[0], DataPackTableStatus.Created);
            RequireTable(results[1], DataPackTableStatus.Merged);
            var table = model.GetTable<DemoItemRow>(TableName);
            Require(table != null && table.Count == 3 && table.TotalCount == 3, "Unexpected merged table size.");
            Require(table.Get("core:item.tonic")?.StackLimit == 24 && table.Get("core:item.bandage")?.StackLimit == 6 &&
                    table.Get("com.nexus.resources:item.elixir")?.StackLimit == 8, "Unexpected merged row values.");

            // 在同一架构重复使用生成入口，验证拒绝不会改变已发布的只读表。
            var repeated = ConfigPackRegistration.Register(model);
            Require(!repeated.Accepted && repeated.Diagnostic.Code == DataPackDiagnosticCode.AlreadyRegistered, "Expected a duplicate pack rejection.");
            Require(!model.TryGetTable<object>(TableName, out _), "An incompatible row type was accepted.");
            var diagnostics = new List<DataPackDiagnostic>();
            model.CopyDiagnosticsTo(diagnostics);
            Require(diagnostics.Count == 1 && diagnostics[0].Code == DataPackDiagnosticCode.WrongRowType &&
                    table.Get("core:item.tonic")?.StackLimit == 24, "A rejected operation changed the table or lost its diagnostic.");
            return $"{PassMarker} {{\"rows\":3,\"tonic\":24,\"bandage\":6,\"elixir\":8,\"registration\":\"AlreadyRegistered\",\"query\":\"WrongRowType\"}}";
        }

        private static void RequireTable(DataPackRegisterResult result, DataPackTableStatus expected)
        {
            Require(result.Accepted && result.Tables.Count == 1 && result.Tables[0].Status == expected,
                result.Diagnostic?.Message ?? (result.Tables.Count == 1 ? result.Tables[0].Diagnostic?.Message : null) ?? "Unexpected pack result.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        // 用分部方法保持场景探针不依赖性能测试；M4c 只在明确传入参数时启用成本测试。
        static partial void RunBenchmarkIfRequested();

        private sealed class DemoArchitecture : Architecture
        {
            private readonly IDataPackDataSource mSource;
            internal DemoArchitecture(IDataPackDataSource source) => mSource = source;
            public override string ArchitectureType => "ConfigDemo";
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(new TableModel(mSource));
            }
        }
    }
}
