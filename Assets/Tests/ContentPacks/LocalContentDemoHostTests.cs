using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Luban.SimpleJSON;
using NexusFramework.Config;
using NexusFramework.Config.Demo;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.Localization;
using NexusFramework.LocalizationForConfig;
using NUnit.Framework;
using UnityEngine;
using static NexusFramework.Config.Demo.LocalContentDemoSample;

namespace NexusFramework.ContentPacks.Tests
{
    /// <summary>用真实示例宿主联验 Core、Config、Localization 与文件资源拥有权。</summary>
    public sealed class LocalContentDemoHostTests
    {
        private const string ItemPart = "demo.items", LabelPart = "demo.labels", NamePart = "demo.names", ExtraPart = "demo.extra";
        private const string ResourceKey = "core.potion";
        private string _root, _resource;
        private LocalContentDemoHost _host;

        /// <summary>复制真正的样例文件，故障注入不改工程资产。</summary>
        [SetUp]
        public void CreateIsolatedDataRoot()
        {
            _root = Path.Combine(Path.GetTempPath(), "nf-content-" + Guid.NewGuid().ToString("N"));
            var dataRoot = Path.Combine(Application.dataPath, "ConfigDemo", "LocalContentData");
            Directory.CreateDirectory(_root);
            foreach (var file in Directory.EnumerateFiles(dataRoot, "*", SearchOption.AllDirectories))
            {
                if (Path.GetExtension(file) == ".meta") continue;
                var target = Path.Combine(_root, file.Substring(dataRoot.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
            _resource = Path.Combine(_root, "Potion.txt");
            _host = new LocalContentDemoHost(_root);
        }

        /// <summary>即使断言失败也尝试停机，并移除属于这一用例的文件。</summary>
        [TearDown]
        public void DisposeIsolatedDataRoot()
        {
            try { _host?.Stop(); }
            finally { if (_root != null && Directory.Exists(_root)) Directory.Delete(_root, true); }
        }

        /// <summary>验证赢家、两类扩展、两表合并、分表文本、资源先挂后关及干净重启。</summary>
        [Test]
        public void SamplePublishesCompleteBatchThenDisposesBeforeCoreOnlyRestart()
        {
            var phases = new List<(string Name, PackState State, bool Visible, int Active)>();
            var resourceLocks = new List<(string Phase, bool ExclusiveAvailable)>();
            var services = new List<string>();
            var baseService = new ProbeLabelService("[Base] ", services);
            var patchService = new ProbeLabelService("[Patch] ", services);
            var baseFactories = 0;
            var patchFactories = 0;
            var input = CreateBindings(_root, phase =>
            {
                phases.Add((phase, _host.State, _host.Current != null, _host.ActivePackIds.Count));
                if (phase == "core.init" || phase == "core.deinit") resourceLocks.Add((phase, CanOpenExclusively()));
            });
            input.LabelServices[(CorePackId, LocalContentDemoHost.LabelServiceKey)] = () => { baseFactories++; return baseService; };
            input.LabelServices[(PatchPackId, LocalContentDemoHost.LabelServiceKey)] = () => { patchFactories++; return patchService; };

            // 单次、乱序启用输入验证宿主不会重新消费调用方迭代器。
            var reads = 0;
            IEnumerable<string> EnabledOnce()
            {
                if (++reads > 1) throw new InvalidOperationException("Selection was consumed more than once.");
                yield return PatchPackId;
                yield return DlcPackId;
                yield return CorePackId;
            }
            AssertSuccess(_host.Start(CreateCatalog(), EnabledOnce(), input));
            Assert.That(reads, Is.EqualTo(1));
            var first = _host.Current;
            Assert.That(first.State, Is.EqualTo(ArchitectureState.Initialized));
            Assert.That(_host.ActivePackIds, Is.EqualTo(new[] { CorePackId, DlcPackId, PatchPackId }));
            Assert.That((baseFactories, patchFactories), Is.EqualTo((0, 1)));
            Assert.That(first.LabelService, Is.SameAs(patchService));
            Assert.That(patchService.Initialized, Is.True);
            Assert.That(services, Is.EqualTo(new[] { "[Patch] init" }));
            Assert.That(first.ResourceLabel, Is.EqualTo("Potion"));
            Assert.That(CanOpenExclusively(), Is.False);

            var item = first.GetTable<LocalContentDemoItemRow>(ItemTable);
            var textKeys = first.GetTable<LocalContentDemoTextKeyRow>(TextKeyTable);
            Assert.That((item.Count, textKeys.Count), Is.EqualTo((2, 3)));
            Assert.That(item.Get(CoreItemKey).Limit, Is.EqualTo(20));
            Assert.That(item.Get(DlcItemKey).Limit, Is.EqualTo(5));
            Assert.That(textKeys.Contains(item.Get(CoreItemKey).LabelKey), Is.True);
            Assert.That(textKeys.Contains(item.Get(DlcItemKey).LabelKey), Is.True);
            Assert.That(first.DisplayLabels[CorePackId], Is.EqualTo("[Patch] Large Potion [DLC] [Local]"));
            Assert.That(first.DisplayLabels[DlcPackId], Is.EqualTo("[Patch] Elixir [DLC] [Local]"));
            AssertHit(first.Text, CoreTextKey, "Large Potion", "en", PatchPackId, NamePart);
            AssertHit(first.Text, ExtraTextKey, "Cloth Bandage", "en", PatchPackId, ExtraPart);
            AssertHit(first.Text, DlcTextKey, "Elixir", "en", DlcPackId, NamePart);
            Assert.That(first.ResolvedText[CorePackId].SourcePackId, Is.EqualTo(PatchPackId));
            Assert.That(first.TextReports.Keys, Is.EquivalentTo(new[]
            {
                CorePackId + ":" + NamePart, DlcPackId + ":" + NamePart, PatchPackId + ":" + NamePart, PatchPackId + ":" + ExtraPart
            }));
            Assert.That(first.TextReports.Values.All(report => report.Success && report.OrphanKeys.Count == 0 && report.PendingTargets.Count == 0), Is.True);
            Assert.That(phases.Select(p => p.Name).Where(n => n.StartsWith("data:", StringComparison.Ordinal)),
                Is.EqualTo(new[] { "data:core", "data:demo.dlc", "data:demo.patch" }));
            // 包会话及 Runtime 不能在最后一个 Start 以前对外可见。
            Assert.That(phases.All(p => p.State == PackState.Starting && !p.Visible && p.Active == 0), Is.True);
            _host.SetLanguage("fr");
            _host.SetLanguage("FR");
            Assert.That(first.LanguageChangeCount, Is.EqualTo(1));
            AssertHit(first.Text, CoreTextKey, "Potion", "fr", CorePackId, NamePart);
            AssertHit(first.Text, ExtraTextKey, "Bandage de tissu", "fr", PatchPackId, ExtraPart);

            AssertSuccess(_host.Stop());
            Assert.That(phases.Skip(phases.FindIndex(p => p.Name == "unsubscribe")),
                Is.EqualTo(new[] { ("unsubscribe", PackState.Stopping, false, 0), ("core.deinit", PackState.Stopping, false, 0) }));
            Assert.That(resourceLocks, Is.EqualTo(new[] { ("core.init", false), ("core.deinit", false) }));
            AssertStoppedAndFileReleased();
            Assert.That(first.State, Is.EqualTo(ArchitectureState.Shutdown));
            Assert.That(first.GetTable<LocalContentDemoItemRow>(ItemTable), Is.Null);
            Assert.That((item.Count, textKeys.Count), Is.EqualTo((0, 0)));
            Assert.That(first.Text.Has(CoreTextKey), Is.False);
            Assert.That(first.TextReports, Is.Empty);
            Assert.That(first.ResolvedText, Is.Empty);
            Assert.That(services, Is.EqualTo(new[] { "[Patch] init", "[Patch] deinit" }));
            Assert.That(patchService.Initialized, Is.False);

            // 保留旧读视图，随后只通过公开宿主切换新批次语言。
            var oldText = first.Text;
            AssertSuccess(_host.Start(CreateCatalog(), new[] { CorePackId }, input));
            var second = _host.Current;
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(second.LabelService, Is.SameAs(baseService));
            Assert.That((baseFactories, patchFactories), Is.EqualTo((1, 1)));
            Assert.That(second.Text.Language, Is.EqualTo("fr"));
            Assert.That(second.LanguageChangeCount, Is.Zero);
            Assert.That(second.GetTable<LocalContentDemoItemRow>(ItemTable).Get(CoreItemKey).Limit, Is.EqualTo(10));
            Assert.That(second.GetTable<LocalContentDemoItemRow>(ItemTable).Contains(DlcItemKey), Is.False);
            Assert.That(second.Text.Has(DlcTextKey), Is.False);
            Assert.That(second.DisplayLabels[CorePackId], Is.EqualTo("[Base] Potion"));
            AssertHit(second.Text, ExtraTextKey, "Bandage", "fr", CorePackId, NamePart);
            Assert.That(second.Text, Is.Not.SameAs(oldText));
            _host.SetLanguage("ja");
            Assert.That((oldText.Language, second.Text.Language), Is.EqualTo(("fr", "ja")));
            Assert.That((first.LanguageChangeCount, second.LanguageChangeCount), Is.EqualTo((1, 1)));
            Assert.That(oldText.Has(CoreTextKey), Is.False);
            AssertSuccess(_host.Stop());
            AssertStoppedAndFileReleased();
        }

        /// <summary>重复表、缺绑定及启用的必需服务在文件和 Core 副作用之前被拒绝。</summary>
        [TestCase("duplicate-table", "Duplicate table")]
        [TestCase("missing-data", "Missing data binding")]
        [TestCase("missing-service", "Missing label service binding")]
        [TestCase("missing-text", "Missing text binding")]
        public void InvalidActiveBindingsRejectPreflightWithoutAccessingData(string fault, string detail)
        {
            var phases = new List<string>();
            var input = CreateBindings(_root, phases.Add);
            var factoryCalls = 0;
            input.LabelServices[(CorePackId, LocalContentDemoHost.LabelServiceKey)] = () =>
            {
                factoryCalls++;
                return new ProbeLabelService("[Base] ", phases);
            };
            var original = input.DataParts[(CorePackId, ItemPart)];
            var source = new RecordingSource(original.Source);
            input.DataParts[(CorePackId, ItemPart)] = new LocalContentDemoDataPart(source, original.Tables.ToArray());
            switch (fault)
            {
                case "duplicate-table": input.DataParts[(CorePackId, LabelPart)] = new LocalContentDemoDataPart(source, original.Tables.ToArray()); break;
                case "missing-data": input.DataParts.Remove((CorePackId, LabelPart)); break;
                case "missing-service": input.LabelServices.Remove((CorePackId, LocalContentDemoHost.LabelServiceKey)); break;
                case "missing-text": input.TextParts.Remove((CorePackId, NamePart)); break;
            }
            var failure = _host.Start(CreateCatalog(), new[] { CorePackId }, input).Failures.Single();
            Assert.That(failure.Stage, Is.EqualTo("Validate"));
            StringAssert.Contains(detail, failure.Message);
            if (fault == "duplicate-table")
                foreach (var token in new[] { CorePackId, ItemPart, LabelPart, ItemTable }) StringAssert.Contains(token, failure.Message);
            // 预检未调用工厂、读数据或 Init；文件检查只证明没有遗留句柄。
            Assert.That(factoryCalls, Is.Zero);
            Assert.That(phases, Is.Empty);
            Assert.That(source.Accesses, Is.Empty);
            AssertStoppedAndFileReleased();
        }

        /// <summary>禁用来源的坏绑定不阻止核心启动；空选择不初始化 Core。</summary>
        [Test]
        public void EmptyAndCoreOnlySelectionIgnoreDisabledDependenciesAndBindings()
        {
            var calls = new List<string>();
            var input = CreateBindings(_root, calls.Add);
            input.TextParts.Remove((PatchPackId, NamePart));
            input.DataParts.Remove((DlcPackId, LabelPart));
            input.LabelServices.Remove((PatchPackId, LocalContentDemoHost.LabelServiceKey));
            AssertSuccess(_host.Start(CreateCatalog(), Array.Empty<string>(), input));
            Assert.That(_host.Current, Is.Null);
            Assert.That(_host.ActivePackIds, Is.Empty);
            Assert.That(calls, Is.Empty);
            Assert.That(CanOpenExclusively(), Is.True);
            AssertSuccess(_host.Stop());
            AssertSuccess(_host.Start(CreateCatalog(), new[] { CorePackId }, input));
            Assert.That(_host.Current.DisplayLabels[CorePackId], Is.EqualTo("Potion"));
            Assert.That(_host.ActivePackIds, Is.EqualTo(new[] { CorePackId }));
        }

        /// <summary>第二资源步骤失败时，第一份已挂文件归还；不会初始化 Core 或执行业务挂接。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ResourceFailureReleasesFirstFileWithoutStartingCore(bool collision)
        {
            var phases = new List<string>();
            var input = CreateBindings(_root, phases.Add);
            var baseBundle = CreateCatalog().Single();
            var core = baseBundle.Packs.Single(pack => pack.Id == CorePackId);
            var key = collision ? ResourceKey : "demo.missing";
            var bad = new PackManifest(PatchPackId, core.Version, 20, core.Sdk, new[] { new Dependency(CorePackId, core.Sdk) },
                new[] { new ContentPart(PartKind.Resource, key) });
            var bundle = new[] { new BundleManifest(baseBundle.Id, baseBundle.Version, new[] { core, bad }) };
            input.ResourcePaths[(PatchPackId, key)] = collision ? "Potion.txt" : "NotFound.txt";
            var failure = _host.Start(bundle, new[] { CorePackId, PatchPackId }, input).Failures.Single();
            Assert.That((failure.Stage, failure.SourceId, failure.Step.Part.Key), Is.EqualTo(("Mount", PatchPackId, key)));
            if (collision)
                foreach (var token in new[] { CorePackId, PatchPackId, ResourceKey }) StringAssert.Contains(token, failure.Message);
            Assert.That(phases, Is.Empty);
            AssertStoppedAndFileReleased();
            AssertSuccess(_host.Start(bundle, new[] { CorePackId }, input));
        }

        /// <summary>同包不同数据源仍按原包 ID 一次登记；第二表失败后同 ID 重试不会碰到旧来源。</summary>
        [Test]
        public void SecondDataPartFailureClearsFirstPartAndCanRetrySameIds()
        {
            var phases = new List<string>();
            var input = CreateBindings(_root, phases.Add);
            var item = input.DataParts[(CorePackId, ItemPart)];
            var labels = input.DataParts[(CorePackId, LabelPart)];
            var reads = new List<(string, string)>();
            var itemSource = new RecordingSource(item.Source, reads);
            var labelSource = new RecordingSource(labels.Source, reads);
            var decoded = 0;
            var itemBinding = DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String), new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("label", DataPackColumnType.String), new DataPackColumn("limit", DataPackColumnType.Int32)
            }, row =>
            {
                decoded++;
                return new LocalContentDemoItemRow(row["label"].Value, row["limit"].AsInt);
            });
            input.DataParts[(CorePackId, ItemPart)] = new LocalContentDemoDataPart(itemSource, new DataPackTableDeclaration(ItemTable, itemBinding));
            input.DataParts[(CorePackId, LabelPart)] = new LocalContentDemoDataPart(labelSource, labels.Tables.ToArray());
            var invalidFile = Path.Combine(_root, CorePackId, TextKeyTable + ".json");
            var original = File.ReadAllText(invalidFile);
            File.WriteAllText(invalidFile, "[{\"ID\":\"core:label.INVALID\",\"is_void\":false}]");

            var failure = _host.Start(CreateCatalog(), DefaultEnabled, input).Failures.Single();
            Assert.That((failure.Stage, failure.SourceId), Is.EqualTo(("Mount", CorePackId)));
            foreach (var token in new[] { CorePackId, LabelPart, TextKeyTable, "InvalidRowKey" }) StringAssert.Contains(token, failure.Message);
            // 第一张已实际加载和解码，第二张仍按原包 ID 查找；失败的私有批次整体丢弃。
            Assert.That(reads, Is.EqualTo(new[] { (CorePackId, ItemTable), (CorePackId, TextKeyTable) }));
            Assert.That(itemSource.Accesses, Is.EqualTo(new[] { (CorePackId, ItemTable) }));
            Assert.That(labelSource.Accesses, Is.EqualTo(new[] { (CorePackId, TextKeyTable) }));
            Assert.That(decoded, Is.EqualTo(1));
            Assert.That(phases, Is.EqualTo(new[] { "core.init", "core.deinit" }));
            AssertStoppedAndFileReleased();
            File.WriteAllText(invalidFile, original);
            AssertSuccess(_host.Start(CreateCatalog(), DefaultEnabled, input));
            Assert.That(_host.Current.GetTable<LocalContentDemoItemRow>(ItemTable).Get(CoreItemKey).Limit, Is.EqualTo(20));
        }

