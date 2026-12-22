using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;

namespace NexusFramework.Localization.Tests
{
    /// <summary>验证目录覆盖、回退、格式化、来源追溯与单表查询基线。</summary>
    public sealed class LocalizationCatalogTests
    {
        private static readonly string[] Targets = { "core" };
        private const string Ok = "core:ui.ok", Other = "core:ui.other", Patch = "com.patch";
        private LocalizationCatalog mCatalog;

        [SetUp]
        public void Init()
        {
            mCatalog = new LocalizationCatalog();
            mCatalog.ReplaceSource("core", Targets, 0, "en", new Dictionary<string, string> { [Ok] = "OK", [Other] = "Hello {0}" });
            mCatalog.ReplaceSource("core", Targets, 0, "zh", new Dictionary<string, string> { [Ok] = "确认" });
        }

        [Test]
        public void IndependentCatalogResolvesTextAndVoicePathsWithoutLoadingResources()
        {
            const string voice = "core:greeting.voice";
            var directory = new LocalizationCatalog("en");
            directory.ReplaceSource("core", Targets, 0, "en", new Dictionary<string, string>
            {
                [Ok] = "Warrior", [Other] = "Starter", [voice] = "Audio/en/Hello"
            });
            directory.ReplaceSource("com.zh", Targets, 1, "zh", new Dictionary<string, string>
            {
                [Ok] = "战士", [voice] = "Audio/zh/Hello"
            });
            directory.SetLanguage("zh");
            directory.ReplaceSource(Patch, Targets, 5, "zh", new Dictionary<string, string>
            {
                [Ok] = "武士", [voice] = ""
            });
            Assert.IsTrue(directory.TryResolve(Ok, out var winner));
            Assert.AreEqual("武士", winner.Text);
            Assert.AreEqual(Patch, winner.SourcePackId);
            Assert.IsTrue(directory.TryResolve(voice, out var sound));
            Assert.AreEqual("com.zh", sound.SourcePackId);
            Assert.AreEqual("Audio/zh/Hello", sound.Text);
            Assert.IsTrue(directory.TryResolve(Other, out var fallback));
            Assert.AreEqual("en", fallback.Language);
            Assert.AreEqual("Starter", fallback.Text);
            Assert.IsTrue(directory.RemoveSource(Patch));
            Assert.AreEqual("战士", directory.Get(Ok));
            directory.SetLanguage("en");
            Assert.AreEqual("Warrior", directory.Get(Ok));
            Assert.AreEqual("Audio/en/Hello", directory.Get(voice));
        }

        [Test]
        public void ReloadingAPeerChangesTheWinnerOnlyAfterSuccessfulValidation()
        {
            void Put(string owner, string value) => mCatalog.ReplaceSource(owner, Targets, 4, "en",
                new Dictionary<string, string> { [Ok] = value });
            Put(Patch, "first");
            Put("com.peer", "second");
            Assert.AreEqual("second", mCatalog.Get(Ok));
            Assert.Throws<ArgumentException>(() => mCatalog.ReplaceSource(Patch, Targets, 4, "en",
                new Dictionary<string, string> { ["else:outside"] = "invalid" }));
            Assert.AreEqual("second", mCatalog.Get(Ok));
            Put(Patch, "reloaded");
            Assert.AreEqual("reloaded", mCatalog.Get(Ok));
            Put(Patch, null);
            Assert.AreEqual("second", mCatalog.Get(Ok));
        }

