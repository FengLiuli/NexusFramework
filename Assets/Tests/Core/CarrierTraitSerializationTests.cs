using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;

namespace NexusFramework.Core.Tests
{
    /// <summary>
    ///     普通 Trait：有字段、无自定义构造函数。
    /// </summary>
    [Serializable]
    public class SerializationTestTrait : DataTrait, ICarrierNumericTrait
    {
        public double value;
        public string label;

        public bool TryGetValue(string key, out double result)
        {
            result = key == nameof(value) ? value : 0;
            return key == nameof(value);
        }

        public bool TrySetValue(string key, double result)
        {
            if (key != nameof(value)) return false;
            value = result;
            return true;
        }
    }

    [Serializable]
    public class MutableCollectionTestTrait : DataTrait
    {
        public List<int> values = new();
    }

    // 自定义描述只写数值对象，不依赖 Unity 自动序列化外层字段。
    public sealed class RuntimeStatsTestTrait : ScriptableObjectDataTrait, ICarrierNumericTrait
    {
        [NonSerialized] public SerializationTestTrait stats = new();

        public override string ToJson() => stats.ToJson();
        public override void FromJson(string json) => stats.FromJson(json);
        public bool TryGetValue(string key, out double value) => stats.TryGetValue(key, out value);
        public bool TrySetValue(string key, double value) => stats.TrySetValue(key, value);
    }

    /// <summary>
    ///     第二个 Trait，用于验证多 Trait 恢复。
    /// </summary>
    [Serializable]
    public class SerializationTestFlagTrait : DataTrait
    {
        public bool flag;
    }

    /// <summary>
    ///     只有带参构造的 Trait，用于验证未初始化对象回退路径。
    /// </summary>
    [Serializable]
    public class NoDefaultCtorTrait : DataTrait
    {
        public int value;

        public NoDefaultCtorTrait(int value)
        {
            this.value = value;
        }
    }

    /// <summary>
    ///     带运行时 id 引用的 Trait：存档必须只写稳定 key，读档按 key 重建 id。
    /// </summary>
    [Serializable]
    public class IdRefTestTrait : DataTrait, IIdRefTrait
    {
        public const string Domain = "test.definitions";

        public int definitionId;
        public int count;

        public void CaptureIdRefs(List<IdRef> refs)
        {
            refs.Add(new IdRef { Domain = Domain, Id = definitionId });
            definitionId = 0;
        }

        public void ApplyIdRefs(IReadOnlyList<IdRef> refs)
        {
            definitionId = refs.Count > 0 ? refs[0].Id : 0;
        }
    }

    /// <summary>
    ///     Trait 存档往返的回归测试（core backlog A1）。
    ///     覆盖：AQN 解析、旧存档短名解析、无参构造缺失回退、未知类型隔离。
    /// </summary>
    [TestFixture]
    public class CarrierTraitSerializationTests
    {
        private CoreTestArchitecture arch;
        private BaseCarrierService manager;

        [SetUp]
        public void SetUp()
        {
            TraitTypeRegistry.Clear();
            arch = CarrierTestHost.Start(out manager);
            manager.RegisterType("Test");
        }

        [TearDown]
        public void TearDown()
        {
            arch?.Dispose();
        }

        [Test]
        public void SerializeAndDeserialize_RestoresTraitValues()
        {
            var id = manager.CreateCarrier("Test");
            Assert.That(manager.AddFixtureTrait(id, new SerializationTestTrait { value = 40, label = "abc" }), Is.True);

            var copy = manager.GetTrait<SerializationTestTrait>(id);
            Assert.That(copy, Is.Not.Null);
            copy.value = -1; // 冷读副本不能修改服务存储。
            Assert.That(manager.ModifyValue(id, typeof(SerializationTestTrait), nameof(SerializationTestTrait.value),
                new[] { new CarrierModifier(CarrierModifierOperation.FinalAdd, 2) }), Is.True);
            Assert.That(manager.TryGetValue(id, typeof(SerializationTestTrait), nameof(SerializationTestTrait.value),
                out var currentValue), Is.True);
            Assert.That(currentValue, Is.EqualTo(42));

            var json = manager.SerializeCarrier(id);
            Assert.IsNotNull(json);

            manager.DestroyCarrier(id);
            var restored = manager.DeserializeCarrier(json);

            Assert.IsTrue(restored > 0, "载体应当被重建");
            var trait = manager.GetTrait<SerializationTestTrait>(restored);
            Assert.IsNotNull(trait, "Trait 应当被恢复");
            Assert.AreEqual(42, trait.value);
            Assert.AreEqual("abc", trait.label);
        }