        /// <summary>第二张 File 表的严格输入错误阻断业务发布，关闭后以原来源顺序恢复启动。</summary>
        [Test]
        public void DuplicateJsonMembersAbortTheBatchAndRestoreOriginalSourceOrder()
        {
            var phases = new List<string>();
            var input = CreateBindings(_root, phases.Add);
            var reads = new List<(string, string)>();
            foreach (var entry in input.DataParts.ToArray())
                input.DataParts[entry.Key] = new LocalContentDemoDataPart(new RecordingSource(entry.Value.Source, reads), entry.Value.Tables.ToArray());

            var catalog = CreateCatalog();
            AssertSuccess(_host.Start(catalog, DefaultEnabled, input));
            var reader = _host.Current.GetTable<LocalContentDemoItemRow>(ItemTable);
            Assert.That(reader.Get(CoreItemKey).Limit, Is.EqualTo(20));
            var successfulOrder = reads.ToArray();
            Assert.That(successfulOrder.Length, Is.GreaterThan(2));
            _host.Stop();
            AssertStoppedAndFileReleased();
            Assert.That(reader.TotalCount, Is.Zero);

            var file = Path.Combine(_root, CorePackId, TextKeyTable + ".json");
            var original = File.ReadAllText(file);
            File.WriteAllText(file, original.Replace("\"is_void\"", "\"is_void\":true,\"is_void\""));
            reads.Clear();
            phases.Clear();
            try
            {
                var failed = _host.Start(catalog, DefaultEnabled, input).Failures.Single();
                Assert.That((failed.Stage, failed.SourceId), Is.EqualTo(("Mount", CorePackId)));
                foreach (var token in new[] { CorePackId, TextKeyTable, "LoadFailed" }) StringAssert.Contains(token, failed.Message);
                Assert.That(reads, Is.EqualTo(successfulOrder.Take(2)));
                Assert.That(phases.Any(phase => phase.StartsWith("start:", StringComparison.Ordinal)), Is.False);
                AssertStoppedAndFileReleased();
                Assert.That(reader.TotalCount, Is.Zero);
            }
            finally { File.WriteAllText(file, original); }

            reads.Clear();
            AssertSuccess(_host.Start(catalog, DefaultEnabled, input));
            Assert.That(reads, Is.EqualTo(successfulOrder));
            Assert.That(_host.Current.GetTable<LocalContentDemoItemRow>(ItemTable).Get(CoreItemKey).Limit, Is.EqualTo(20));
            Assert.That(reader.TotalCount, Is.Zero);
        }

