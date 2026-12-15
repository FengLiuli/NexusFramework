#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NexusFramework.Config.Demo;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.TestTools;

namespace NexusFramework.Config.Tests
{
    [PrebuildSetup(typeof(LocalConfigCatalogFixture))]
    [PostBuildCleanup(typeof(LocalConfigCatalogFixture))]
    public sealed class AddressablesDataPackSourceTests
    {
        private static readonly DataPackId sCore = new("core");
        private static readonly DataPackId sOverlay = new("com.nexus.resources");
        private static readonly DataPackRowBinding sBinding = DataPackRowBinding.Create(new[]
        {
            new DataPackColumn("ID", DataPackColumnType.String),
            new DataPackColumn("is_void", DataPackColumnType.Boolean),
            new DataPackColumn("stack_limit", DataPackColumnType.Int32)
        }, row => row["stack_limit"].AsInt);

        private IResourceLocator mLocator;
        private ResourceManager mManager;

        [SetUp]
        public void SetUp()
        {
            mLocator = LocalConfigCatalogFixture.Open();
            mManager = new ResourceManager();
            mManager.ResourceProviders.Add(new AssetBundleProvider());
            mManager.ResourceProviders.Add(new BundledAssetProvider());
        }

        [TearDown]
        public void TearDown() => mManager?.Dispose();

        [UnityTest]
        public IEnumerator RealCatalogFeedsGeneratedConfigDemoAndDoesNotKeepAssetHandles()
        {
            using var source = new AddressablesDataPackSource(mLocator, mManager);
            const string table = LocalConfigCatalogFixture.TableName;
            Assert.Throws<InvalidOperationException>(() => source.Load(sCore, table));
            var witness = Acquire($"DataPacks/core/{table}");
            try
            {
                var first = source.PreloadAsync(sCore, table);
                Assert.That(source.PreloadAsync(sCore, table), Is.SameAs(first));
                if (!first.IsCompleted)
                    Assert.Throws<InvalidOperationException>(() => source.Load(sCore, table));
                yield return Await(Task.WhenAll(first, source.PreloadAsync(sOverlay, table)));
                Assert.That(witness.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
                Assert.That(witness.IsValid(), Is.True);
                mManager.Release(witness);
                Assert.That(witness.IsValid(), Is.False, "The source still held a TextAsset handle after preload.");
                Assert.That(ConfigDemoRunner.Verify(source), Does.Contain("\"tonic\":24").And.Contain("AlreadyRegistered"));
            }
            finally
            {
                if (witness.IsValid()) mManager.Release(witness);
            }
        }

        /// <summary>同一真 Catalog 内共用严格字符层解析；坏输入路径也释放真实 TextAsset 句柄。</summary>
        [UnityTest]
        public IEnumerator RealCatalogPreservesCharactersAndRejectsDecodedDuplicateMembers()
        {
            using var source = new AddressablesDataPackSource(mLocator, mManager);
            const string valid = "tbconfigresourcesstrict";
            const string duplicate = "tbconfigresourcesduplicate";
            var witness = Acquire($"DataPacks/core/{duplicate}");
            try
            {
                yield return Await(Task.WhenAll(source.PreloadAsync(sCore, valid), source.PreloadAsync(sCore, duplicate)));
                Assert.That(witness.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
                mManager.Release(witness);
                Assert.That(witness.IsValid(), Is.False, "The parser failure retained a TextAsset operation.");
                var row = source.Load(sCore, valid)[0];
                Assert.That(row["literal"].Value, Is.EqualTo("a﻿汉\U0001F680"));
                Assert.That(row["value"].AsInt, Is.EqualTo(24));
                using var host = new TestArchitecture();
                host.Initialize();
                var result = host.GetModel<TableModel>().RegisterDataPack(new DataPackEntry(sCore, 0,
                    new DataPackTableDeclaration(duplicate, sBinding)), source);
                Assert.That(result.Accepted, Is.True);
                Assert.That(result.Tables[0].Diagnostic?.Code, Is.EqualTo(DataPackDiagnosticCode.LoadFailed));
                Assert.That(result.Tables[0].Diagnostic?.Message, Does.Contain(duplicate));
            }
            finally
            {
                if (witness.IsValid()) mManager.Release(witness);
            }
        }

        [UnityTest]
        public IEnumerator MissingAddressAndReadOrFormatFailuresReachDistinctTableDiagnostics()
        {
            using var source = new AddressablesDataPackSource(mLocator, mManager);
            var knownErrors = new List<Exception>();
            var oldHandler = ResourceManager.ExceptionHandler;
            ResourceManager.ExceptionHandler = (_, error) => knownErrors.Add(error);
            try
            {
                // 真正的 BundledAssetProvider 从有效 bundle 读取不存在的内部资产，确定性触发失败。
                var witness = Acquire("DataPacks/core/tbunreadable");
                try
                {
                    yield return Await(source.PreloadAsync(sCore, "tbunreadable"));
                    Assert.That(witness.Status, Is.EqualTo(AsyncOperationStatus.Failed));
                    Assert.That(knownErrors, Is.Not.Empty);
                    mManager.Release(witness);
                    Assert.That(witness.IsValid(), Is.False, "The failed operation retained the adapter's reference.");
                }
                finally
                {
                    if (witness.IsValid()) mManager.Release(witness);
                }
            }
            finally
            {
                ResourceManager.ExceptionHandler = oldHandler;
            }

            yield return Await(Task.WhenAll(source.PreloadAsync(sCore, "tbmissing"),
                source.PreloadAsync(sCore, "tbbadjson"), source.PreloadAsync(sCore, "tbwrongtype")));
            Assert.That(ReferenceEquals(source.Load(sCore, "tbmissing"), null), Is.True);
            using var host = new TestArchitecture();
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var pack = new DataPackEntry(sCore, 0, new DataPackTableDeclaration("tbmissing", sBinding),
                new DataPackTableDeclaration("tbunreadable", sBinding), new DataPackTableDeclaration("tbbadjson", sBinding),
                new DataPackTableDeclaration("tbwrongtype", sBinding), new DataPackTableDeclaration("tbnotrequested", sBinding));
            var result = model.RegisterDataPack(pack, source);
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.MissingTableData));
            for (var i = 1; i < result.Tables.Count; i++)
                Assert.That(result.Tables[i].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.LoadFailed));
            Assert.That(result.Tables[1].Diagnostic.Message, Does.Contain("tbunreadable"));
            Assert.That(result.Tables[2].Diagnostic.Message, Does.Contain("JSON"));
            Assert.That(result.Tables[3].Diagnostic.Message, Does.Contain("not a TextAsset"));
            Assert.That(result.Tables[4].Diagnostic.Message, Does.Contain("not ready"));
        }

