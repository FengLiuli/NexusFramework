using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.ContentPacks.Sdk;
using NUnit.Framework;

namespace NexusFramework.ContentPacks.Tests
{
    /// <summary>验证清单预检、计划裁决及 Runtime 整批启停的通用契约。</summary>
    public sealed class LocalPackRuntimeTests
    {
        private static readonly Version V1 = new Version(1, 0, 0);
        private static readonly Version V2 = new Version(2, 0, 0);
        private static readonly VersionRange Compatible = new VersionRange(V1, V2);
        private const string Renderer = "game.renderer";
        private const string Hooks = "game.hooks";

        private sealed class Host : ILocalPackHost
        {
            public readonly List<PackStep> Applied = new List<PackStep>();
            public readonly List<PackStep> Released = new List<PackStep>();
            public Action<PackStep> Applying;
            public Action<PackStep> Releasing;
            public int Prepared;

            public IPackOperation Prepare(PackStep step)
            {
                Prepared++;
                return new Operation(this, step);
            }

            private sealed class Operation : IPackOperation
            {
                private readonly Host _host;
                private readonly PackStep _step;

                public Operation(Host host, PackStep step)
                {
                    _host = host;
                    _step = step;
                }

                public void Apply()
                {
                    _host.Applied.Add(_step);
                    _host.Applying?.Invoke(_step);
                }

                public void Dispose()
                {
                    _host.Released.Add(_step);
                    _host.Releasing?.Invoke(_step);
                }
            }
        }

        private static BundleManifest Bundle(params PackManifest[] packs) => new BundleManifest("game.bundle", V1, packs);
        private static Dependency Needs(string id) => new Dependency(id, Compatible);