        /// <summary>同来源译表冲突或目标外行应阻断挂接；孤儿和待校验诊断本身不阻断。</summary>
        [TestCase("conflict", "DuplicateKey")]
        [TestCase("wrong-target", "demo.dlc:label.elixir")]
        [TestCase("orphan-and-pending", null)]
        public void TextPartReportsProvenanceAndRejectsOnlyStructuralFailures(string scenario, string failureDetail)
        {
            var phases = new List<string>();
            var input = CreateBindings(_root, phases.Add);
            var original = input.TextParts[(PatchPackId, ExtraPart)];
            const string orphan = "core:label.orphan";
            var key = scenario == "conflict" ? CoreTextKey : scenario == "wrong-target" ? DlcTextKey : orphan;
            input.TextParts[(PatchPackId, ExtraPart)] = new LocalContentDemoTextPart(original.TableName, new[]
            {
                new LocalContentDemoTextRow(key, new Dictionary<string, string> { ["en"] = "New label" })
            }, original.Columns.ToArray());
            if (failureDetail == null) input.TextTargetTables.Remove(DlcPackId);
            var report = _host.Start(CreateCatalog(), DefaultEnabled, input);
            if (failureDetail == null)
            {
                AssertSuccess(report);
                Assert.That(_host.Current.TextReports[PatchPackId + ":" + ExtraPart].OrphanKeys, Is.EqualTo(new[] { orphan }));
                Assert.That(_host.Current.TextReports[DlcPackId + ":" + NamePart].PendingTargets, Is.EqualTo(new[] { DlcPackId }));
                AssertHit(_host.Current.Text, orphan, "New label", "en", PatchPackId, ExtraPart);
                return;
            }
            var failure = report.Failures.Single();
            Assert.That((failure.Stage, failure.SourceId, failure.Step.Part.Key), Is.EqualTo(("Mount", PatchPackId, ExtraPart)));
            StringAssert.Contains(failureDetail, failure.Message);
            Assert.That(phases, Does.Contain("text:demo.patch:demo.names"));
            Assert.That(phases.Any(p => p.StartsWith("resolve:", StringComparison.Ordinal)), Is.False);
            AssertStoppedAndFileReleased();
            input.TextParts[(PatchPackId, ExtraPart)] = original;
            AssertSuccess(_host.Start(CreateCatalog(), DefaultEnabled, input));
            AssertHit(_host.Current.Text, ExtraTextKey, "Cloth Bandage", "en", PatchPackId, ExtraPart);
        }

