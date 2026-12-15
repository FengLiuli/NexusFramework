using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.Localization;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine.Profiling;

namespace NexusFramework.ContentPacks.Tests
{
    /// <summary>在真实 Runtime 与目录上记录逐来源启动成本，不给多包启动套用单表预算。</summary>
    public sealed class ContentStartupPerformanceTests
    {
        private const int ContributionRows = 100000;
        private const int HitProbes = 1000000;
        private static readonly string[] Languages = { "en", "zh", "ja", "fr", "de", "it", "es", "ko" };
        private static readonly Version VersionOne = new(1, 0, 0);
        private static readonly VersionRange Compatible = new(VersionOne, new Version(2, 0, 0));

        private enum Shape { Disjoint, HighOverlap, SparseLanguages }

        /// <summary>采集固定十万行贡献在 1、10、50 来源时的冷样本及两次重建热样本。</summary>
        [Test, Explicit("Run separately from functional regression to avoid concurrent Unity work.")]
        public void RecordLocalPackStartupAndCatalogCosts()
        {
            TestContext.WriteLine($"Unity {UnityEngine.Application.unityVersion}; {Environment.OSVersion}; " +
                $"CLR {Environment.Version}; {IntPtr.Size * 8} bit; CPUs={Environment.ProcessorCount}; {ContributionRows} contributed rows; {Languages.Length} languages");
            foreach (var shape in new[] { Shape.Disjoint, Shape.HighOverlap, Shape.SparseLanguages })
            foreach (var sourceCount in new[] { 1, 10, 50 })
            {
                var input = new PerformanceInput(sourceCount, shape);
                for (var sample = 0; sample < 3; sample++) Record(input, sourceCount, shape, sample);
            }
        }

        /// <summary>另行启用 Unity Profiler 校准并记录分配，避免将采集开销计入耗时基线。</summary>
        [Test, Explicit("Run separately from the timing baseline; enables Unity profiler recording.")]
        public void RecordLocalPackManagedAllocations()
        {
            var profilingBefore = Profiler.enabled;
            Profiler.enabled = true;
            try
            {
                using var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1,
                    ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.CollectOnlyOnCurrentThread |
                    ProfilerRecorderOptions.SumAllSamplesInFrame);
                Assert.That(recorder.Valid, Is.True);
                var initial = recorder.CurrentValue;
                var calibration = new byte[1_000_000];
                // 已知存活分配先验证计数器；部分 Unity Mono 环境的 .NET 线程计数始终为零。
                Assert.That(recorder.CurrentValue - initial, Is.GreaterThanOrEqualTo(calibration.Length));
                GC.KeepAlive(calibration);
                foreach (var shape in new[] { Shape.Disjoint, Shape.HighOverlap, Shape.SparseLanguages })
                foreach (var sourceCount in new[] { 1, 10, 50 })
                {
                    var before = recorder.CurrentValue;
                    var input = new PerformanceInput(sourceCount, shape);
                    var inputAllocated = recorder.CurrentValue - before;
                    Record(input, sourceCount, shape, 0, recorder, inputAllocated);
                }
            }
            finally { Profiler.enabled = profilingBefore; }
        }

