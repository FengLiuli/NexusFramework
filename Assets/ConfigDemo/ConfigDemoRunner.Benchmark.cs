using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using configdemo;
using Luban.SimpleJSON;
using UnityEngine;

namespace NexusFramework.Config.Demo
{
    public sealed partial class ConfigDemoRunner
    {
        private const int BenchmarkRows = 100_000;
        private const int Samples = 3;
        private const int LookupLoops = 4;
        private const string BenchmarkTable = "tbconfigbenchmark";
        private static long sHashSink;

        static partial void RunBenchmarkIfRequested()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-nf-config-bench") < 0) return;
            var names = new string[BenchmarkRows * 2];
            var numbers = new int[names.Length];
            for (var i = 0; i < names.Length; i++)
            {
                names[i] = "core:item.probe_" + i.ToString("D6", CultureInfo.InvariantCulture);
                numbers[i] = i;
            }

            // 命中、未命中按固定值域交错；两个字典的键对象均在计量前准备。
            var lookups = new int[BenchmarkRows * 2];
            for (var i = 0; i < BenchmarkRows; i++)
            {
                lookups[i * 2] = i;
                lookups[i * 2 + 1] = i + BenchmarkRows;
            }
            var payload = CreateBenchmarkJson(names);
            var report = new BenchmarkReport
            {
                Rows = BenchmarkRows,
                LookupsPerSample = lookups.Length * LookupLoops,
                Unity = Application.unityVersion,
                Backend = ActiveBackend(),
                Processor = SystemInfo.processorType,
                Samples = new BenchmarkSample[Samples]
            };

            // 先测键基线，并保留已采样字典，避免 Mono 在随后取样时回收前一轮字典。
            var warm = new[] { 0, BenchmarkRows };
            var retainedMaps = new List<object>(2 * (Samples + 1));
            MeasureDictionary(names, warm, StringComparer.Ordinal, retainedMaps, 1);
            MeasureDictionary(numbers, warm, EqualityComparer<int>.Default, retainedMaps, 1);
            var expected = ((long)(BenchmarkRows / 64) * 2080 + (BenchmarkRows % 64) * ((BenchmarkRows % 64) + 1) / 2) * LookupLoops;
            for (var i = 0; i < Samples; i++)
            {
                // 交替顺序，降低固定先后导致的缓存/GC 偏差。
                DictionarySample strings, ints;
                if (i % 2 == 0)
                {
                    strings = MeasureDictionary(names, lookups, StringComparer.Ordinal, retainedMaps, BenchmarkRows);
                    ints = MeasureDictionary(numbers, lookups, EqualityComparer<int>.Default, retainedMaps, BenchmarkRows);
                }
                else
                {
                    ints = MeasureDictionary(numbers, lookups, EqualityComparer<int>.Default, retainedMaps, BenchmarkRows);
                    strings = MeasureDictionary(names, lookups, StringComparer.Ordinal, retainedMaps, BenchmarkRows);
                }
                Require(strings.Checksum == expected && ints.Checksum == expected, "Inconsistent benchmark lookup results.");
                report.Samples[i] = new BenchmarkSample { StringKeys = strings, IntKeys = ints };
            }
            retainedMaps.Clear();

            // 完整注册单独采样，不让解析树的回收影响键基线。首次完整构建只用于预热。
            MeasureConfig(payload, names, warm);
            for (var i = 0; i < Samples; i++)
            {
                var config = MeasureConfig(payload, names, lookups);
                Require(config.Checksum == expected, "Inconsistent Config benchmark lookup result.");
                report.Samples[i].Config = config;
            }
            UnityEngine.Debug.Log("NF_CONFIG_BENCH " + JsonUtility.ToJson(report));
        }

        private static string CreateBenchmarkJson(string[] keys)
        {
            var buffer = new StringBuilder(BenchmarkRows * 70).Append('[');
            for (var i = 0; i < BenchmarkRows; i++)
            {
                if (i > 0) buffer.Append(',');
                buffer.Append("{\"ID\":\"").Append(keys[i]).Append("\",\"is_void\":false,\"stack_limit\":")
                    .Append((i % 64 + 1).ToString(CultureInfo.InvariantCulture)).Append('}');
            }
            return buffer.Append(']').ToString();
        }