        /// <summary>跨表引用缺失时不进入 Start；Core 和文件都被释放并可使用原 ID 重来。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ResolveMissingLabelOrTextBlocksAllStartSteps(bool missingText)
        {
            var phases = new List<string>();
            var input = CreateBindings(_root, phases.Add);
            var file = Path.Combine(_root, PatchPackId, ItemTable + ".json");
            var original = File.ReadAllText(file);
            if (missingText)
            {
                input.TextParts[(DlcPackId, NamePart)] = new LocalContentDemoTextPart("dlc_names", Array.Empty<LocalContentDemoTextRow>(),
                    input.TextParts[(DlcPackId, NamePart)].Columns.ToArray());
            }
            else File.WriteAllText(file, original.Replace(CoreTextKey, "core:label.missing"));
            var failure = _host.Start(CreateCatalog(), DefaultEnabled, input).Failures.Single();
            Assert.That((failure.Stage, failure.SourceId), Is.EqualTo(("Resolve", missingText ? DlcPackId : CorePackId)));
            StringAssert.Contains(missingText ? "Missing item text" : "Missing label row", failure.Message);
            Assert.That(phases, Does.Not.Contain("subscribe"));
            Assert.That(phases.Any(p => p.StartsWith("start:", StringComparison.Ordinal)), Is.False);
            Assert.That(phases.Last(), Is.EqualTo("core.deinit"));
            AssertStoppedAndFileReleased();
            File.WriteAllText(file, original);
            AssertSuccess(_host.Start(CreateCatalog(), DefaultEnabled, CreateBindings(_root)));
        }

