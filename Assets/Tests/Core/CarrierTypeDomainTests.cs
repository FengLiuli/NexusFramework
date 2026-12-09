using System;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NexusFramework.Core.Tests
{
    [TestFixture]
    public class CarrierTypeDomainTests
    {
        private const string TypeA = "app:actors/a";
        private const string TypeB = "app:actors/b";
        private const string DomainA = "carrier.instance/" + TypeA;
        private const string DomainB = "carrier.instance/" + TypeB;

        [Test]
        public void UnsupportedBatchKindRejectsTheEntireBaseSubmission()
        {
            using var architecture = CarrierTestHost.Start(out var carrier);
            var reference = new CarrierPendingReference();
            var result = carrier.Submit(new[]
            {
                CarrierOperation.CreateCarrier(TypeA, reference),
                CarrierOperation.AddSourcedTag(reference, "core.test", Guid.Empty)
            });
            Assert.That(result.State, Is.EqualTo(CarrierBatchState.Rejected));
            Assert.That(result.Receipt, Is.Null);
            Assert.That(carrier.TotalCarrierCount, Is.Zero);
            Assert.That(carrier.IsTypeRegistered(TypeA), Is.False);
            Assert.That(architecture.GetService<IIDService>().IsAlive(DomainA, 1), Is.False);
            var supported = carrier.Submit(new[] { CarrierOperation.CreateCarrier(TypeA, reference) });
            Assert.That(supported.State, Is.EqualTo(CarrierBatchState.Executed));
            Assert.That(supported.Results.Single().CarrierId, Is.EqualTo(1));
        }

        [Test]
        public void RegisteredTypesKeepSeparateInstancesAndTraitIndexes()
        {
            using var architecture = CarrierTestHost.Start(out var carrier);
            var ids = architecture.GetService<IIDService>();
            var typeA = carrier.RegisterType(" app : actors/a ");
            var typeB = carrier.RegisterType(TypeB);
            Assert.That(typeA, Is.Positive.And.Not.EqualTo(typeB));
            Assert.That(carrier.RegisterType(TypeA), Is.EqualTo(typeA));
            Assert.That(carrier.GetTypeName(typeA), Is.EqualTo(TypeA));
            Assert.That(carrier.RegisterType("app::invalid"), Is.Zero);
            LogAssert.Expect(LogType.Error, "Type ID 999 is not registered");
            Assert.That(carrier.CreateCarrier(999), Is.Zero);

            var a1 = carrier.CreateCarrier(typeA);
            var b = carrier.CreateCarrier(typeB);
            var a2 = carrier.CreateCarrier(TypeA);
            Assert.That(new[] { a1, b, a2 }, Is.All.Positive);
            Assert.That(new[] { a1, b, a2 }, Is.Unique);
            Assert.That(ids.IsAlive(DomainA, a1), Is.True);
            Assert.That(ids.IsAlive(DomainB, a1), Is.False);
            Assert.That(ids.IsAlive(DomainB, b), Is.True);
            Assert.That(ids.IsAlive("carrier.instance", a1), Is.False);
            Assert.That(ids.Allocate("carrier.instance"), Is.Zero);
            Assert.That(ids.Allocate("carrier.instance/app:future"), Is.Zero);
            Assert.That(ids.Release(DomainA, a1), Is.False);
            Assert.That(ids.TryGetTypeId(DomainA, a1, out _), Is.False);
            Assert.That(carrier.GetCarrierTypeId(a1), Is.EqualTo(typeA));
            Assert.That(carrier.GetCarrierTypeId(b), Is.EqualTo(typeB));
            Assert.That(carrier.GetCarriersByType(typeA), Is.EquivalentTo(new[] { a1, a2 }));
            Assert.That(carrier.GetCarrierCount(typeB), Is.EqualTo(1));
            Assert.That(carrier.GetAllCarriers(), Is.EquivalentTo(new[] { a1, b, a2 }));

            foreach (var id in new[] { a1, b, a2 })
                Assert.That(carrier.AddFixtureTrait(id, new SerializationTestTrait { value = id }), Is.True);
            Assert.That(carrier.AddTrait<SerializationTestFlagTrait>(a1), Is.True);
            Assert.That(carrier.AddTrait<SerializationTestFlagTrait>(b), Is.True);
            var model = (BaseCarrierModel)architecture.GetModel<ICarrierModel>();
            Assert.That(model.Partitions[typeA].TraitIndex[typeof(SerializationTestTrait)], Is.EquivalentTo(new[] { a1, a2 }));
            Assert.That(model.Partitions[typeB].TraitIndex[typeof(SerializationTestTrait)], Is.EquivalentTo(new[] { b }));
            Assert.That(carrier.FindCarriersWithTrait<SerializationTestTrait>(), Is.EquivalentTo(new[] { a1, b, a2 }));
            Assert.That(carrier.FindCarriersWithTraits(typeof(SerializationTestTrait), typeof(SerializationTestFlagTrait)),
                Is.EquivalentTo(new[] { a1, b }));
            Assert.That(carrier.GetTrait<SerializationTestTrait>(b).value, Is.EqualTo(b));
            Assert.That(carrier.TotalTraitCount, Is.EqualTo(5));
        }

        [Test]
        public void DestroyClearsOnlyItsTypeAndRecyclesOnlyAfterNotification()
        {
            using var architecture = CarrierTestHost.Start(out var carrier);
            var ids = architecture.GetService<IIDService>();
            var tags = architecture.GetService<ITagService>();
            var index = new CarrierIndex<int>("by-actor");
            carrier.RegisterIndex(index);
            var a = carrier.CreateCarrier(TypeA);
            var b = carrier.CreateCarrier(TypeB);
            foreach (var id in new[] { a, b })
            {
                Assert.That(carrier.AddTrait<SerializationTestTrait>(id), Is.True);
                Assert.That(tags.AddTag(id, "test.active"), Is.True);
                index.Bind(id, id);
            }

            var callbackId = 0;
            var cleanedBeforeCallback = false;
            architecture.RegisterEvent<CarrierDestroyedEvent>(e =>
            {
                if (e.Carrier != a) return;
                cleanedBeforeCallback = !carrier.IsCarrierValid(a) && carrier.GetCarrierTypeId(a) == 0 &&
                    !carrier.FindCarriersWithTrait<SerializationTestTrait>().Contains(a) && !tags.HasTag(a, "test.active") &&
                    index.EntryCount == 1 && ids.IsAlive(DomainA, a);
                callbackId = carrier.CreateCarrier(TypeA);
            });

            Assert.That(carrier.DestroyCarrier(a), Is.True);
            Assert.That(cleanedBeforeCallback, Is.True);
            Assert.That(callbackId, Is.Positive.And.Not.EqualTo(a));
            Assert.That(ids.IsAlive(DomainA, a), Is.False);
            Assert.That(carrier.CreateCarrier(TypeB), Is.Not.EqualTo(a));
            Assert.That(carrier.CreateCarrier(TypeA), Is.EqualTo(a));
            Assert.That(carrier.HasTrait<SerializationTestTrait>(a), Is.False);
            Assert.That(carrier.HasTrait<SerializationTestTrait>(b), Is.True);
            Assert.That(tags.HasTag(b, "test.active"), Is.True);
            Assert.That(index.EntryCount, Is.EqualTo(1));
        }

        [Test]
        public void NestedBatchDefersReleaseUntilOutermostBatchExits()
        {
            using var architecture = CarrierTestHost.Start(out var carrier);
            var a1 = carrier.CreateCarrier(TypeA);
            var a2 = carrier.CreateCarrier(TypeA);
            var b = carrier.CreateCarrier(TypeB);
            var nestedSuccess = false;
            var createdBeforeExit = 0;
            architecture.RegisterEvent<CarrierDestroyedEvent>(e =>
            {
                if (e.Carrier == a1)
                    nestedSuccess = carrier.Submit(new[] { CarrierOperation.DestroyCarrier(a2) }).Results[0].Success;
                if (e.Carrier == b)
                    createdBeforeExit = carrier.CreateCarrier(TypeA);
            });

            var result = carrier.Submit(new[] { CarrierOperation.DestroyCarrier(a1), CarrierOperation.DestroyCarrier(b) });
            Assert.That(result.Results.All(r => r.Success), Is.True);
            Assert.That(nestedSuccess, Is.True);
            Assert.That(createdBeforeExit, Is.Positive.And.Not.EqualTo(a1).And.Not.EqualTo(a2));
            Assert.That(carrier.CreateCarrier(TypeA), Is.EqualTo(a1));
            Assert.That(carrier.CreateCarrier(TypeA), Is.EqualTo(a2));
            Assert.That(carrier.CreateCarrier(TypeB), Is.EqualTo(b));
        }

        [Test]
        public void FailedIndexCleanupDoesNotReturnHandleToItsDomain()
        {
            using var architecture = CarrierTestHost.Start(out var carrier);
            var a = carrier.CreateCarrier(TypeA);
            carrier.RegisterIndex(new FaultyIndex("broken"));
            LogAssert.Expect(LogType.Error, "Carrier index 'broken' OnCarrierRemoved failed: boom");

            Assert.That(carrier.DestroyCarrier(a), Is.True);
            Assert.That(carrier.IsCarrierValid(a), Is.False);
            Assert.That(architecture.GetService<IIDService>().IsAlive(DomainA, a), Is.True);
            Assert.That(carrier.CreateCarrier(TypeA), Is.Positive.And.Not.EqualTo(a));
            Assert.That(carrier.CreateCarrier(TypeB), Is.Positive.And.Not.EqualTo(a));
        }

        [Test]
        public void RestoreCallbackCannotAttachSavedTagsToAReplacementCarrier()
        {
            using var sourceArchitecture = CarrierTestHost.Start(out var source);
            var original = source.CreateCarrier(TypeA);
            Assert.That(source.AddTrait<DestroyDuringRestoreTrait>(original), Is.True);
            Assert.That(sourceArchitecture.GetService<ITagService>().AddTag(original, "test.saved"), Is.True);
            var json = source.SerializeCarrier(original);

            using var targetArchitecture = CarrierTestHost.Start(out var target);
            var destroyed = 0;
            var replacement = 0;
            DestroyDuringRestoreTrait.OnRestore = () =>
            {
                destroyed = target.GetAllCarriers().Single();
                target.DestroyCarrier(destroyed);
                replacement = target.CreateCarrier(TypeA);
            };
            try
            {
                Assert.That(target.DeserializeCarrier(json), Is.Zero);
                Assert.That(destroyed, Is.Positive);
                Assert.That(replacement, Is.Positive.And.Not.EqualTo(destroyed));
                Assert.That(targetArchitecture.GetService<ITagService>().HasTag(replacement, "test.saved"), Is.False);
                Assert.That(target.GetAllCarriers(), Is.EquivalentTo(new[] { replacement }));
                Assert.That(target.CreateCarrier(TypeA), Is.EqualTo(destroyed));
            }
            finally { DestroyDuringRestoreTrait.OnRestore = null; }
        }

        [Serializable]
        public sealed class DestroyDuringRestoreTrait : DataTrait
        {
            internal static Action OnRestore;
            public override void FromJson(string json) => OnRestore?.Invoke();
        }

        [Test]
        public void MultiTypeSaveRestoresStableKeysAndTagsWithoutSharingArchitectureState()
        {
            using var sourceArchitecture = CarrierTestHost.Start(out var source);
            const string definition = "app:definition";
            var sourceDefinition = sourceArchitecture.GetService<IIDService>().Intern(IdRefTestTrait.Domain, definition);
            var sourceTags = sourceArchitecture.GetService<ITagService>();
            var a = source.CreateCarrier(TypeA);
            var b = source.CreateCarrier(TypeB);
            foreach (var id in new[] { a, b })
            {
                Assert.That(source.AddFixtureTrait(id, new IdRefTestTrait { definitionId = sourceDefinition, count = id }), Is.True);
                Assert.That(sourceTags.AddTag(id, "test.active"), Is.True);
            }

            using var targetArchitecture = CarrierTestHost.Start(out var target);
            var targetIds = targetArchitecture.GetService<IIDService>();
            var targetTags = targetArchitecture.GetService<ITagService>();
            var targetTypeB = target.RegisterType(TypeB);
            var targetTypeA = target.RegisterType(TypeA);
            Assert.That(targetTypeA, Is.Not.EqualTo(source.GetTypeId(TypeA)));
            Assert.That(target.GetAllCarriers(), Is.Empty);
            targetIds.Intern(IdRefTestTrait.Domain, "app:other");
            var targetDefinition = targetIds.Intern(IdRefTestTrait.Domain, definition);
            Assert.That(targetDefinition, Is.Not.EqualTo(sourceDefinition));
            var tagEvents = 0;
            targetArchitecture.RegisterEvent<CarrierTagAddedEvent>(_ => tagEvents++);
            var restoredB = target.DeserializeCarrier(source.SerializeCarrier(b));
            var restoredA = target.DeserializeCarrier(source.SerializeCarrier(a));

            Assert.That(restoredA, Is.Positive.And.Not.EqualTo(a));
            Assert.That(restoredB, Is.Positive.And.Not.EqualTo(b));
            Assert.That(target.GetCarrierTypeId(restoredA), Is.EqualTo(targetTypeA));
            Assert.That(target.GetCarrierTypeId(restoredB), Is.EqualTo(targetTypeB));
            Assert.That(target.GetTrait<IdRefTestTrait>(restoredA).definitionId, Is.EqualTo(targetDefinition));
            Assert.That(target.GetTrait<IdRefTestTrait>(restoredB).count, Is.EqualTo(b));
            Assert.That(targetTags.HasTag(restoredA, "test.active"), Is.True);
            Assert.That(targetTags.HasTag(restoredB, "test.active"), Is.True);
            Assert.That(tagEvents, Is.Zero);
            Assert.That(target.DestroyCarrier(restoredA), Is.True);
            Assert.That(source.IsCarrierValid(a), Is.True);
            Assert.That(source.IsCarrierValid(b), Is.True);
        }
    }
}