        /// <summary>单独测整批启动、目录替换、目标禁用及其后恢复后的直接命中。</summary>
        private static void Record(PerformanceInput input, int sourceCount, Shape shape, int sample,
            ProfilerRecorder? recorder = null, long inputAllocated = 0)
        {
            var catalog = new LocalizationCatalog();
            catalog.SetLanguage("zh-CN");
            var host = new CatalogHost(catalog, input.Columns, recorder);
            var runtime = new LocalPackRuntime(host);
            var baseline = GC.GetTotalMemory(true);
            host.HeapBaseline = baseline;
            var wall = new Stopwatch();
            var initialAllocated = recorder?.CurrentValue ?? 0;
            wall.Start();
            var report = runtime.Start(input.Bundle, input.Enabled);
            wall.Stop();
            var startAllocated = (recorder?.CurrentValue ?? 0) - initialAllocated;
            Assert.That(report.Success, Is.True, string.Join("; ", report.Failures.Select(f => f.Message)));
            Assert.That(runtime.ActivePackIds, Has.Count.EqualTo(input.Enabled.Length));
            Assert.That(host.TableCount, Is.EqualTo(sourceCount));
            var resident = recorder.HasValue ? GC.GetTotalMemory(true) - baseline : 0;

            var last = input.Enabled[input.Enabled.Length - 1];
            var key = input.KeyLast;
            var columns = input.Columns[last];
            var lastTable = last + ":bench.text";
            var expectedLanguage = columns["zh"].ContainsKey(key) ? "zh" : "en";
            // 用真实命中元信息确保覆盖来自计划中最后挂接的来源；稀疏列必须回退。
            Assert.That(catalog.TryResolve(key, out var original), Is.True);
            Assert.That((original.SourcePackId, original.TableId, original.Language, original.Text),
                Is.EqualTo((last, lastTable, expectedLanguage, columns[expectedLanguage][key])));

            // 使用同规模、确实有变化的输入，避免把空操作误计为成功重载。
            var replacement = columns.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var changedColumn = columns[expectedLanguage].ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var updated = original.Text + " / reloaded";
            changedColumn[key] = updated;
            replacement[expectedLanguage] = changedColumn;
            var timer = new Stopwatch();
            var initialReplaceAllocated = recorder?.CurrentValue ?? 0;
            timer.Start();
            catalog.ReplaceTable(last, lastTable, PerformanceInput.Targets, sourceCount, replacement);
            timer.Stop();
            var replaceMs = timer.Elapsed.TotalMilliseconds;
            var replaceAllocated = (recorder?.CurrentValue ?? 0) - initialReplaceAllocated;
            Assert.That(catalog.TryResolve(key, out var reloaded), Is.True);
            Assert.That((reloaded.SourcePackId, reloaded.TableId, reloaded.Language, reloaded.Text),
                Is.EqualTo((last, lastTable, expectedLanguage, updated)));

            timer.Restart();
            catalog.SetPackEnabled("core", false);
            timer.Stop();
            var disableMs = timer.Elapsed.TotalMilliseconds;
            Assert.That(catalog.Has(key), Is.False);
            timer.Restart();
            catalog.SetPackEnabled("core", true);
            timer.Stop();
            var enableMs = timer.Elapsed.TotalMilliseconds;
            Assert.That(catalog.TryResolve(key, out var reenabled), Is.True);
            Assert.That(reenabled.Text, Is.EqualTo(updated));

            var keys = input.QueryKeys;
            var queryNs = MeasureLookup(catalog, keys, timer);
            var directNs = ReferenceEquals(input.DirectKeys, keys) ? queryNs : MeasureLookup(catalog, input.DirectKeys, timer);
            Assert.That(runtime.Stop().Success, Is.True);
            if (recorder.HasValue)
            {
                Assert.That(inputAllocated, Is.GreaterThan(0));
                Assert.That(startAllocated, Is.GreaterThanOrEqualTo(host.LargestTableAllocation));
                Assert.That(host.LargestTableAllocation, Is.GreaterThan(0));
                Assert.That(replaceAllocated, Is.GreaterThan(0));
                TestContext.WriteLine(FormattableString.Invariant(
                    $"{shape} sources={sourceCount} input_alloc_B={inputAllocated} startup_alloc_B={startAllocated} largest_table_alloc_B={host.LargestTableAllocation} replace_alloc_B={replaceAllocated} sampled_peak_B={host.SampledHeapPeak} resident_B={resident}"));
            }
            else TestContext.WriteLine(FormattableString.Invariant(
                $"{shape} sources={sourceCount} distinct={keys.Length} sample={sample} start_ms={wall.Elapsed.TotalMilliseconds:F2} catalog_ms={host.CatalogMs:F2} replace_ms={replaceMs:F2} disable_ms={disableMs:F2} reenable_ms={enableMs:F2} lookup_ns={queryNs:F2} direct_ns={directNs:F2}"));
            GC.KeepAlive(input);
            GC.KeepAlive(catalog);
        }

        /// <summary>重复查询已知命中键，保持计时区间没有 NUnit 断言。</summary>
        private static double MeasureLookup(LocalizationCatalog catalog, string[] keys, Stopwatch timer)
        {
            var hits = 0;
            timer.Restart();
            for (var index = 0; index < HitProbes; index++)
                if (catalog.TryGet(keys[index % keys.Length], out _)) hits++;
            timer.Stop();
            Assert.That(hits, Is.EqualTo(HitProbes));
            return timer.Elapsed.TotalMilliseconds * 1000000 / HitProbes;
        }

        /// <summary>在计时前生成输入；高覆盖样本固定总贡献量，而非固定唯一键数。</summary>
        private sealed class PerformanceInput
        {
            internal static readonly string[] Targets = { "core" };
            internal readonly BundleManifest[] Bundle;
            internal readonly string[] Enabled;
            internal readonly string[] QueryKeys;
            internal readonly string[] DirectKeys;
            internal readonly string KeyLast;
            internal readonly Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Columns = new();