        private static DictionarySample MeasureDictionary<TKey>(TKey[] keys, int[] lookups, IEqualityComparer<TKey> comparer,
            List<object> retainedMaps, int rows)
        {
            var before = GC.GetTotalMemory(true);
            var timer = Stopwatch.StartNew();
            var map = new Dictionary<TKey, int>(rows, comparer);
            for (var i = 0; i < rows; i++) map.Add(keys[i], i % 64 + 1);
            var build = timer.Elapsed.TotalMilliseconds;
            retainedMaps.Add(map);
            var retained = GC.GetTotalMemory(true) - before;

            long hashes = 0;
            timer.Restart();
            for (var cycle = 0; cycle < LookupLoops; cycle++)
                foreach (var key in lookups) hashes += comparer.GetHashCode(keys[key]);
            var hashTime = timer.Elapsed.TotalMilliseconds;
            sHashSink = hashes;

            long checksum = 0;
            timer.Restart();
            for (var cycle = 0; cycle < LookupLoops; cycle++)
                foreach (var key in lookups)
                    if (map.TryGetValue(keys[key], out var value)) checksum += value;
            var lookupTime = timer.Elapsed.TotalMilliseconds;
            GC.KeepAlive(map);
            return new DictionarySample
            {
                BuildMs = build, HashMs = hashTime, LookupMs = lookupTime,
                BytesPerRow = (double)retained / BenchmarkRows, Checksum = checksum, HashChecksum = sHashSink
            };
        }

        private static ConfigSample MeasureConfig(string json, string[] keys, int[] lookups)
        {
            var beforeJson = GC.GetTotalMemory(true);
            var timer = Stopwatch.StartNew();
            var rows = JSON.Parse(json);
            var parse = timer.Elapsed.TotalMilliseconds;
            var parsedBytes = GC.GetTotalMemory(true) - beforeJson;
            var source = new MemoryDataPackSource();
            var id = new DataPackId("core");
            source.SetTable(id, BenchmarkTable, rows);
            var binding = DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String),
                new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("stack_limit", DataPackColumnType.Int32)
            }, DemoItemRow.DeserializeDemoItemRow);
            using var host = new DemoArchitecture(source);
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var entry = new DataPackEntry(id, 0, new DataPackTableDeclaration(BenchmarkTable, binding));
            var beforeRegister = GC.GetTotalMemory(true);
            timer.Restart();
            RequireTable(model.RegisterDataPack(entry), DataPackTableStatus.Created);
            var register = timer.Elapsed.TotalMilliseconds;
            var retained = GC.GetTotalMemory(true) - beforeRegister;
            var view = model.GetTable<DemoItemRow>(BenchmarkTable);
            Require(view.Count == BenchmarkRows, "Unexpected Config benchmark row count.");
            long checksum = 0;
            timer.Restart();
            for (var cycle = 0; cycle < LookupLoops; cycle++)
                foreach (var key in lookups)
                    if (view.TryGet(keys[key], out var row)) checksum += row.StackLimit;
            var elapsed = timer.Elapsed.TotalMilliseconds;
            GC.KeepAlive(rows);
            return new ConfigSample
            {
                ParseMs = parse, RegisterMs = register, LookupMs = elapsed,
                ParsedBytesPerRow = (double)parsedBytes / BenchmarkRows,
                RegisteredBytesPerRow = (double)retained / BenchmarkRows, Checksum = checksum
            };
        }

        private static string ActiveBackend()
        {
#if ENABLE_IL2CPP
            return "IL2CPP";
#else
            return "Mono";
#endif
        }

        [Serializable]
        private struct BenchmarkReport
        {
            public int Rows;
            public int LookupsPerSample;
            public string Unity;
            public string Backend;
            public string Processor;
            public BenchmarkSample[] Samples;
        }

        [Serializable]
        private struct BenchmarkSample
        {
            public DictionarySample StringKeys;
            public DictionarySample IntKeys;
            public ConfigSample Config;
        }

        [Serializable]
        private struct DictionarySample
        {
            public double BuildMs, HashMs, LookupMs, BytesPerRow;
            public long Checksum, HashChecksum;
        }

        [Serializable]
        private struct ConfigSample
        {
            public double ParseMs, RegisterMs, LookupMs, ParsedBytesPerRow, RegisteredBytesPerRow;
            public long Checksum;
        }
    }
}