        [UnityTest]
        public IEnumerator CustomAddressAndDisposeReleaseWithoutPublishingInput()
        {
            const string table = LocalConfigCatalogFixture.TableName;
            var path = $"DataPacks/core/{table}";
            var witness = Acquire(path);
            try
            {
                using var source = new AddressablesDataPackSource(mLocator, mManager, (_, _) => path);
                var pending = source.PreloadAsync(sCore, "tbremapped");
                source.Dispose();
                Assert.Throws<ObjectDisposedException>(() => source.Load(sCore, "tbremapped"));
                yield return Await(pending);
                Assert.That(witness.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
                mManager.Release(witness);
                Assert.That(witness.IsValid(), Is.False, "Disposal left an in-flight handle referenced.");
            }
            finally
            {
                if (witness.IsValid()) mManager.Release(witness);
            }
        }

        [Test]
        public void MissingTextProviderDoesNotStartTheInvalidBundleDependency()
        {
            mManager.ResourceProviders.RemoveAt(1);
            var requests = 0;
            mManager.RegisterDiagnosticCallback(_ => requests++);
            using var source = new AddressablesDataPackSource(mLocator, mManager);
            var completion = source.PreloadAsync(sCore, "tbmissingprovider");
            Assert.That(completion.IsCompleted, Is.True);
            var failure = Assert.Throws<InvalidOperationException>(() => source.Load(sCore, "tbmissingprovider"));
            Assert.That(failure.Message, Does.Contain("No TextAsset provider"));
            Assert.That(requests, Is.Zero);
        }

        [Test]
        public void DisposalInsideAddressMappingDoesNotStartAnyAssetRequest()
        {
            var requests = 0;
            mManager.RegisterDiagnosticCallback(_ => requests++);
            AddressablesDataPackSource source = null;
            source = new AddressablesDataPackSource(mLocator, mManager, (_, _) =>
            {
                source.Dispose();
                return $"DataPacks/core/{LocalConfigCatalogFixture.TableName}";
            });
            using (source)
            {
                Assert.That(source.PreloadAsync(sCore, "tbremapped").IsCompleted, Is.True);
                Assert.Throws<ObjectDisposedException>(() => source.Load(sCore, "tbremapped"));
                Assert.That(requests, Is.Zero);
            }
        }

        private AsyncOperationHandle<TextAsset> Acquire(string address)
        {
            Assert.That(mLocator.Locate(address, typeof(TextAsset), out var locations), Is.True, address);
            return mManager.ProvideResource<TextAsset>(locations[0]);
        }

        private static IEnumerator Await(Task task)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!task.IsCompleted && DateTime.UtcNow < deadline) yield return null;
            Assert.That(task.IsCompleted, Is.True, "Timed out while waiting for the local catalog.");
            task.GetAwaiter().GetResult();
        }

        private sealed class TestArchitecture : Architecture
        {
            public override string ArchitectureType => "ConfigAddressablesTest";
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(new TableModel());
            }
        }
    }

    // 使用标准 Catalog 与真正的 AssetBundle provider；不创建 AddressableAssetSettings 或修改默认加载模式。
    public sealed class LocalConfigCatalogFixture : IPrebuildSetup, IPostBuildCleanup
    {
        private const string SessionKey = "NexusFramework.Config.Addressables.Fixture";
        private const string BundleName = "config_inputs.bundle";
        private const string BundleKey = "config-fixture-bundle";
        internal const string TableName = "tbconfigdemoprobe";

        public void Setup()
        {
            Cleanup();
            var token = Guid.NewGuid().ToString("N");
            var folder = $"Assets/__NfConfigAddressables_{token}";
            var output = Directory.CreateDirectory(FixturePath(token)).FullName;
            SessionState.SetString(SessionKey, token);
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            try
            {
                var baseAsset = folder + "/base.json";
                var overlayAsset = folder + "/overlay.json";
                var badJson = folder + "/bad.json";
                var strict = folder + "/strict.json";
                var duplicate = folder + "/duplicate.json";
                File.Copy(Path.Combine(Application.dataPath, $"ConfigDemo/Resources/DataPacks/core/{TableName}.json"), baseAsset);
                File.Copy(Path.Combine(Application.dataPath, $"ConfigDemo/Resources/DataPacks/com.nexus.resources/{TableName}.json"), overlayAsset);
                File.WriteAllText(badJson, "[][{}]");
                // 将 EditMode 同一字符夹具打入真 bundle；另用转义等价列名覆盖重复检测。
                File.Copy(Path.Combine(Application.dataPath, "Tests/ConfigDataPacks/Editor/Resources/DataPacks/core/tbconfigresourcesstrict.json"), strict);
                File.WriteAllText(duplicate, "[{\"ID\":\"core:item.strict\",\"is_void\":false,\"stack_limit\":24,\"stack_\\u006cimit\":900}]");
                var inputs = new[] { baseAsset, overlayAsset, badJson, strict, duplicate };
                foreach (var path in inputs) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var bundles = new[] { new AssetBundleBuild { assetBundleName = BundleName, assetNames = inputs } };
                if (BuildPipeline.BuildAssetBundles(output, bundles, BuildAssetBundleOptions.None, EditorUserBuildSettings.activeBuildTarget) == null)
                    throw new InvalidOperationException("Could not build the Config Addressables test bundle.");
                var bundlePath = Path.Combine(output, BundleName).Replace('\\', '/');
                var entries = new List<ContentCatalogDataEntry>
                {
                    new(typeof(IAssetBundleResource), bundlePath, typeof(AssetBundleProvider).FullName, new[] { BundleKey },
                        extraData: new AssetBundleRequestOptions { BundleName = BundleName }),
                    Asset($"DataPacks/core/{TableName}", baseAsset),
                    Asset($"DataPacks/com.nexus.resources/{TableName}", overlayAsset),
                    Asset("DataPacks/core/tbbadjson", badJson),
                    Asset("DataPacks/core/tbconfigresourcesstrict", strict),
                    Asset("DataPacks/core/tbconfigresourcesduplicate", duplicate),
                    Asset("DataPacks/core/tbunreadable", folder + "/absent.json"),
                    new(typeof(IAssetBundleResource), Path.Combine(output, "absent.bundle").Replace('\\', '/'),
                        typeof(AssetBundleProvider).FullName, new[] { "absent-bundle" },
                        extraData: new AssetBundleRequestOptions { BundleName = "absent.bundle" }),
                    new(typeof(TextAsset), baseAsset.ToLowerInvariant(), typeof(BundledAssetProvider).FullName,
                        new[] { "DataPacks/core/tbmissingprovider" }, new[] { "absent-bundle" }),
                    new(typeof(Texture2D), folder + "/not-a-texture.png", typeof(BundledAssetProvider).FullName,
                        new[] { "DataPacks/core/tbwrongtype" }, new[] { BundleKey })
                };
                var catalog = new ContentCatalogData(entries, "NexusFramework.Config.LocalTest");
                File.WriteAllText(Path.Combine(output, "catalog.json"), JsonUtility.ToJson(catalog));
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        public void Cleanup()
        {
            var token = SessionState.GetString(SessionKey, string.Empty);
            SessionState.EraseString(SessionKey);
            if (!Guid.TryParseExact(token, "N", out _)) return;
            var output = FixturePath(token);
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        }

        internal static IResourceLocator Open()
        {
            var token = SessionState.GetString(SessionKey, string.Empty);
            if (!Guid.TryParseExact(token, "N", out _)) throw new InvalidOperationException("The local fixture was not built.");
            var path = Path.Combine(FixturePath(token), "catalog.json");
            return JsonUtility.FromJson<ContentCatalogData>(File.ReadAllText(path)).CreateLocator();
        }

        private static string FixturePath(string token) => Path.GetFullPath(Path.Combine(Application.dataPath, "../Temp/NfConfigAddressables", token));

        private static ContentCatalogDataEntry Asset(string address, string path) =>
            new(typeof(TextAsset), path.ToLowerInvariant(), typeof(BundledAssetProvider).FullName, new[] { address }, new[] { BundleKey });
    }
}
#endif
