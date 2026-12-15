#if P006_STARTUP_PROBE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Luban.SimpleJSON;
using NexusFramework;
using NexusFramework.Config;
using UnityEngine;

/// <summary>仅为隔离 Windows Mono Player 编译的 P006 主线程启动探针。</summary>
public static class P006StartupProbe
{
    private static readonly DataPackRowBinding sBinding = DataPackRowBinding.Create(new[]
    {
        new DataPackColumn("ID", DataPackColumnType.String),
        new DataPackColumn("is_void", DataPackColumnType.Boolean),
        new DataPackColumn("value", DataPackColumnType.Int32)
    }, node => node["value"].AsInt);

    [Serializable]
    private sealed class Sample
    {
        public int index, effective, total, failures, retainedReaders;
        public long checksum, managedBefore, managedWithInputs, managedWithRows, managedPublished, managedAfterShutdown;
        public long workingSetBefore, peakWorkingSet, managedPeakObserved;
        public double ioMs, parseMs, registerMs, queryMs, endToEndMs;
        public long fileEffective, fileTotal, fileChecksum;
    }

    /// <summary>从独立清单读取固定夹具，在真实 Player 主线程写出逐样本数据。</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Run()
    {
        var args = Environment.GetCommandLineArgs();
        var slot = Array.IndexOf(args, "-nf-p006-perf");
        if (slot < 0 || Application.isEditor) return;
        try
        {
            var root = args[slot + 1];
            var output = args[slot + 2];
            var samples = int.Parse(args[slot + 3], CultureInfo.InvariantCulture);
            var manifest = File.ReadAllLines(Path.Combine(root, "inputs.tsv")).Select(line => line.Split('\t')).ToArray();
            var keys = File.ReadAllLines(Path.Combine(root, "queries.tsv")).Select(line => line.Split('\t')).ToArray();
            var retained = new List<ITableReader<int>>();
            File.WriteAllText(output, string.Empty);
            for (var index = 0; index < samples; index++)
                File.AppendAllText(output, JsonUtility.ToJson(Measure(root, manifest, keys, retained, index)) + Environment.NewLine);
            Application.Quit(0);
        }
        catch (Exception error)
        {
            UnityEngine.Debug.LogError(error);
            Application.Quit(1);
        }
    }

    /// <summary>分开记录预取、解析、存储提交、查询和真实 File 入口，保留关闭后的读视图。</summary>
    private static Sample Measure(string root, string[][] inputs, string[][] queries, List<ITableReader<int>> retained, int index)
    {
        Require(retained.All(reader => reader.TotalCount == 0), "An old reader was repopulated.");
        var sample = new Sample { index = index, retainedReaders = retained.Count };
        using var process = Process.GetCurrentProcess();
        using var host = new Host();
        host.Initialize();
        var model = host.GetModel<TableModel>();
        var parser = typeof(TableModel).Assembly.GetType("NexusFramework.Config.DataPackInput", true);
        var parse = (Func<string, string, JSONNode>)parser.GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate(typeof(Func<string, string, JSONNode>));
        var read = parser.GetMethod("ReadFileText", BindingFlags.NonPublic | BindingFlags.Static);
        var readText = read == null ? (Func<string, string>)File.ReadAllText :
            (Func<string, string>)read.CreateDelegate(typeof(Func<string, string>));
        sample.managedBefore = GC.GetTotalMemory(true);
        sample.workingSetBefore = process.WorkingSet64;
        RegisterPrefetched(root, inputs, model, sample, readText, parse);
        sample.managedPublished = GC.GetTotalMemory(true);
        var watch = Stopwatch.StartNew();
        (sample.effective, sample.total, sample.checksum) = Read(model, inputs, queries, retained);
        sample.queryMs = watch.Elapsed.TotalMilliseconds;
        host.Shutdown();
        Require(retained.All(reader => reader.TotalCount == 0), "A closed reader exposed rows.");
        sample.managedAfterShutdown = GC.GetTotalMemory(true);

        // 独立走真实 File source 并验证同样的最终行；磁盘缓存已被上一阶段预热。
        using var direct = new Host();
        direct.Initialize();
        var directModel = direct.GetModel<TableModel>();
        watch.Restart();
        var failures = Register(inputs, directModel, new FileDataPackSource(root));
        sample.endToEndMs = watch.Elapsed.TotalMilliseconds;
        (sample.fileEffective, sample.fileTotal, sample.fileChecksum) = Read(directModel, inputs, queries, null);
        Require(failures == sample.failures && sample.fileEffective == sample.effective && sample.fileTotal == sample.total &&
            sample.fileChecksum == sample.checksum, "The File and prefetched paths diverged.");
        process.Refresh();
        sample.peakWorkingSet = process.PeakWorkingSet64;
        direct.Shutdown();
        return sample;
    }

