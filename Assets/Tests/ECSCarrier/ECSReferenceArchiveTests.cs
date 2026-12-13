using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;
using UnityEngine;
using Entry = NexusFramework.ECS.CarrierReferenceArchive.Entry;

namespace NexusFramework.ECS.Tests
{
    public sealed class ECSReferenceArchiveTests
    {
        private const string TypeKey = "core:location";
        private const string West = "save:west";
        private const string East = "save:east";
        private const string North = "save:north";
        private const string South = "save:south";
        private const string Main = "core:route.ferry";
        private const string Other = "com.acme:route.ferry";

        private static Entry Link(string source, string target, string definition) => new()
        {
            SourceKey = source, SourceType = TypeKey, TargetKey = target, TargetType = TypeKey, DefinitionKey = definition
        };

        private static CarrierReferenceArchive Routes() => new()
        {
            SchemaVersion = CarrierReferenceArchive.CurrentVersion,
            Entries = new[] { Link(West, North, Main), Link(East, South, Other) }
        };

        [Test]
        public void PublishedLinksRoundTripAfterReorderingAndReplacingBothHandles()
        {
            using var host = new Host();
            var service = host.Carrier;
            var old = host.Create(West, East, North, South);
            var initial = service.RestoreReferences(Routes(), old, new[] { Main, Other }, out var error);
            Assert.That(initial.State, Is.EqualTo(CarrierBatchState.Queued), error);
            host.Advance();
            Assert.That(service.TrySaveReferences(new[] { old[West], old[East] }, old, out var save), Is.True);
            var json = JsonUtility.ToJson(save);
            Assert.That(json, Does.Not.Contain("CarrierId").And.Not.Contain("Entity").And.Not.Contain("TargetId"));
            Assert.That(service.TryGetStoredEntity(old[North], out var north), Is.True);
            Assert.That(service.TryGetStoredEntity(old[South], out var south), Is.True);
            service.Submit(old.Values.Select(id => CarrierOperation.DestroyCarrier(id)).ToArray());
            host.Advance();
            Assert.That(service.TotalCarrierCount, Is.Zero);

            // 先占住全部可回收的数字，再逆序重建；旧 ID 此时也指向有效但无关的根。
            host.Create("save:a", "save:b", "save:c", "save:d");
            var ids = host.Create(South, North, East, West);
            Assert.That(ids[North], Is.Not.EqualTo(old[North]));
            Assert.That(ids[South], Is.Not.EqualTo(old[South]));
            Assert.That(service.TryGetStoredEntity(ids[North], out var newNorth), Is.True);
            Assert.That(service.TryGetStoredEntity(ids[South], out var newSouth), Is.True);
            Assert.That(newNorth, Is.Not.EqualTo(north));
            Assert.That(newSouth, Is.Not.EqualTo(south));
            var load = JsonUtility.FromJson<CarrierReferenceArchive>(json);
            Array.Reverse(load.Entries);
            var queued = service.RestoreReferences(load, ids, new[] { Other, Main }, out error);
            Assert.That(queued.State, Is.EqualTo(CarrierBatchState.Queued), error);
            load.Entries[0] = default;
            host.Runtime.EndFrame();
            Assert.That(service.TryGetReference(ids[West], out _, out _), Is.False);
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(queued.Receipt.Results.Single().Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
            Assert.That(service.TryGetReference(ids[West], out var westTarget, out var main), Is.True);
            Assert.That(service.TryGetReference(ids[East], out var eastTarget, out var other), Is.True);
            Assert.That((westTarget, main, eastTarget, other), Is.EqualTo((ids[North], Main, ids[South], Other)));
            Assert.That(service.TryGetStoredEntity(ids[West], out var from), Is.True);
            Assert.That(host.Runtime.Entities.GetComponentData<ECSCarrierService.ReferenceSlot>(from).Target, Is.EqualTo(newNorth));
        }

        [Test]
        public void BadSecondEntryOrOldVersionRejectsWholeGroupBeforeEnqueue()
        {
            using var host = new Host();
            var ids = host.Create(West, East, North, South);
            var archive = Routes();
            void Reject(CarrierReferenceArchive value)
            {
                var result = host.Carrier.RestoreReferences(value, ids, new[] { Main, Other }, out var error);
                Assert.That(result.State, Is.EqualTo(CarrierBatchState.Rejected));
                Assert.That(error, Is.Not.Empty);
            }
            archive.SchemaVersion = 0;
            Reject(archive);
            Reject(JsonUtility.FromJson<CarrierReferenceArchive>("{\"CarrierId\":1,\"TargetId\":2}"));
            archive.SchemaVersion = CarrierReferenceArchive.CurrentVersion;
            archive.Entries[1] = Link(East, "save:missing", Other);
            Reject(archive);
            archive.Entries[1] = Link(East, South, "com.missing:route.ferry");
            Reject(archive);
            archive.Entries[1] = Link(West, South, Other);
            Reject(archive);
            archive.Entries[1] = Link(East, South, Other);
            archive.Entries[1].TargetType = "core:wrong";
            Reject(archive);
            host.Advance();
            Assert.That(host.Carrier.TryGetReference(ids[West], out _, out _), Is.False);
            Assert.That(host.Carrier.TryGetReference(ids[East], out _, out _), Is.False);
        }

        [Test]
        public void DefinitionEnumerationCannotBindOldDirectoryToRecycledTarget()
        {
            using var host = new Host();
            var ids = host.Create(West, East, North, South);
            var service = host.Carrier;
            Assert.That(service.TryGetStoredEntity(ids[North], out var original), Is.True);

            IEnumerable<string> Definitions()
            {
                yield return Main;
                service.Submit(new[] { CarrierOperation.DestroyCarrier(ids[North]) });
                host.Advance();
                var replacement = host.Create("save:replacement").Values.Single();
                Assert.That(replacement, Is.EqualTo(ids[North]));
                Assert.That(service.TryGetStoredEntity(replacement, out var current), Is.True);
                Assert.That(current, Is.Not.EqualTo(original));
                yield return Other;
            }

            var result = service.RestoreReferences(Routes(), ids, Definitions(), out var error);
            Assert.That(result.State, Is.EqualTo(CarrierBatchState.Rejected));
            Assert.That(error, Does.Contain("snapshot"));
            host.Advance();
            Assert.That(service.TryGetReference(ids[West], out _, out _), Is.False);
            Assert.That(service.TryGetReference(ids[East], out _, out _), Is.False);
        }

        [Test]
        public void TargetDestructionConflictsWithWholeRestoreAndRecycledIdCannotReviveLink()
        {
            using var host = new Host();
            var ids = host.Create(West, East, North, South);
            var service = host.Carrier;
            var definitions = new[] { Main, Other };
            service.RestoreReferences(Routes(), ids, definitions, out _);
            host.Advance();
            var change = Routes();
            change.Entries[0].DefinitionKey = Other;
            var pending = service.RestoreReferences(change, ids, definitions, out _);
            service.Submit(new[] { CarrierOperation.DestroyCarrier(ids[South]) });
            host.Advance();
            Assert.That(pending.Receipt.Results.Single().Status, Is.EqualTo(CarrierOperationStatus.Conflict));
            Assert.That(service.TryGetReference(ids[West], out _, out var definition), Is.True);
            Assert.That(definition, Is.EqualTo(Main));
            Assert.That(host.Create("save:replacement").Values.Single(), Is.EqualTo(ids[South]));
            Assert.That(service.TryGetReference(ids[East], out _, out _), Is.False);
            Assert.That(service.TrySaveReferences(new[] { ids[West], ids[East] }, ids, out var invalid), Is.False);
            Assert.That(invalid, Is.Null);
        }

        private sealed class Host : Architecture
        {
            internal readonly ECSRuntimeService Runtime = new();
            internal readonly ECSCarrierService Carrier;
            public override string ArchitectureType => "ecs-reference-archive";

            internal Host()
            {
                Carrier = new ECSCarrierService(Runtime);
                Initialize();
                Assert.That(Carrier.RegisterType(TypeKey), Is.Positive);
                Assert.That(Runtime.TryBeginFrame(), Is.True);
            }

            protected override void RegisterComponents()
            {
                RegisterService(Runtime);
                RegisterService<ICarrierService>(Carrier);
                RegisterService<ITagService>(new ECSTagService(Runtime));
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
            }

            internal Dictionary<string, int> Create(params string[] keys)
            {
                var result = Carrier.Submit(keys.Select(_ => CarrierOperation.CreateCarrier(TypeKey)).ToArray());
                Advance();
                var ids = new Dictionary<string, int>();
                for (var i = 0; i < keys.Length; i++) ids.Add(keys[i], result.Receipt.Results[i].CarrierId);
                return ids;
            }

            internal void Advance()
            {
                Runtime.EndFrame();
                Assert.That(Runtime.TryBeginFrame(), Is.True);
            }
        }
    }
}