        /// <summary>后续 Core 组件初始化抛错时，已登记并初始化的服务会被清理且文件解锁。</summary>
        [Test]
        public void CoreInitializationFailureDisposesAlreadyStartedUtilityAndAllowsRetry()
        {
            var serviceCalls = new List<string>();
            var utility = new ProbeLabelService("[Patch] ", serviceCalls);
            var input = CreateBindings(_root, phase =>
            {
                if (phase == "core.init") throw new InvalidOperationException("Injected Core init failure.");
            });
            input.LabelServices[(PatchPackId, LocalContentDemoHost.LabelServiceKey)] = () => utility;
            var failure = _host.Start(CreateCatalog(), DefaultEnabled, input).Failures.Single();
            Assert.That((failure.Stage, failure.SourceId), Is.EqualTo(("Mount", CorePackId)));
            StringAssert.Contains("Injected Core init failure", failure.Message);
            Assert.That(serviceCalls, Is.EqualTo(new[] { "[Patch] init", "[Patch] deinit" }));
            Assert.That(utility.Initialized, Is.False);
            AssertStoppedAndFileReleased();
            AssertSuccess(_host.Start(CreateCatalog(), DefaultEnabled, CreateBindings(_root)));
        }

        /// <summary>部分 Start 失败回滚订阅；清理也失败时同时报告两种错误并拒绝复用。</summary>
        [TestCase("subscribe", false)]
        [TestCase("start:demo.dlc", false)]
        [TestCase("start:demo.dlc", true)]
        public void PartialStartReportsRootAndCleanupFailuresAndContinuesReleasing(string faultPhase, bool cleanupFails)
        {
            var phases = new List<(string Name, bool Visible, int Active)>();
            var input = CreateBindings(_root, phase =>
            {
                phases.Add((phase, _host.Current != null, _host.ActivePackIds.Count));
                if (phase == faultPhase) throw new InvalidOperationException("Injected start failure.");
                if (cleanupFails && phase == "unsubscribe") throw new InvalidOperationException("Injected rollback failure.");
            });
            var report = _host.Start(CreateCatalog(), DefaultEnabled, input);
            Assert.That(report.Failures.Select(f => f.Stage), Is.EqualTo(cleanupFails ? new[] { "Start", "Rollback" } : new[] { "Start" }));
            StringAssert.Contains("Injected start failure", report.Failures[0].Message);
            if (cleanupFails) StringAssert.Contains("Injected rollback failure", report.Failures[1].Message);
            Assert.That(phases.All(p => !p.Visible && p.Active == 0), Is.True);
            Assert.That(phases.Select(p => p.Name), Does.Not.Contain("start:demo.patch"));
            Assert.That(phases.Where(p => p.Name == "unsubscribe" || p.Name == "core.deinit").Select(p => p.Name),
                Is.EqualTo(new[] { "unsubscribe", "core.deinit" }));
            Assert.That(CanOpenExclusively(), Is.True);
            Assert.That(_host.Current, Is.Null);
            Assert.That(_host.State, Is.EqualTo(cleanupFails ? PackState.Faulted : PackState.Stopped));
            var retry = _host.Start(CreateCatalog(), DefaultEnabled, CreateBindings(_root));
            if (cleanupFails) Assert.That(retry.Failures.Single().Stage, Is.EqualTo("State"));
            else AssertSuccess(retry);
        }