    /// <summary>单测量作用域结束即放开文本/节点引用，避免 GC 把压栈局部变量计作常驻。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterPrefetched(string root, string[][] inputs, TableModel model, Sample metrics,
        Func<string, string> readText, Func<string, string, JSONNode> parse)
    {
        var source = new PreparedSource();
        var watch = Stopwatch.StartNew();
        var locations = new string[inputs.Length];
        var texts = new string[inputs.Length];
        for (var index = 0; index < inputs.Length; index++)
        {
            locations[index] = Path.Combine(root, inputs[index][0], inputs[index][2] + ".json");
            texts[index] = readText(locations[index]);
        }
        metrics.ioMs = watch.Elapsed.TotalMilliseconds;
        metrics.managedPeakObserved = GC.GetTotalMemory(false);
        watch.Restart();
        for (var index = 0; index < inputs.Length; index++)
        {
            var id = (new DataPackId(inputs[index][0]), inputs[index][2]);
            try { source.Nodes.Add(id, parse(texts[index], locations[index])); }
            catch (FormatException error) { source.Errors.Add(id, error); }
            metrics.managedPeakObserved = Math.Max(metrics.managedPeakObserved, GC.GetTotalMemory(false));
        }
        metrics.parseMs = watch.Elapsed.TotalMilliseconds;
        metrics.managedWithInputs = GC.GetTotalMemory(false);
        watch.Restart();
        metrics.failures = Register(inputs, model, source);
        metrics.registerMs = watch.Elapsed.TotalMilliseconds;
        metrics.managedWithRows = GC.GetTotalMemory(false);
        metrics.managedPeakObserved = Math.Max(metrics.managedPeakObserved, metrics.managedWithRows);
        GC.KeepAlive(texts);
    }

    /// <summary>按清单实际登记完整包，校验唯一预期失败诊断及其他表成功状态。</summary>
    private static int Register(string[][] inputs, TableModel model, IDataPackDataSource source)
    {
        var failures = 0;
        var knownTables = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pack in inputs.GroupBy(row => row[0]))
        {
            var entries = pack.ToArray();
            var declarations = entries.Select(row => new DataPackTableDeclaration(row[2], knownTables.Contains(row[2]) ? null : sBinding)).ToArray();
            var result = model.RegisterDataPack(new DataPackEntry(new DataPackId(pack.Key), int.Parse(entries[0][1], CultureInfo.InvariantCulture), declarations), source);
            Require(result.Accepted && result.Tables.Count == entries.Length, $"Unexpected registration for {pack.Key}.");
            for (var index = 0; index < entries.Length; index++)
            {
                var table = result.Tables[index];
                if (entries[index][3] == "fail")
                {
                    Require(table.Diagnostic?.Code == DataPackDiagnosticCode.LoadFailed, "Expected a load failure.");
                    failures++;
                }
                else
                {
                    Require(table.Status == (knownTables.Add(table.TableName) ? DataPackTableStatus.Created : DataPackTableStatus.Merged), "Unexpected table status.");
                }
            }
        }
        return failures;
    }

    /// <summary>检查每个预期命中、废除和缺行，且清点总行与有效行。</summary>
    private static (int Active, int Total, long Checksum) Read(TableModel model, string[][] inputs, string[][] queries,
        List<ITableReader<int>> retained)
    {
        var readers = inputs.Select(input => input[2]).Distinct().ToDictionary(table => table, table => model.GetTable<int>(table));
        int active = 0, total = 0;
        foreach (var reader in readers.Values)
        {
            Require(reader != null, "A table is missing.");
            active += reader.Count;
            total += reader.TotalCount;
            retained?.Add(reader);
        }
        long checksum = 0;
        int expectedActive = 0, expectedTotal = 0;
        foreach (var query in queries)
        {
            var reader = readers[query[0]];
            if (query[2] == "void") { expectedTotal++; Require(reader.IsVoid(query[1]), "A tombstone is missing."); }
            else if (query[2] == "miss") Require(!reader.Contains(query[1]) && !reader.IsVoid(query[1]), "A missing key was present.");
            else
            {
                expectedTotal++;
                expectedActive++;
                var found = reader.TryGet(query[1], out var value);
                if (!found || value != int.Parse(query[2], CultureInfo.InvariantCulture))
                    throw new InvalidOperationException($"Wrong row for {query[1]}.");
                checksum += value;
            }
        }
        Require(active == expectedActive && total == expectedTotal, "Wrong table counts.");
        return (active, total, checksum);
    }

    /// <summary>异常令 Player 退出为失败，不输出失真的性能样本。</summary>
    private static void Require(bool success, string detail)
    {
        if (!success) throw new InvalidOperationException(detail);
    }

    /// <summary>保存预取节点或错误，登记时与真实 File 保持逐表边界。</summary>
    private sealed class PreparedSource : IDataPackDataSource
    {
        internal readonly Dictionary<(DataPackId, string), JSONNode> Nodes = new();
        internal readonly Dictionary<(DataPackId, string), Exception> Errors = new();

        /// <summary>真实解析异常按需重新抛出，不在测量入口中吞掉。</summary>
        public JSONNode Load(DataPackId packId, string dataName) => Errors.TryGetValue((packId, dataName), out var error)
            ? throw error : Nodes[(packId, dataName)];
    }

    /// <summary>使用默认架构执行路径，关闭顺序与示例调用相同。</summary>
    private sealed class Host : Architecture
    {
        public override string ArchitectureType => "P006StartupProbe";

        /// <summary>探针只引入默认 Core 组件与 Config Model。</summary>
        protected override void RegisterComponents()
        {
            RegisterCoreDefaults();
            RegisterModel(new TableModel());
        }
    }
}
#endif