            /// <summary>构造互斥键、完全覆盖或稀疏非英语列的可重放数据。</summary>
            internal PerformanceInput(int sourceCount, Shape shape)
            {
                var perSource = ContributionRows / sourceCount;
                var domain = shape == Shape.HighOverlap ? perSource : ContributionRows;
                QueryKeys = new string[domain];
                for (var index = 0; index < domain; index++) QueryKeys[index] = "core:perf.k" + index;
                DirectKeys = shape == Shape.SparseLanguages ? QueryKeys.Where((_, index) => index % 10 == 0).ToArray() : QueryKeys;
                var packs = new List<PackManifest> { new("core", VersionOne, 0, Compatible) };
                for (var source = 0; source < sourceCount; source++)
                {
                    var id = "perf.source" + source;
                    packs.Add(new PackManifest(id, VersionOne, source + 1, Compatible,
                        new[] { new Dependency("core", Compatible) }, new[] { new ContentPart(PartKind.Text, "bench.text", "core") }));
                    var start = shape == Shape.HighOverlap ? 0 : source * perSource;
                    var columns = new Dictionary<string, IReadOnlyDictionary<string, string>>();
                    for (var language = 0; language < Languages.Length; language++)
                    {
                        var tag = Languages[language];
                        var stride = shape == Shape.SparseLanguages && language != 0 ? 10 : 1;
                        var texts = new Dictionary<string, string>(perSource / stride);
                        for (var index = 0; index < perSource; index += stride)
                        {
                            var key = QueryKeys[start + index];
                            texts.Add(key, tag + "/" + id + "/" + key);
                        }
                        columns.Add(tag, texts);
                    }
                    Columns.Add(id, columns);
                }
                Enabled = packs.Select(p => p.Id).ToArray();
                Bundle = new[] { new BundleManifest("perf.bundle", VersionOne, packs) };
                KeyLast = QueryKeys[domain - 1];
            }
        }

        /// <summary>只转交真实文本挂接，用逐步采样的堆高水位作为峰值下界。</summary>
        private sealed class CatalogHost : ILocalPackHost
        {
            private readonly LocalizationCatalog _catalog;
            private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> _columns;
            private readonly ProfilerRecorder? _allocation;
            internal long HeapBaseline, SampledHeapPeak, LargestTableAllocation;
            internal double CatalogMs;
            internal int TableCount;

            /// <summary>绑定预生成数据，不把生成时间计入目录或编排。</summary>
            internal CatalogHost(LocalizationCatalog catalog, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> columns,
                ProfilerRecorder? allocation) => (_catalog, _columns, _allocation) = (catalog, columns, allocation);

            /// <summary>仅准备步骤；不会在 Runtime 入栈前挂接。</summary>
            public IPackOperation Prepare(PackStep step) => new Operation(this, step);

            /// <summary>每步最多挂接一张真实文本表，目录整批归调用方所有。</summary>
            private sealed class Operation : IPackOperation
            {
                private readonly CatalogHost _host;
                private readonly PackStep _step;

                /// <summary>保存描述，不修改目录。</summary>
                internal Operation(CatalogHost host, PackStep step) => (_host, _step) = (host, step);

                /// <summary>对单次替换计时；采样不纳入目录耗时。</summary>
                public void Apply()
                {
                    if (_step.Part?.Kind != PartKind.Text) return;
                    var allocated = _host._allocation?.CurrentValue ?? 0;
                    var start = Stopwatch.GetTimestamp();
                    var pack = _step.Pack;
                    _host._catalog.ReplaceTable(pack.Id, pack.Id + ":" + _step.Part.Key,
                        PerformanceInput.Targets, pack.Priority, _host._columns[pack.Id]);
                    _host.CatalogMs += (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    if (_host._allocation.HasValue)
                    {
                        _host.LargestTableAllocation = Math.Max(_host.LargestTableAllocation,
                            _host._allocation.Value.CurrentValue - allocated);
                        _host.SampledHeapPeak = Math.Max(_host.SampledHeapPeak, GC.GetTotalMemory(false) - _host.HeapBaseline);
                    }
                    _host.TableCount++;
                }

                /// <summary>探针不测销毁；结束样本直接丢弃私有目录。</summary>
                public void Dispose() { }
            }
        }
    }
}