        /// <summary>正常 Stop 中 Core 清理抛错仍释放文件，旧会话不会重新公开。</summary>
        [Test]
        public void StopWithCoreDisposeFailureRevokesPublicationAndFaultsHost()
        {
            var revokedBeforeCleanup = false;
            var input = CreateBindings(_root, phase =>
            {
                if (phase != "core.deinit") return;
                revokedBeforeCleanup = _host.Current == null && _host.ActivePackIds.Count == 0;
                throw new InvalidOperationException("Injected Core disposal failure.");
            });
            AssertSuccess(_host.Start(CreateCatalog(), DefaultEnabled, input));
            var session = _host.Current;
            var failure = _host.Stop().Failures.Single();
            Assert.That(failure.Stage, Is.EqualTo("Stop"));
            StringAssert.Contains("Injected Core disposal failure", failure.Message);
            Assert.That(revokedBeforeCleanup, Is.True);
            Assert.That(session.State, Is.EqualTo(ArchitectureState.ShutdownFailed));
            Assert.That(_host.State, Is.EqualTo(PackState.Faulted));
            Assert.That(CanOpenExclusively(), Is.True);
            Assert.That(_host.Start(CreateCatalog(), DefaultEnabled, input).Failures.Single().Stage, Is.EqualTo("State"));
        }

        /// <summary>业务扩展关闭其 Core 架构后，不允许发布已经失效的批次。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ArchitectureShutdownBeforePublishRejectsBatch(bool atLastStart)
        {
            var utility = new ShutdownLabelService(!atLastStart);
            var phases = new List<string>();
            var input = CreateBindings(_root, phase =>
            {
                phases.Add(phase);
                if (atLastStart && phase == "start:core") utility.CloseArchitecture();
            });
            input.LabelServices[(CorePackId, LocalContentDemoHost.LabelServiceKey)] = () => utility;
            var report = _host.Start(CreateCatalog(), new[] { CorePackId }, input);

            // 确认执行了注入，不把无关的预检错误算作通过。
            Assert.That(utility.CloseAttempts, Is.EqualTo(1));
            Assert.That(report.Success, Is.False, "An architecture closed by a callback must not be published.");
            if (!atLastStart) Assert.That(phases, Does.Not.Contain("start:core"));
            AssertStoppedAndFileReleased();
        }

        /// <summary>公开文本视图只读，但仍提供完整查询与语言通知。</summary>
        [Test]
        public void PublishedTextViewDoesNotExposeCatalogOrRegistry()
        {
            AssertSuccess(_host.Start(CreateCatalog(), new[] { CorePackId }, CreateBindings(_root)));
            var text = _host.Current.Text;
            Assert.That(text, Is.Not.InstanceOf<LocalizationCatalog>());
            Assert.That(text, Is.Not.InstanceOf<ILocalizationRegistry>());
            var changes = new List<(string, string)>();
            text.LanguageChanged += change => changes.Add((change.OldLanguage, change.NewLanguage));
            Assert.That(text.Has(CoreTextKey), Is.True);
            Assert.That(text.TryGet(CoreTextKey, out var english), Is.True);
            Assert.That(english, Is.EqualTo("Potion"));
            _host.SetLanguage("fr");
            _host.SetLanguage("FR");
            Assert.That(changes, Is.EqualTo(new[] { ("en", "fr") }));
            Assert.That(text.Get(CoreTextKey), Is.EqualTo("Potion"));
            Assert.That(text.Format(CoreTextKey, "Ignored"), Is.EqualTo("Potion"));
            AssertHit(text, CoreTextKey, "Potion", "fr", CorePackId, NamePart);
        }

