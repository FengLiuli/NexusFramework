using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NexusFramework.Asset.Tests
{
    public sealed class AssetServiceTests
    {
        private sealed class Host : Architecture
        {
            private readonly IAssetLoader _loader;
            public override string ArchitectureType => "asset-probe";
            public Host(IAssetLoader loader)
            {
                _loader = loader;
                Initialize();
            }
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterService<IAssetService>(new AssetService(_loader));
            }
        }

        private sealed class Deferred : IAssetLoader
        {
            public int Releases;
            public readonly List<Action<LoadedAsset>> Calls = new();
            public void Begin(string key, Type type, Action<LoadedAsset> complete) => Calls.Add(complete);
            public void Resolve(int index, Texture2D texture, string error = null) =>
                Calls[index](new LoadedAsset(texture, () => Releases++, error));
        }

        private sealed class CountedResources : IAssetLoader
        {
            private readonly ResourcesAssetLoader _loader = new();
            public int Loads, Releases;

            public void Begin(string key, Type type, Action<LoadedAsset> complete)
            {
                Loads++;
                _loader.Begin(key, type, loaded =>
                {
                    if (loaded.Value == null) { complete(loaded); return; }
                    complete(new LoadedAsset(loaded.Value, () =>
                    {
                        loaded.Dispose();
                        Releases++;
                    }));
                });
            }
        }

        private static IAssetLease<Texture2D> ShowIcon(Host host, string key, Action<IAssetLease<Texture2D>> ready) =>
            host.GetService<IAssetService>().Load(key, ready);

        [Test]
        public void SameConsumerReadsAnImportedResourcesIconAndReleasesIt()
        {
            var key = "nf-icon-" + Guid.NewGuid().ToString("N");
            var root = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", key));
            Assert.AreEqual("Assets/" + key, root);
            try
            {
                AssetDatabase.CreateFolder(root, "Resources");
                var icon = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                icon.SetPixels(new[] { Color.green, Color.white, Color.blue, Color.green });
                icon.Apply();
                AssetDatabase.CreateAsset(icon, root + "/Resources/" + key + ".asset");
                AssetDatabase.SaveAssetIfDirty(icon);
                var loader = new CountedResources();
                using var host = new Host(loader);
                int callbacks = 0;
                var first = ShowIcon(host, key, lease => callbacks++);
                Assert.Null(first.Error);
                Assert.IsTrue(first.IsDone);
                Assert.That(first.Value.GetPixel(0, 0).g, Is.GreaterThan(.9f));
                var second = ShowIcon(host, key, lease => callbacks++);
                Assert.AreSame(first.Value, second.Value);
                Assert.AreEqual(2, callbacks);
                Assert.AreEqual(1, loader.Loads);
                first.Dispose();
                Assert.IsNull(first.Value);
                Assert.AreEqual(0, loader.Releases);
                Assert.IsTrue(second.Value != null);
                var id = second.Value.GetInstanceID();
                second.Dispose();
                second.Dispose();
                Assert.IsTrue(second.IsReleased);
                Assert.IsNull(second.Value);
                Assert.AreEqual(1, loader.Releases);
                // 编辑器可保留同一资源标识。分别观察原生驻留和服务自己的释放行为。
                bool resident = Array.Exists(Resources.FindObjectsOfTypeAll<Texture2D>(), v => v.GetInstanceID() == id);
                Debug.Log($"ASSET_ICON loads={loader.Loads} releases={loader.Releases} residentAfterRelease={resident}");
                using (var again = ShowIcon(host, key, null))
                {
                    Assert.AreEqual(2, loader.Loads);
                    Assert.IsTrue(again.Value != null);
                    Assert.That(again.Value.GetPixel(0, 0).g, Is.GreaterThan(.9f));
                }
                Assert.AreEqual(2, loader.Releases);
                using var missing = ShowIcon(host, key + "-missing", null);
                Assert.IsNull(missing.Value);
                StringAssert.Contains("not found", missing.Error);
            }
            finally { AssetDatabase.DeleteAsset(root); }
        }

        [Test]
        public void SharedRequestsCanReleaseBeforeAndDuringCompletion()
        {
            var loader = new Deferred();
            using var host = new Host(loader);
            var texture = new Texture2D(1, 1);
            try
            {
                int calls = 0;
                var early = ShowIcon(host, "icon", lease => calls += 10);
                var first = ShowIcon(host, "icon", lease => { calls++; lease.Dispose(); });
                var last = ShowIcon(host, "icon", lease => calls++);
                Assert.AreEqual(1, loader.Calls.Count);
                Assert.IsFalse(last.IsDone);
                early.Dispose();
                loader.Resolve(0, texture);
                Assert.AreEqual(2, calls);
                Assert.IsTrue(first.IsReleased);
                Assert.AreSame(texture, last.Value);
                Assert.AreEqual(0, loader.Releases);
                last.Dispose();
                last.Dispose();
                Assert.AreEqual(1, loader.Releases);
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        [Test]
        public void LateSuccessCannotReplaceANewRequestOrOutliveTheHost()
        {
            var loader = new Deferred();
            var texture = new Texture2D(1, 1);
            try
            {
                int calls = 0;
                var host = new Host(loader);
                using (host)
                {
                    ShowIcon(host, "key", lease => calls++).Dispose();
                    var current = ShowIcon(host, "key", lease => calls++);
                    loader.Resolve(0, texture);
                    Assert.AreEqual(1, loader.Releases);
                    Assert.IsFalse(current.IsDone);
                    loader.Resolve(1, texture);
                    Assert.AreEqual(1, calls);
                    var pending = ShowIcon(host, "another", lease => calls++);
                    host.Dispose();
                    Assert.IsTrue(current.IsReleased && pending.IsReleased);
                    Assert.AreEqual(2, loader.Releases);
                    loader.Resolve(2, texture);
                    Assert.AreEqual(3, loader.Releases);
                    Assert.AreEqual(1, calls);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        [Test]
        public void FailedLeaseDoesNotEvictARetry()
        {
            var loader = new Deferred();
            using var host = new Host(loader);
            var failed = ShowIcon(host, "potion", null);
            loader.Resolve(0, null, "unavailable");
            Assert.AreEqual("unavailable", failed.Error);
            Assert.AreEqual(1, loader.Releases);
            var retry = ShowIcon(host, "potion", null);
            failed.Dispose();
            var other = ShowIcon(host, "potion", null);
            Assert.AreEqual(2, loader.Calls.Count);
            retry.Dispose();
            other.Dispose();
            loader.Resolve(1, null, "late");
            Assert.AreEqual(2, loader.Releases);
        }
    }
}