        [Test]
        public void PriorityTiesEmptyCellsAndInvalidInputsPreserveLowerLayers()
        {
            var patch = new Dictionary<string, string> { [Ok] = "Yes", [Other] = "" };
            mCatalog.ReplaceSource(Patch, Targets, 5, "EN", patch);
            patch[Ok] = "mutated";
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("Yes"));
            Assert.That(mCatalog.Format(Other, "A"), Is.EqualTo("Hello A"));
            mCatalog.ReplaceSource("com.tie", Targets, 5, "en", patch);
            mCatalog.ReplaceSource("com.low", Targets, 1, "en", patch);
            Assert.That(mCatalog.TryResolve(Ok, out var hit), Is.True);
            Assert.That((hit.SourcePackId, hit.Language, hit.Text), Is.EqualTo(("com.tie", "en", "mutated")));
            foreach (var key in new[] { "com.other:ui.ok", "core:X", "core:a:b", "core:", "core:ui ok", "bad" })
                StringAssert.Contains(key, Assert.Throws<ArgumentException>(() => mCatalog.ReplaceSource("com.tie", Targets, 5, "en",
                    new Dictionary<string, string> { [key] = "bad" })).Message);
            StringAssert.Contains("zz", Assert.Throws<ArgumentException>(() => mCatalog.ReplaceSource("com.tie", Targets, 5, "zz", patch)).Message);
            Assert.Throws<ArgumentException>(() => mCatalog.SetLanguage("en--GB"));
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("mutated"));
        }

        [Test]
        public void SwitchPublishesCompleteFallbackAndTracksMissingAndPackState()
        {
            Assert.That(new LocalizationCatalog(null, "ja").Language, Is.EqualTo("ja"));
            Assert.That(new LocalizationCatalog("fr", "ja").Language, Is.EqualTo("fr"));
            mCatalog.ReplaceSource(Patch, Targets, 7, "zh", new Dictionary<string, string> { [Ok] = "是" });
            var calls = 0;
            mCatalog.LanguageChanged += change =>
            {
                calls++;
                Assert.That((change.OldLanguage, change.NewLanguage), Is.EqualTo(("en", "zh-CN")));
                Assert.That(mCatalog.TryResolve(Ok, out var hit), Is.True);
                Assert.That((hit.SourcePackId, hit.Language, hit.Text), Is.EqualTo((Patch, "zh", "是")));
                Assert.That(mCatalog.Get(Other), Is.EqualTo("Hello {0}"));
            };
            mCatalog.SetLanguage("ZH_cn");
            mCatalog.SetLanguage("zh-CN");
            Assert.That(calls, Is.EqualTo(1));
            mCatalog.SetPackEnabled(Patch, false);
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("确认"));
            mCatalog.SetPackEnabled(Patch, true);
            mCatalog.SetPackEnabled("core", false);
            Assert.That(mCatalog.TryGet(Ok, out _), Is.False);
            Assert.That(mCatalog.Get(Ok), Is.EqualTo(Ok));
            Assert.That(mCatalog.Get(Ok), Is.EqualTo(Ok));
            Assert.That(mCatalog.DrainMissing(), Is.EqualTo(new[] { (Ok, "zh-CN") }));
            Assert.That(mCatalog.DrainMissing(), Is.Empty);
            mCatalog.SetPackEnabled("core", true);
            mCatalog.SetDefaultLanguage("ja");
            Assert.That(mCatalog.Has(Other), Is.False);
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("是"));
        }

        /// <summary>缺失格式键原样回退；只由 Get 和 Format 记账，并按当前语言去重。</summary>
        [TestCase("core:ui.missing")]
        [TestCase("core:ui.{0}")]
        [TestCase("core:ui.{name}")]
        public void FormatReturnsMissingKeyVerbatimAndTracksItOnce(string key)
        {
            mCatalog.SetLanguage("zh-CN");
            Assert.That(mCatalog.TryGet(key, out _), Is.False);
            Assert.That(mCatalog.Has(key), Is.False);
            Assert.That(mCatalog.TryResolve(key, out _), Is.False);
            // 无记录查询不能污染缺失队列；先单独验证 Format 确实记账。
            Assert.That(mCatalog.DrainMissing(), Is.Empty);
            Assert.That(mCatalog.Format(key, "Player"), Is.EqualTo(key));
            Assert.That(mCatalog.Format(key, "Other player"), Is.EqualTo(key));
            Assert.That(mCatalog.DrainMissing(), Is.EqualTo(new[] { (key, "zh-CN") }));
            Assert.That(mCatalog.Get(key), Is.EqualTo(key));
            Assert.That(mCatalog.Format(key, "Player"), Is.EqualTo(key));
            Assert.That(mCatalog.DrainMissing(), Is.EqualTo(new[] { (key, "zh-CN") }));
            Assert.That(mCatalog.DrainMissing(), Is.Empty);
        }

        /// <summary>回退语言的命中模板仍使用调用方区域性，且不记录为缺失。</summary>
        [Test]
        public void FormatUsesCurrentCultureForFallbackTemplate()
        {
            const string key = "core:ui.amount";
            mCatalog.ReplaceSource(Patch, Targets, 1, "en", new Dictionary<string, string> { [key] = "{0:F1}" });
            mCatalog.SetLanguage("zh-CN");
            var previous = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                // 回退查找英语模板，但格式化区域性仍是法语。
                Assert.That(mCatalog.Format(key, 12.5m), Is.EqualTo("12,5"));
                Assert.That(mCatalog.DrainMissing(), Is.Empty);
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = previous;
            }
        }

        /// <summary>实际命中的非法翻译模板仍报告格式化错误，而不是被当成缺失键。</summary>
        [Test]
        public void FormatDoesNotHideInvalidTranslationTemplate()
        {
            const string key = "core:ui.broken";
            mCatalog.ReplaceSource(Patch, Targets, 1, "en", new Dictionary<string, string> { [key] = "Hi {name}" });
            Assert.Throws<FormatException>(() => mCatalog.Format(key, "Player"));
            Assert.That(mCatalog.DrainMissing(), Is.Empty);
        }

        [Test]
        public void TableConflictsAreAtomicAndWholeLanguageReplacementStillWorks()
        {
            void Table(string id, string key, string value) => mCatalog.ReplaceTable(Patch, id, Targets, 2,
                new Dictionary<string, IReadOnlyDictionary<string, string>>
                {
                    ["en"] = new Dictionary<string, string> { [key] = value },
                    ["ja"] = new Dictionary<string, string> { [key] = value + " ja" }
                });
            Assert.Throws<ArgumentException>(() => Table("1", Ok, "bad"));
            Table("com.patch:a", Ok, "A");
            Table("com.patch:b", Other, "B");
            Assert.Throws<ArgumentException>(() => Table("com.patch:b", Ok, "conflict"));
            Assert.That(mCatalog.Get(Other), Is.EqualTo("B"));
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("A"));
            Table("com.patch:a", Ok, "new");
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("new"));
            mCatalog.ReplaceSource(Patch, Targets, 3, "EN", new Dictionary<string, string> { [Ok] = "whole" });
            Assert.That(mCatalog.Get(Other), Is.EqualTo("Hello {0}"));
            mCatalog.SetLanguage("ja");
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("new ja"));
            Assert.That(mCatalog.RemoveTable(Patch, "com.patch:a"), Is.True);
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("whole"));
            Assert.That(mCatalog.Get(Other), Is.EqualTo("B ja"));
            Assert.That(mCatalog.RemoveSource(Patch), Is.True);
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("OK"));
        }

        [Test]
        public void UnrelatedPackageRetainsViewsAndPartialTargetDisableFiltersOnlyItsRows()
        {
            var field = typeof(LocalizationCatalog).GetField("mViews", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var before = field.GetValue(mCatalog);
            mCatalog.SetPackEnabled("com.extra", false);
            Assert.That(field.GetValue(mCatalog), Is.SameAs(before));
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("OK"));
            const string extra = "com.extra:ui.ok";
            mCatalog.ReplaceTable(Patch, "com.patch:multi", new[] { "core", "com.extra" }, 10,
                new Dictionary<string, IReadOnlyDictionary<string, string>>
                {
                    ["en"] = new Dictionary<string, string> { [Ok] = "Yes", [Other] = "More", [extra] = "Extra" },
                    ["ja"] = new Dictionary<string, string> { [Ok] = "A", [extra] = "B", [Other] = "C" },
                    ["de"] = new Dictionary<string, string> { [extra] = "D" }
                });
            Assert.That(mCatalog.Has(extra), Is.False);
            Assert.That(mCatalog.Get(Ok), Is.EqualTo("Yes"));
            mCatalog.SetLanguage("ja");
            Assert.That(mCatalog.Has(extra), Is.False);
            Assert.That(mCatalog.Get(Other), Is.EqualTo("C"));
            mCatalog.SetPackEnabled("com.extra", true);
            Assert.That(mCatalog.Get(extra), Is.EqualTo("B"));
            mCatalog.SetPackEnabled("core", false);
            Assert.That(mCatalog.Has(Ok), Is.False);
            Assert.That(mCatalog.Get(extra), Is.EqualTo("B"));
            mCatalog.SetLanguage("de");
            Assert.That(mCatalog.Get(extra), Is.EqualTo("D"));
        }

        [Test]
        public void CollidingRowsWrapWithoutAliasingOrLosingFallbackOrigin()
        {
            // 两行共四槽，三个键都从末槽开始探测，第三个键必须未命中。
            var keys = new List<string>();
            for (var i = 0; i < 1024 && keys.Count < 3; i++)
            {
                var key = "core:probe." + i;
                if ((key.GetHashCode() & 3) == 3) keys.Add(key);
            }
            Assert.That(keys.Count, Is.EqualTo(3));
            var catalog = new LocalizationCatalog();
            catalog.ReplaceTable(Patch, "com.patch:rows", Targets, 0,
                new Dictionary<string, IReadOnlyDictionary<string, string>>
                {
                    ["en"] = new Dictionary<string, string> { [keys[0]] = "First", [keys[1]] = "Second" },
                    ["zh"] = new Dictionary<string, string> { [keys[0]] = "Local", [keys[1]] = "" }
                });
            catalog.SetLanguage("zh-CN");
            Assert.That(catalog.Get(keys[0]), Is.EqualTo("Local"));
            var copy = new string(keys[1].ToCharArray());
            Assert.That(catalog.TryResolve(copy, out var hit), Is.True);
            Assert.That((hit.Text, hit.Language, hit.SourcePackId, hit.TableId),
                Is.EqualTo(("Second", "en", Patch, "com.patch:rows")));
            Assert.That(catalog.TryGet(keys[2], out var text), Is.False);
            Assert.That(text, Is.Null);
            Assert.That(catalog.DrainMissing(), Is.Empty);
            Assert.That(catalog.Get(keys[2]), Is.EqualTo(keys[2]));
            Assert.That(catalog.DrainMissing(), Is.EqualTo(new[] { (keys[2], "zh-CN") }));
        }

        [Test]
        public void MeasureEightLanguagesBuildRebuildAndDirectHits()
        {
            const int size = 100000, probes = 1000000;
            var languages = new[] { "en", "zh", "ja", "fr", "de", "it", "es", "ko" };
            var input = new Dictionary<string, IReadOnlyDictionary<string, string>>();
            var keys = new string[size];
            for (var i = 0; i < size; i++) keys[i] = "core:k" + i;
            foreach (var tag in languages)
            {
                var texts = new Dictionary<string, string>(size);
                foreach (var key in keys) texts.Add(key, tag + key);
                input.Add(tag, texts);
            }
            var before = GC.GetTotalMemory(true);
            var timer = Stopwatch.StartNew();
            var catalog = new LocalizationCatalog();
            catalog.ReplaceTable("core", "core:bench", Targets, 0, input);
            timer.Stop();
            var build = timer.Elapsed.TotalMilliseconds;
            var bytes = GC.GetTotalMemory(true) - before;
            timer.Restart();
            catalog.ReplaceTable("core", "core:bench", Targets, 0, input);
            timer.Stop();
            var rebuild = timer.Elapsed.TotalMilliseconds;
            foreach (var tag in languages)
            {
                catalog.SetLanguage(tag);
                Assert.That(catalog.Get(keys[0]), Is.EqualTo(tag + keys[0]));
            }
            var hits = 0;
            timer.Restart();
            for (var i = 0; i < probes; i++) if (catalog.TryGet(keys[i % size], out _)) hits++;
            timer.Stop();
            var ns = timer.Elapsed.TotalMilliseconds * 1000000 / probes;
            TestContext.WriteLine($"{Environment.OSVersion}, CLR {Environment.Version}, {IntPtr.Size * 8} bit, CPUs={Environment.ProcessorCount}; " +
                $"{size} x 8; build={build:F2} ms; replace={rebuild:F2} ms; managed delta excluding input strings and dictionaries={bytes} B; " +
                $"{probes} hits={ns:F2} ns/op; budgets met (200 ms, 30 MB, 100 ns): {build <= 200 && rebuild <= 200 && bytes <= 30000000 && ns <= 100}");
            Assert.That(hits, Is.EqualTo(probes));
            GC.KeepAlive(input);
            GC.KeepAlive(catalog);
        }
    }
}