        /// <summary>先执行的监听者不能嵌套改语言或停机，后续监听者仍看到同一已提交会话。</summary>
        [Test]
        public void LanguageNotificationRejectsReentrantMutationBeforeNextListener()
        {
            AssertSuccess(_host.Start(CreateCatalog(), new[] { CorePackId }, CreateBindings(_root)));
            var session = _host.Current;
            var text = session.Text;
            var delivered = new List<(string Old, string New, string Language, PackState State, LocalContentDemoSession Current)>();
            var languageRejected = false;
            var stopRejected = false;
            var firstCalls = 0;
            text.LanguageChanged += _ =>
            {
                // 旧版可能递归进入这里；仅首次注入，保留后续事件供断言。
                if (++firstCalls != 1) return;
                try { _host.SetLanguage("ja"); }
                catch (InvalidOperationException) { languageRejected = true; }
                try { _host.Stop(); }
                catch (InvalidOperationException) { stopRejected = true; }
            };
            text.LanguageChanged += change => delivered.Add((change.OldLanguage, change.NewLanguage, text.Language, _host.State, _host.Current));

            _host.SetLanguage("fr");
            Assert.That(delivered, Is.EqualTo(new[] { ("en", "fr", "fr", PackState.Running, session) }));
            Assert.That(firstCalls, Is.EqualTo(1));
            Assert.That(languageRejected && stopRejected, Is.True, "Both reentrant operations must reject with InvalidOperationException.");
            Assert.That(_host.Current, Is.SameAs(session));
            Assert.That(text.Language, Is.EqualTo("fr"));
        }

        /// <summary>监听者间的异常路径不能把宿主永久锁在通知状态。</summary>
        [Test]
        public void ThrowingLanguageListenerDoesNotLeaveHostProtected()
        {
            AssertSuccess(_host.Start(CreateCatalog(), new[] { CorePackId }, CreateBindings(_root)));
            var text = _host.Current.Text;
            var fault = new InvalidOperationException("Injected language observer failure.");
            Action<LanguageChangedEvent> listener = _ => throw fault;
            text.LanguageChanged += listener;
            try
            {
                Assert.That(Assert.Throws<InvalidOperationException>(() => _host.SetLanguage("fr")), Is.SameAs(fault));
                Assert.That(text.Language, Is.EqualTo("fr"), "The committed language must survive a listener failure.");
            }
            finally { text.LanguageChanged -= listener; }

            _host.SetLanguage("ja");
            Assert.That(text.Language, Is.EqualTo("ja"));
            Assert.That(_host.State, Is.EqualTo(PackState.Running));
            AssertSuccess(_host.Stop());
            AssertStoppedAndFileReleased();
        }

        /// <summary>同一普通 Utility 不能同时归属两个批次，含首批正在 Init 的同步重入。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void SharedUtilityCannotBeClaimedBySecondHost(bool duringInit)
        {
            var second = new LocalContentDemoHost(_root);
            var calls = new List<string>();
            var secondInput = CreateBindings(_root);
            var catalog = CreateCatalog();
            var enabled = new[] { CorePackId };
            PackReport secondReport = null;
            var shared = new ProbeLabelService("[Shared] ", calls, () =>
            {
                if (duringInit && calls.Count == 1) secondReport = second.Start(catalog, enabled, secondInput);
            });
            secondInput.LabelServices[(CorePackId, LocalContentDemoHost.LabelServiceKey)] = () => shared;
            var firstInput = CreateBindings(_root);
            firstInput.LabelServices[(CorePackId, LocalContentDemoHost.LabelServiceKey)] = () => shared;

            try
            {
                AssertSuccess(_host.Start(catalog, enabled, firstInput));
                var first = _host.Current;
                if (!duringInit) secondReport = second.Start(catalog, enabled, secondInput);
                Assert.That(secondReport, Is.Not.Null);
                Assert.That(secondReport.Success, Is.False, "The second host claimed the first batch's Utility.");
                Assert.That(second.Current, Is.Null);
                Assert.That(second.ActivePackIds, Is.Empty);
                Assert.That(_host.Current, Is.SameAs(first));
                Assert.That(first.LabelService, Is.SameAs(shared));
                Assert.That(shared.Initialized, Is.True);
                Assert.That(shared.FormatLabel("Potion"), Is.EqualTo("[Shared] Potion"));
                Assert.That(first.Text.Get(CoreTextKey), Is.EqualTo("Potion"));
                Assert.That(calls, Is.EqualTo(new[] { "[Shared] init" }));
                AssertSuccess(second.Stop());
                Assert.That(shared.Initialized, Is.True);
                AssertSuccess(_host.Stop());
                AssertStoppedAndFileReleased();
                Assert.That(calls, Is.EqualTo(new[] { "[Shared] init", "[Shared] deinit" }));
                Assert.That(shared.Initialized, Is.False);

                // 只有原所有者成功清理后，第二宿主才可取得这个实例。
                AssertSuccess(second.Start(catalog, enabled, secondInput));
                Assert.That(second.Current.LabelService, Is.SameAs(shared));
                Assert.That(shared.Initialized, Is.True);
                AssertSuccess(second.Stop());
                Assert.That(calls, Is.EqualTo(new[] { "[Shared] init", "[Shared] deinit", "[Shared] init", "[Shared] deinit" }));
                Assert.That(shared.Initialized, Is.False);
                Assert.That(CanOpenExclusively(), Is.True);
            }
            finally { second.Stop(); }
        }