        [Test]
        public void ManifestRejectsInvalidKeysAndSnapshotsDeclarations()
        {
            Assert.Throws<ArgumentException>(() => new PackManifest("42", V1, 1, Compatible));
            Assert.Throws<ArgumentException>(() => new PackManifest("Game.Mod", V1, 1, Compatible));
            Assert.Throws<ArgumentException>(() => new PackManifest("game.mod", V1, 1, Compatible, services: new[] { "render" }));
            Assert.Throws<ArgumentException>(() => new ContentPart(PartKind.Resource, "game..atlas"));
            Assert.Throws<ArgumentException>(() => new VersionRange(V1, V1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PackManifest("core", V1, 1, Compatible));
            var keys = new[] { Renderer };
            var pack = new PackManifest("core", V1, 0, Compatible, services: keys);
            keys[0] = Hooks;
            Assert.AreEqual(Renderer, pack.Services.Single());
        }

        [Test]
        public void PartialBundleOrdersServicesMountsAndReleasesInReverse()
        {
            var host = new Host();
            var runtime = new LocalPackRuntime(host, new Dictionary<string, ServicePolicy>
            {
                [Renderer] = ServicePolicy.Replaceable, [Hooks] = ServicePolicy.Extensible
            });
            var core = new PackManifest("core", V1, 0, Compatible,
                services: new[] { Renderer, Hooks }, parts: new[] { new ContentPart(PartKind.Data, "core.tables") });
            var patch = new PackManifest("mod.patch", V1, 2, Compatible, new[] { Needs("core") }, new[]
            {
                new ContentPart(PartKind.Text, "mod.translations", "core"),
                new ContentPart(PartKind.Data, "mod.tables"),
                new ContentPart(PartKind.Resource, "mod.atlas")
            }, new[] { Renderer, Hooks });
            var disabled = new PackManifest("mod.disabled", V1, 1, new VersionRange(V2, new Version(3, 0, 0)),
                services: new[] { "game.unknown" });
            var catalog = new[]
            {
                new BundleManifest("mod.bundle", V1, new[] { patch, disabled }, new[] { Needs("game.bundle") }),
                Bundle(core)
            };
            Assert.IsTrue(runtime.Start(catalog, new[] { patch.Id, core.Id }).Success);
            CollectionAssert.AreEqual(new[] { "core", "mod.patch" }, runtime.ActivePackIds);
            CollectionAssert.AreEqual(new[]
            {
                "core:game.hooks", "mod.patch:game.renderer", "mod.patch:game.hooks",
                "mod.patch:mod.atlas", "core:core.tables", "mod.patch:mod.tables", "mod.patch:mod.translations",
                "core:Resolve", "mod.patch:Resolve", "core:Start", "mod.patch:Start"
            }, host.Applied.Select(s => s.Pack.Id + ":" + (s.ServiceKey ?? s.Part?.Key ?? s.Phase.ToString())));
            var text = host.Applied.Single(s => s.Part?.Kind == PartKind.Text);
            Assert.AreEqual("core", text.Part.TargetPackId);
            Assert.AreEqual("mod.bundle", text.BundleId);
            Assert.AreEqual(2, text.Pack.Priority);
            Assert.IsFalse(runtime.Start(catalog, new[] { core.Id }).Success);
            Assert.IsTrue(runtime.Stop().Success);
            Assert.IsTrue(runtime.Stop().Success);
            CollectionAssert.AreEqual(host.Applied.AsEnumerable().Reverse(), host.Released);
            Assert.IsEmpty(runtime.ActivePackIds);
            Assert.IsTrue(runtime.Start(catalog, new[] { core.Id }).Success);
            CollectionAssert.AreEqual(new[] { "core" }, runtime.ActivePackIds);
            Assert.IsTrue(runtime.Stop().Success);
        }

        /// <summary>验证 Runtime 的活动来源只在全批完成后发布，并在首次释放前撤销。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ActiveIdsRemainPrivateDuringApplyAndRelease(bool failLastStart)
        {
            var core = new PackManifest("core", V1, 0, Compatible,
                parts: new[] { new ContentPart(PartKind.Resource, "core.file") });
            var patch = new PackManifest("mod.patch", V1, 1, Compatible, new[] { Needs(core.Id) },
                new[] { new ContentPart(PartKind.Text, "mod.text", core.Id) });
            var catalog = new[] { Bundle(core, patch) };
            var enabled = new[] { patch.Id, core.Id };
            var host = new Host();
            var runtime = new LocalPackRuntime(host);
            var applyViews = new List<(PackState State, int Count)>();
            var releaseViews = new List<(PackState State, int Count)>();
            host.Applying = step =>
            {
                applyViews.Add((runtime.State, runtime.ActivePackIds.Count));
                if (failLastStart && step.Phase == PackPhase.Start && step.Pack.Id == patch.Id)
                    throw new InvalidOperationException("Injected final start failure.");
            };
            host.Releasing = _ => releaseViews.Add((runtime.State, runtime.ActivePackIds.Count));

            var report = runtime.Start(catalog, enabled);
            Assert.That(report.Success, Is.EqualTo(!failLastStart));
            if (failLastStart)
            {
                Assert.That(report.Failures.Single().Stage, Is.EqualTo("Start"));
                Assert.That(report.Failures.Single().SourceId, Is.EqualTo(patch.Id));
                Assert.That(runtime.State, Is.EqualTo(PackState.Stopped));
            }
            else
            {
                Assert.That(runtime.ActivePackIds, Is.EqualTo(new[] { core.Id, patch.Id }));
                Assert.That(runtime.Stop().Success, Is.True);
            }

            // 失败的 Apply 也必须入栈并释放，且释放期间活动来源不可借用。
            Assert.That(applyViews, Has.Count.EqualTo(6));
            Assert.That(applyViews, Is.All.EqualTo((PackState.Starting, 0)));
            Assert.That(releaseViews, Has.Count.EqualTo(applyViews.Count));
            Assert.That(releaseViews, Is.All.EqualTo((PackState.Stopping, 0)));
            Assert.That(host.Released, Is.EqualTo(host.Applied.AsEnumerable().Reverse()));
            Assert.That(runtime.ActivePackIds, Is.Empty);
        }

        [Test]
        public void EqualPrioritiesUseReadyDependencyThenOrdinalOrder()
        {
            var runtime = new LocalPackRuntime(new Host());
            var a = new PackManifest("mod.a", V1, 1, Compatible, new[] { Needs("mod.z") });
            var b = new PackManifest("mod.b", V1, 1, Compatible);
            var z = new PackManifest("mod.z", V1, 1, Compatible);
            Assert.IsTrue(runtime.Start(new[] { Bundle(z, a, b) }, new[] { a.Id, z.Id, b.Id }).Success);
            CollectionAssert.AreEqual(new[] { b.Id, z.Id, a.Id }, runtime.ActivePackIds);
            Assert.IsTrue(runtime.Stop().Success);
        }

        [Test]
        public void PreflightAggregatesVersionDependencyCyclePriorityAndTargetFailures()
        {
            var host = new Host();
            var runtime = new LocalPackRuntime(host);
            var a = new PackManifest("mod.a", V1, 1, new VersionRange(new Version(0, 0, 0), V1),
                new[] { Needs("mod.b"), Needs("mod.disabled") }, new[] { new ContentPart(PartKind.Text, "mod.text", "mod.disabled") });
            var b = new PackManifest("mod.b", V2, 2, Compatible, new[] { Needs(a.Id) });
            var bundle = new BundleManifest("mod.bundle", V1,
                new[] { a, b, new PackManifest("mod.disabled", V1, 1, Compatible) }, new[] { Needs("other.bundle") });
            var report = runtime.Start(new[] { bundle }, new[] { a.Id, b.Id, "mod.unknown" });
            var messages = string.Join(";", report.Failures.Select(f => f.Message));
            foreach (var expected in new[] { "SDK", "Incompatible dependency mod.b", "cycle", "higher priority",
                         "Inactive text target", "Missing active dependency mod.disabled", "other.bundle", "not found" })
                StringAssert.Contains(expected, messages);
            Assert.AreEqual(0, host.Prepared);
            Assert.AreEqual(PackState.Stopped, runtime.State);
        }

        [Test]
        public void BundleCyclesVersionMismatchAndDuplicateSourcesRejectCatalog()
        {
            var host = new Host();
            var a = new PackManifest("mod.a", V1, 1, Compatible);
            var b = new PackManifest("mod.b", V1, 1, Compatible);
            var report = new LocalPackRuntime(host).Start(new[]
            {
                new BundleManifest("bundle.a", V2, new[] { a }, new[] { Needs("bundle.b") }),
                new BundleManifest("bundle.b", V1, new[] { b, a }, new[] { Needs("bundle.a") })
            }, new[] { a.Id, b.Id });
            Assert.IsTrue(report.Failures.Any(f => f.Message.Contains("Duplicate pack")));
            Assert.IsTrue(report.Failures.Any(f => f.Message.Contains("Incompatible dependency bundle.a")));
            Assert.AreEqual(2, report.Failures.Count(f => f.Message.Contains("cycle")));
            Assert.AreEqual(0, host.Prepared);
        }

        [Test]
        public void TiedReservedAndUnknownServicesAbortBeforeRegistration()
        {
            var host = new Host();
            var runtime = new LocalPackRuntime(host, new Dictionary<string, ServicePolicy>
            {
                [Renderer] = ServicePolicy.Replaceable, [Hooks] = ServicePolicy.Reserved
            });
            var a = new PackManifest("mod.a", V1, 1, Compatible, services: new[] { Renderer, Hooks });
            var b = new PackManifest("mod.b", V1, 1, Compatible, services: new[] { Renderer, "game.unknown" });
            var report = runtime.Start(new[] { Bundle(a, b) }, new[] { a.Id, b.Id });
            Assert.AreEqual(3, report.Failures.Count);
            Assert.IsTrue(report.Failures.Any(f => f.Message.Contains("game.renderer tied at 1: mod.a, mod.b")));
            Assert.AreEqual(0, host.Prepared);
        }

        [Test]
        public void PartialMountRollsBackFailingStepAndAllowsCleanRetry()
        {
            var host = new Host();
            var runtime = new LocalPackRuntime(host);
            var pack = new PackManifest("mod.a", V1, 1, Compatible, parts: new[]
            {
                new ContentPart(PartKind.Resource, "mod.assets"), new ContentPart(PartKind.Data, "mod.rows")
            });
            host.Applying = s => { if (s.Part?.Kind == PartKind.Data) throw new InvalidOperationException("Load failed."); };
            var report = runtime.Start(new[] { Bundle(pack) }, new[] { pack.Id });
            Assert.AreEqual("mod.rows", report.Failures.Single().Step.Part.Key);
            Assert.AreEqual(2, host.Applied.Count);
            CollectionAssert.AreEqual(host.Applied.AsEnumerable().Reverse(), host.Released);
            Assert.AreEqual(PackState.Stopped, runtime.State);
            host.Applying = null;
            Assert.IsTrue(runtime.Start(new[] { Bundle(pack) }, new[] { pack.Id }).Success);
            Assert.IsTrue(runtime.Stop().Success);
        }

        [Test]
        public void StartupAndRollbackFailuresAreReportedAndPoisonReuse()
        {
            var host = new Host();
            var runtime = new LocalPackRuntime(host);
            var pack = new PackManifest("mod.a", V1, 1, Compatible);
            host.Applying = s => { if (s.Phase == PackPhase.Start) throw new InvalidOperationException("Start failed."); };
            host.Releasing = s => throw new InvalidOperationException("Cleanup failed.");
            var report = runtime.Start(new[] { Bundle(pack) }, new[] { pack.Id });
            CollectionAssert.AreEqual(new[] { "Start", "Rollback", "Rollback" }, report.Failures.Select(f => f.Stage));
            CollectionAssert.AreEqual(host.Applied.AsEnumerable().Reverse(), host.Released);
            Assert.AreEqual(PackState.Faulted, runtime.State);
            Assert.IsFalse(runtime.Start(new[] { Bundle(pack) }, new[] { pack.Id }).Success);
        }

        [Test]
        public void StopRejectsReentryAndContinuesAfterReleaseFailure()
        {
            var host = new Host();
            var runtime = new LocalPackRuntime(host);
            var pack = new PackManifest("mod.a", V1, 1, Compatible);
            PackReport nestedStart = null, nestedStop = null;
            host.Applying = s => nestedStart = runtime.Start(new[] { Bundle(pack) }, new[] { pack.Id });
            host.Releasing = s =>
            {
                nestedStop = runtime.Stop();
                if (s.Phase == PackPhase.Start) throw new InvalidOperationException("Stop failed.");
            };
            Assert.IsTrue(runtime.Start(new[] { Bundle(pack) }, new[] { pack.Id }).Success);
            var report = runtime.Stop();
            Assert.AreEqual("State", nestedStart.Failures.Single().Stage);
            Assert.AreEqual("State", nestedStop.Failures.Single().Stage);
            Assert.AreEqual("Stop", report.Failures.Single().Stage);
            Assert.AreEqual(PackState.Faulted, runtime.State);
            CollectionAssert.AreEqual(host.Applied.AsEnumerable().Reverse(), host.Released);
        }
    }
}