        [Test]
        public void GetTrait_MutableCollectionIsIsolatedFromStorageAndOtherReads()
        {
            var id = manager.CreateCarrier("Test");
            var input = new MutableCollectionTestTrait { values = new List<int> { 1, 2 } };
            Assert.That(manager.AddFixtureTrait(id, input), Is.True);
            input.values[0] = 9;

            var firstRead = manager.GetTrait<MutableCollectionTestTrait>(id);
            var secondRead = manager.GetTrait<MutableCollectionTestTrait>(id);
            var enumerated = (MutableCollectionTestTrait)manager.GetAllTraits(id).Single();
            Assert.That(firstRead.values, Is.EqualTo(new[] { 1, 2 }));
            firstRead.values[0] = 8;
            firstRead.values.Add(3);

            Assert.That(secondRead.values, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(enumerated.values, Is.EqualTo(new[] { 1, 2 }));
            enumerated.values.Clear();
            Assert.That(manager.GetTrait<MutableCollectionTestTrait>(id).values, Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public void ScriptableObjectTrait_CustomSerializedReadsCannotBypassMmcOrTrackLaterWrites()
        {
            ICarrierService carrier = manager;
            var id = carrier.CreateCarrier("Test");
            var type = typeof(RuntimeStatsTestTrait);
            const string key = nameof(SerializationTestTrait.value);
            Assert.That(carrier.AddTrait(id, type, "{\"value\":40}"), Is.True);

            RuntimeStatsTestTrait direct = null, enumerated = null;
            try
            {
                direct = carrier.GetTrait<RuntimeStatsTestTrait>(id);
                enumerated = (RuntimeStatsTestTrait)carrier.GetAllTraits(id).Single();
                Assert.That(direct.stats.value, Is.EqualTo(40));
                direct.stats.value = -1;
                Assert.That(enumerated.stats.value, Is.EqualTo(40));
                Assert.That(enumerated.TrySetValue(key, 99), Is.True);

                Assert.That(carrier.TryGetValue(id, type, key, out var before), Is.True);
                Assert.That(before, Is.EqualTo(40));
                Assert.That(carrier.ModifyValue(id, type, key,
                    new[] { new CarrierModifier(CarrierModifierOperation.FinalAdd, 2) }), Is.True);
                Assert.That(carrier.TryGetValue(id, type, key, out var after), Is.True);
                Assert.That(after, Is.EqualTo(42));
                Assert.That(direct.stats.value, Is.EqualTo(-1));
                Assert.That(enumerated.stats.value, Is.EqualTo(99));
            }
            finally
            {
                // 读副本是临时 Unity 对象，存储实例由架构清理。
                if (direct != null) UnityEngine.Object.DestroyImmediate(direct);
                if (enumerated != null) UnityEngine.Object.DestroyImmediate(enumerated);
            }
        }

        [Test]
        public void DuplicateTrait_DoesNotReplaceCurrentValue()
        {
            var id = manager.CreateCarrier("Test");
            var type = typeof(SerializationTestTrait);
            const string field = nameof(SerializationTestTrait.value);
            Assert.That(manager.AddTrait<SerializationTestTrait>(id), Is.True);
            Assert.That(manager.ModifyValue(id, type, field,
                new[] { new CarrierModifier(CarrierModifierOperation.FinalAdd, 5) }), Is.True);
            Assert.That(manager.AddTrait(id, type, "{\"value\":99}"), Is.False);
            Assert.That(manager.TryGetValue(id, type, field, out var value), Is.True);
            Assert.That(value, Is.EqualTo(5));
        }

        [Test]
        public void SerializeAndDeserialize_RestoresMultipleTraits()
        {
            var id = manager.CreateCarrier("Test");
            manager.AddFixtureTrait(id, new SerializationTestTrait { value = 7, label = "x" });
            manager.AddFixtureTrait(id, new SerializationTestFlagTrait { flag = true });

            var json = manager.SerializeCarrier(id);
            manager.DestroyCarrier(id);
            var restored = manager.DeserializeCarrier(json);

            var valueTrait = manager.GetTrait<SerializationTestTrait>(restored);
            var flagTrait = manager.GetTrait<SerializationTestFlagTrait>(restored);
            Assert.IsNotNull(valueTrait);
            Assert.IsNotNull(flagTrait);
            Assert.AreEqual(7, valueTrait.value);
            Assert.IsTrue(flagTrait.flag);
        }

        [Test]
        public void Deserialize_LegacyShortName_ResolvesViaAssemblyScan()
        {
            var id = manager.CreateCarrier("Test");
            manager.AddFixtureTrait(id, new SerializationTestTrait { value = 11 });
            var json = manager.SerializeCarrier(id);

            // 模拟旧存档：没有程序集限定名，只有短名
            json = StripAssemblyQualifiedName(json);
            manager.DestroyCarrier(id);
            TraitTypeRegistry.Clear(); // 强制走惰性扫描路径

            var restored = manager.DeserializeCarrier(json);
            var trait = manager.GetTrait<SerializationTestTrait>(restored);

            Assert.IsNotNull(trait, "短名应能经程序集扫描解析");
            Assert.AreEqual(11, trait.value);
        }

        [Test]
        public void Deserialize_TraitWithoutParameterlessCtor_FallsBackToUninitializedObject()
        {
            var id = manager.CreateCarrier("Test");
            manager.AddFixtureTrait(id, new NoDefaultCtorTrait(99));

            var json = manager.SerializeCarrier(id);
            manager.DestroyCarrier(id);
            var restored = manager.DeserializeCarrier(json);

            Assert.IsTrue(restored > 0);
            var trait = manager.GetTrait<NoDefaultCtorTrait>(restored);
            Assert.IsNotNull(trait, "缺少无参构造时应回退到未初始化对象");
            Assert.AreEqual(99, trait.value);
        }

        [Test]
        public void Deserialize_UnknownTraitType_KeepsCarrierAndSkipsTrait()
        {
            var id = manager.CreateCarrier("Test");
            Assert.That(manager.AddFixtureTrait(id, new SerializationTestTrait { value = 1 }), Is.True);
            var json = manager.SerializeCarrier(id);

            json = StripAssemblyQualifiedName(json);
            json = ReplaceTypeName(json, "NoSuchTraitType");
            manager.DestroyCarrier(id);

            var restored = manager.DeserializeCarrier(json);

            Assert.IsTrue(restored > 0, "未知 Trait 不应导致载体丢失");
            Assert.That(manager.HasTrait<SerializationTestTrait>(restored), Is.False);
        }

        [Test]
        public void SerializeAndDeserialize_CarrierWithoutTraits()
        {
            var id = manager.CreateCarrier("Test");
            var json = manager.SerializeCarrier(id);
            manager.DestroyCarrier(id);

            var restored = manager.DeserializeCarrier(json);

            Assert.IsTrue(restored > 0, "无 Trait 的载体也应能往返");
            Assert.AreEqual(0, manager.GetTraitTypes(restored).Count());
        }

        [Test]
        public void Deserialize_LegacySaveWithCarrierIdOnly_IsRejected()
        {
            // 旧存档只有 CarrierId 数字，没有 typeKey：必须显式拒绝，不得按旧数字重建。
            const string legacy = "{\"carrierId\":123,\"traits\":[]}";

            var restored = manager.DeserializeCarrier(legacy);

            Assert.Zero(restored, "缺少 typeKey 的旧存档必须被拒绝");
        }

        [Test]
        public void SerializeAndDeserialize_IdRefTrait_WritesKeyNotRuntimeId()
        {
            const string potionKey = "core:item.potion";
            var definitions = arch.GetService<IIDService>();
            var potionId = definitions.Intern(IdRefTestTrait.Domain, potionKey);
            Assert.That(potionId, Is.Positive);

            var id = manager.CreateCarrier("Test");
            Assert.That(manager.AddFixtureTrait(id, new IdRefTestTrait { definitionId = potionId, count = 3 }), Is.True);
            var json = manager.SerializeCarrier(id);

            Assert.IsNotNull(json);
            Assert.That(json, Does.Contain("idRefs"));
            Assert.That(json, Does.Contain(potionKey), "存档应写稳定 key");
            Assert.That(manager.GetTrait<IdRefTestTrait>(id).definitionId, Is.EqualTo(potionId),
                "序列化不应改变服务里的运行时引用");

            // 改变目标架构的注册顺序，载体类型和引用都必须通过稳定键重建。
            using var targetArch = CarrierTestHost.Start(out var target);
            target.RegisterType("Other");
            var targetTypeId = target.RegisterType("Test");
            Assert.That(targetTypeId, Is.Not.EqualTo(manager.GetTypeId("Test")));
            var targetDefinitions = targetArch.GetService<IIDService>();
            targetDefinitions.Intern(IdRefTestTrait.Domain, "core:item.other");
            var expectedId = targetDefinitions.Intern(IdRefTestTrait.Domain, potionKey);
            Assert.That(expectedId, Is.Positive.And.Not.EqualTo(potionId));

            var restored = target.DeserializeCarrier(json);
            Assert.That(restored, Is.GreaterThan(0));
            Assert.That(target.GetCarrierTypeId(restored), Is.EqualTo(targetTypeId));
            var trait = target.GetTrait<IdRefTestTrait>(restored);
            Assert.IsNotNull(trait);
            Assert.That(trait.definitionId, Is.EqualTo(expectedId), "读档应按 key 重建新 id");
            Assert.That(trait.count, Is.EqualTo(3), "普通字段仍应恢复");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Deserialize_DestroyedDuringRestore_DoesNotWriteToReplacement(bool duringIdRefs)
        {
            const string definitionKey = "core:item.restore-test";
            var definition = arch.GetService<IIDService>().Intern(IdRefTestTrait.Domain, definitionKey);
            var source = manager.CreateCarrier("Test");
            Assert.That(manager.AddFixtureTrait(source, new RestoreCallbackTrait { definitionId = definition }), Is.True);
            Assert.That(arch.GetService<ITagService>().AddTag(source, "test.saved"), Is.True);
            var json = manager.SerializeCarrier(source);

            using var targetArch = CarrierTestHost.Start(out var target);
            targetArch.GetService<IIDService>().Intern(IdRefTestTrait.Domain, definitionKey);
            var destroyed = 0;
            var replacement = 0;
            RestoreCallbackTrait.OnRestore = isIdRef =>
            {
                if (isIdRef != duringIdRefs) return;
                destroyed = target.GetAllCarriers().Single();
                if (target.DestroyCarrier(destroyed)) replacement = target.CreateCarrier("Test");
            };

            int restored;
            try { restored = target.DeserializeCarrier(json); }
            finally { RestoreCallbackTrait.OnRestore = null; }

            Assert.That(destroyed, Is.Positive);
            Assert.That(replacement, Is.Positive);
            Assert.That(targetArch.GetService<ITagService>().HasTag(replacement, "test.saved"), Is.False,
                "Saved tags must not attach to a replacement carrier.");
            Assert.That(target.HasTrait<RestoreCallbackTrait>(replacement), Is.False);
            Assert.That(restored, Is.Zero);
            Assert.That(replacement, Is.Not.EqualTo(destroyed));
            Assert.That(target.CreateCarrier("Test"), Is.EqualTo(destroyed));
        }

        [Serializable]
        public sealed class RestoreCallbackTrait : DataTrait, IIdRefTrait
        {
            internal static Action<bool> OnRestore;
            public int definitionId;

            public override void FromJson(string json)
            {
                base.FromJson(json);
                OnRestore?.Invoke(false);
            }

            public void CaptureIdRefs(List<IdRef> refs)
            {
                refs.Add(new IdRef { Domain = IdRefTestTrait.Domain, Id = definitionId });
                definitionId = 0;
            }

            public void ApplyIdRefs(IReadOnlyList<IdRef> refs)
            {
                definitionId = refs[0].Id;
                OnRestore?.Invoke(true);
            }
        }

        private static string StripAssemblyQualifiedName(string json)
        {
            return Regex.Replace(json, "\"assemblyQualifiedName\":\"[^\"]*\"",
                "\"assemblyQualifiedName\":\"\"");
        }

        private static string ReplaceTypeName(string json, string newName)
        {
            return Regex.Replace(json, "\"typeName\":\"[^\"]*\"", $"\"typeName\":\"{newName}\"");
        }
    }
}