        /// <summary>验证文本值和实际语言、来源包及独立表 ID 同时正确。</summary>
        private static void AssertHit(ILocalizationReader text, string key, string value, string language, string source, string part)
        {
            Assert.That(text.TryResolve(key, out var hit), Is.True, key);
            Assert.That((hit.Text, hit.Language, hit.SourcePackId, hit.TableId), Is.EqualTo((value, language, source, source + ":" + part)));
        }

        /// <summary>成功断言附上完整失败条目，而不是只报告布尔值。</summary>
        private static void AssertSuccess(PackReport report) => Assert.That(report.Success, Is.True,
            string.Join("; ", report.Failures.Select(f => $"{f.Stage}/{f.SourceId}/{f.Step?.Part?.Key}: {f.Message}")));

        /// <summary>检查清理后的状态，以及 Windows 文件能否重新获得独占句柄。</summary>
        private void AssertStoppedAndFileReleased()
        {
            Assert.That(_host.Current, Is.Null);
            Assert.That(_host.ActivePackIds, Is.Empty);
            Assert.That(_host.State, Is.EqualTo(PackState.Stopped));
            Assert.That(CanOpenExclusively(), Is.True);
        }

        /// <summary>只对允许独占重新打开且资源真实存在的文件报告可用。</summary>
        private bool CanOpenExclusively()
        {
            try { using var file = File.Open(_resource, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return true; }
            catch (IOException) { return false; }
        }

        /// <summary>记录真实文件源的入口参数，不替换 Config 解码或提交路径。</summary>
        private sealed class RecordingSource : IDataPackDataSource
        {
            private readonly IDataPackDataSource _inner;
            private readonly List<(string, string)> _order;
            internal readonly List<(string, string)> Accesses = new();

            /// <summary>单独记录每个源的访问，同时允许多个 Part 汇总调用顺序。</summary>
            internal RecordingSource(IDataPackDataSource source, List<(string, string)> order = null) =>
                (_inner, _order) = (source, order);

            /// <summary>用原包 ID 委托文件读取。</summary>
            public JSONNode Load(DataPackId packId, string dataName)
            {
                var access = (packId.Value, dataName);
                Accesses.Add(access);
                _order?.Add(access);
                return _inner.Load(packId, dataName);
            }
        }

        /// <summary>持有真实 Core 架构，可从业务扩展回调主动请求关停。</summary>
        private sealed class ShutdownLabelService : ILocalContentLabelService, IBelongToArchitecture
        {
            private readonly bool _closeOnFormat;
            internal int CloseAttempts { get; private set; }
            public IArchitecture Architecture { get; set; }
            public bool Initialized { get; set; }

            /// <summary>选择在格式化时关停，或由最后一个 Start 回调触发。</summary>
            internal ShutdownLabelService(bool closeOnFormat) => _closeOnFormat = closeOnFormat;

            /// <summary>让 Core 正常完成初始化。</summary>
            public void Init() { }

            /// <summary>无需额外的 Utility 清理。</summary>
            public void Deinit() { }

            /// <summary>模拟扩展关停自身架构后仍正常返回结果。</summary>
            public string FormatLabel(string text)
            {
                if (_closeOnFormat) CloseArchitecture();
                return text;
            }

            /// <summary>证明试图关停的是 Core 注入的批次架构。</summary>
            internal void CloseArchitecture()
            {
                var architecture = Architecture ?? throw new InvalidOperationException("No bound architecture.");
                CloseAttempts++;
                architecture.Shutdown();
            }
        }

        /// <summary>可观测的真实 Core Utility，工厂返回实例而非生命周期桩。</summary>
        private sealed class ProbeLabelService : ILocalContentLabelService
        {
            private readonly string _prefix;
            private readonly List<string> _calls;
            private readonly Action _onInit;
            public bool Initialized { get; set; }

            /// <summary>绑定每个候选服务自己的输出、生命周期记录和可选同步回调。</summary>
            internal ProbeLabelService(string prefix, List<string> calls, Action onInit = null) =>
                (_prefix, _calls, _onInit) = (prefix, calls, onInit);

            /// <summary>先记录真实初始化，再注入同线程重入。</summary>
            public void Init()
            {
                _calls.Add(_prefix + "init");
                _onInit?.Invoke();
            }

            /// <summary>记录 Core 实例真实反初始化。</summary>
            public void Deinit() => _calls.Add(_prefix + "deinit");

            /// <summary>只有已实际初始化的 Core 实例能格式化业务标签。</summary>
            public string FormatLabel(string text) => Initialized ? _prefix + text : throw new InvalidOperationException("Utility was not initialized.");
        }
    }
}
