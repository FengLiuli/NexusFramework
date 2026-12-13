using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NUnit.Framework;
using ModifierKind = NexusFramework.DataCarrier.CarrierModifierOperation;

namespace NexusFramework.Core.Tests
{
    [TestFixture]
    public class CarrierSnapshotTests
    {
        private const string CarrierType = "test.carrier.actor";
        private const string ValueKey = "health";
        private const string TagKey = "test.tag.ready";
        private static readonly Type TraitType = typeof(HealthTrait);
        private static readonly IMMCUtility Mmc = new MMCUtility();

        [Test]
        public void BatchReceipt_ProducerBufferReuseCannotChangePublishedResults()
        {
            var queued = CarrierBatchResult.Queued(Guid.NewGuid(), 1, 1, 1, out var completion);
            var buffer = new[] { new CarrierOperationResult(CarrierOperationStatus.Succeeded) };
            IReadOnlyList<CarrierOperationResult> observed = null;
            Assert.That(queued.Receipt.TryRegisterCompletion(receipt =>
            {
                observed = receipt.Results;
                // 模拟生产者在通知期间复用原数组。
                buffer[0] = new CarrierOperationResult(CarrierOperationStatus.Cancelled);
            }), Is.True);

            completion.Complete(buffer);
            Assert.That(observed, Is.Not.Null);
            Assert.That(observed[0].Success, Is.True);
            Assert.That(observed[0].CarrierId, Is.Zero);
            if (observed is IList<CarrierOperationResult> list)
                Assert.Throws<NotSupportedException>(() => list[0] = buffer[0]);
            Assert.That(queued.Receipt.Results[0].Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
        }

        [Test]
        public void ExistingValue_RemainsAtPreviousVersionUntilPublish()
        {
            var backend = new FrameCarrier();
            ICarrierBatch carrier = backend;
            var id = Seed(carrier, backend);
            var eventCount = 0;
            backend.Changed += (kind, changedId) =>
            {
                Assert.That(kind, Is.EqualTo(CarrierOperationKind.ModifyValue));
                Assert.That(changedId, Is.EqualTo(id));
                AssertValue(backend, id, 220);
                eventCount++;
            };

            var modifiers = new[] { new CarrierModifier(ModifierKind.Multiply, 2), new CarrierModifier(ModifierKind.BaseAdd, 10) };
            Assert.That(backend.ModifyValue(id, TraitType, ValueKey, modifiers), Is.True);
            // 受理后修改调用方数组，不能影响已捕获的修改项。
            modifiers[0] = new CarrierModifier(ModifierKind.FinalOverride, 0);

            Assert.That(backend.ReadMode, Is.EqualTo(CarrierReadMode.Snapshot));
            AssertValue(backend, id, 100);
            Assert.That(eventCount, Is.Zero);
            Assert.That(backend.FinishFrame().Results[0].Success, Is.True);
            AssertValue(backend, id, 100);
            Assert.That(eventCount, Is.Zero);

            backend.PublishNextFrame();
            AssertValue(backend, id, 220);
            Assert.That(eventCount, Is.EqualTo(1));
        }

        [Test]
        public void NewCarrier_ExecutesByTypeAndCombinesSameValueAcrossSubmissions()
        {
            var backend = new FrameCarrier();
            ICarrierBatch carrier = backend;
            var target = new CarrierPendingReference();
            var observedKinds = new List<CarrierOperationKind>();
            backend.Changed += (kind, id) =>
            {
                Assert.That(backend.IsVisible(id), Is.True);
                AssertValue(backend, id, 223);
                Assert.That(backend.HasTag(id, TagKey), Is.True);
                observedKinds.Add(kind);
            };

            var firstSubmission = new[]
            {
                CarrierOperation.ModifyValue(target, TraitType, ValueKey, new[]
                {
                    new CarrierModifier(ModifierKind.FinalAdd, 3),
                    new CarrierModifier(ModifierKind.Multiply, 2)
                }),
                CarrierOperation.AddTag(target, TagKey),
                CarrierOperation.AddTrait(target, TraitType)
            };
            AssertQueued(carrier.Submit(firstSubmission), 3);
            firstSubmission[0] = CarrierOperation.DestroyCarrier(target);
            AssertQueued(carrier.Submit(new[]
            {
                Change(target, ModifierKind.BaseAdd, 10),
                CarrierOperation.CreateCarrier(CarrierType, target)
            }), 2);

            var applied = backend.FinishFrame();
            var id = applied.Results[4].CarrierId;
            Assert.That(id, Is.Positive);
            foreach (var outcome in applied.Results)
            {
                Assert.That(outcome.Success, Is.True);
                Assert.That(outcome.CarrierId, Is.EqualTo(id));
            }

            Assert.That(backend.IsVisible(id), Is.False);
            Assert.That(backend.TryGetValue(id, TraitType, ValueKey, out _), Is.False);
            Assert.That(backend.HasTag(id, TagKey), Is.False);
            Assert.That(observedKinds, Is.Empty);

            backend.PublishNextFrame();
            AssertValue(backend, id, 223);
            Assert.That(observedKinds, Is.EquivalentTo(new[]
            {
                CarrierOperationKind.CreateCarrier, CarrierOperationKind.AddTrait, CarrierOperationKind.ModifyValue,
                CarrierOperationKind.ModifyValue, CarrierOperationKind.AddTag
            }));
        }

        [Test]
        public void FailedCreate_DoesNotBindExistingOrOtherNewCarrier()
        {
            var backend = new FrameCarrier();
            ICarrierBatch carrier = backend;
            var existingId = Seed(carrier, backend);
            var failed = new CarrierPendingReference();
            var successful = new CarrierPendingReference();
            var publishedIds = new List<int>();
            backend.Changed += (_, changedId) => publishedIds.Add(changedId);

            AssertQueued(carrier.Submit(new[]
            {
                Change(failed, ModifierKind.FinalOverride, 7),
                CarrierOperation.CreateCarrier("test.carrier.unknown", failed),
                CarrierOperation.AddTag(failed, TagKey),
                CarrierOperation.AddTrait(failed, TraitType),
                CarrierOperation.DestroyCarrier(failed),
                CarrierOperation.CreateCarrier(CarrierType, successful),
                CarrierOperation.AddTrait(successful, TraitType)
            }), 7);

            var applied = backend.FinishFrame();
            for (var i = 0; i < 5; i++)
            {
                Assert.That(applied.Results[i].Success, Is.False);
                Assert.That(applied.Results[i].CarrierId, Is.Zero);
            }
            var newId = applied.Results[5].CarrierId;
            Assert.That(newId, Is.Positive.And.Not.EqualTo(existingId));
            Assert.That(applied.Results[6].Success, Is.True);
            Assert.That(publishedIds, Is.Empty);

            backend.PublishNextFrame();
            AssertValue(backend, existingId, 100);
            AssertValue(backend, newId, 100);
            Assert.That(backend.HasTag(existingId, TagKey), Is.False);
            Assert.That(backend.HasTag(newId, TagKey), Is.False);
            Assert.That(publishedIds, Is.EqualTo(new[] { newId, newId }));
        }

        [Test]
        public void PendingReference_DoesNotCarryAcrossFramesOrResolveDuplicateCreates()
        {
            var backend = new FrameCarrier();
            ICarrierBatch carrier = backend;
            var target = new CarrierPendingReference();
            var id = Seed(carrier, backend, target);
            carrier.Submit(new[] { Change(target, ModifierKind.FinalOverride, 7) });
            Assert.That(backend.FinishFrame().Results[0].Success, Is.False);
            backend.PublishNextFrame();
            AssertValue(backend, id, 100);

            carrier.Submit(new[]
            {
                CarrierOperation.CreateCarrier(CarrierType, target),
                CarrierOperation.CreateCarrier(CarrierType, target),
                CarrierOperation.AddTag(target, TagKey)
            });
            foreach (var outcome in backend.FinishFrame().Results)
                Assert.That(outcome.Success, Is.False);
            backend.PublishNextFrame();
            AssertValue(backend, id, 100);
            Assert.That(backend.HasTag(id, TagKey), Is.False);
        }

        [Test]
        public void InvalidMmcGroupDoesNotWriteOrPublish_AndLaterFrameStartsAtCurrentValue()
        {
            var backend = new FrameCarrier();
            ICarrierBatch carrier = backend;
            var id = Seed(carrier, backend);
            carrier.Submit(new[] { Change(id, ModifierKind.Multiply, 2) });
            Assert.That(backend.FinishFrame().Results[0].Success, Is.True);
            backend.PublishNextFrame();
            AssertValue(backend, id, 200);

            var publishedKinds = new List<CarrierOperationKind>();
            backend.Changed += (kind, _) => publishedKinds.Add(kind);
            carrier.Submit(new[]
            {
                CarrierOperation.AddTrait(id, TraitType),
                Change(id, ModifierKind.BaseAdd, 25),
                Change(id, ModifierKind.Divide, 0),
                CarrierOperation.AddTag(id, TagKey)
            });
            var outcomes = backend.FinishFrame().Results;
            Assert.That(outcomes[0].Success, Is.False);
            Assert.That(outcomes[1].Success, Is.False);
            Assert.That(outcomes[2].Success, Is.False);
            Assert.That(outcomes[3].Success, Is.True);
            backend.PublishNextFrame();
            AssertValue(backend, id, 200);
            Assert.That(publishedKinds, Is.EqualTo(new[] { CarrierOperationKind.AddTag }));

            carrier.Submit(new[] { Change(id, ModifierKind.BaseAdd, 5) });
            Assert.That(backend.FinishFrame().Results[0].Success, Is.True);
            AssertValue(backend, id, 200);
            backend.PublishNextFrame();
            AssertValue(backend, id, 205);
        }

        [Test]
        public void MalformedTargets_DoNotPreventOtherWritesFromPublishing()
        {
            var backend = new FrameCarrier();
            ICarrierBatch carrier = backend;
            var id = Seed(carrier, backend);
            var modifiers = new[] { new CarrierModifier(ModifierKind.BaseAdd, 5) };
            carrier.Submit(new[]
            {
                CarrierOperation.ModifyValue(id, null, ValueKey, modifiers),
                CarrierOperation.AddTag(id, null),
                CarrierOperation.AddTrait(id, null),
                Change(id, ModifierKind.BaseAdd, 5)
            });

            var outcomes = backend.FinishFrame().Results;
            Assert.That(outcomes[0].Success, Is.False);
            Assert.That(outcomes[1].Success, Is.False);
            Assert.That(outcomes[2].Success, Is.False);
            Assert.That(outcomes[3].Success, Is.True);
            backend.PublishNextFrame();
            AssertValue(backend, id, 105);
        }

        [Test]
        public void CreateAndDestroyInSameFrame_DoesNotNotifyUnobservableChanges()
        {
            var backend = new FrameCarrier();
            ICarrierBatch carrier = backend;
            var target = new CarrierPendingReference();
            var observed = new List<CarrierOperationKind>();
            backend.Changed += (kind, _) => observed.Add(kind);
            carrier.Submit(new[]
            {
                CarrierOperation.DestroyCarrier(target),
                CarrierOperation.CreateCarrier(CarrierType, target),
                CarrierOperation.AddTrait(target, TraitType),
                Change(target, ModifierKind.FinalOverride, 17),
                CarrierOperation.AddTag(target, TagKey)
            });

            var outcomes = backend.FinishFrame().Results;
            foreach (var outcome in outcomes)
                Assert.That(outcome.Success, Is.True);
            backend.PublishNextFrame();
            Assert.That(backend.IsVisible(outcomes[1].CarrierId), Is.False);
            Assert.That(observed, Is.Empty);
        }

        private static int Seed(ICarrierBatch carrier, FrameCarrier backend, CarrierPendingReference target = null)
        {
            target ??= new CarrierPendingReference();
            carrier.Submit(new[] { CarrierOperation.CreateCarrier(CarrierType, target), CarrierOperation.AddTrait(target, TraitType) });
            var result = backend.FinishFrame();
            backend.PublishNextFrame();
            Assert.That(result.Results[0].Success, Is.True);
            Assert.That(result.Results[1].Success, Is.True);
            return result.Results[0].CarrierId;
        }

        private static CarrierOperation Change(CarrierTarget target, ModifierKind kind, double operand) =>
            CarrierOperation.ModifyValue(target, TraitType, ValueKey, new[] { new CarrierModifier(kind, operand) });

        private static void AssertQueued(CarrierBatchResult receipt, int count)
        {
            Assert.That(receipt.State, Is.EqualTo(CarrierBatchState.Queued));
            Assert.That(receipt.OperationCount, Is.EqualTo(count));
            Assert.That(receipt.Results, Is.Empty);
        }

        private static void AssertValue(FrameCarrier backend, int id, double expected)
        {
            Assert.That(backend.TryGetValue(id, TraitType, ValueKey, out var value), Is.True);
            Assert.That(value, Is.EqualTo(expected));
        }

        private sealed class HealthTrait { }

        // 验证后端只实现批次契约；读入口仅暴露已发布副本的值。
        private sealed class FrameCarrier : ICarrierBatch
        {
            private readonly List<CarrierOperation> mPending = new();
            private readonly Dictionary<int, Entry> mWorking = new();
            private Dictionary<int, Entry> mPublished = new();
            private (CarrierOperation[] Operations, CarrierBatchResult Result)? mApplied;
            private int mLastId;

            public CarrierReadMode ReadMode => CarrierReadMode.Snapshot;
            public event Action<CarrierOperationKind, int> Changed;

            public CarrierBatchResult Submit(IReadOnlyList<CarrierOperation> operations)
            {
                if (operations == null)
                    return CarrierBatchResult.Rejected;
                mPending.AddRange(operations);
                return CarrierBatchResult.Queued(operations.Count);
            }

            public bool ModifyValue(int id, Type traitType, string key, IReadOnlyList<CarrierModifier> modifiers) =>
                Submit(new[] { CarrierOperation.ModifyValue(id, traitType, key, modifiers) }).State == CarrierBatchState.Queued;

            public bool IsVisible(int id) => mPublished.ContainsKey(id);

            public bool HasTag(int id, string tag) =>
                mPublished.TryGetValue(id, out var entry) && entry.Tags.Contains(tag);

            public bool TryGetValue(int id, Type traitType, string key, out double value)
            {
                value = default;
                return key == ValueKey && mPublished.TryGetValue(id, out var entry) &&
                       entry.CurrentValues.TryGetValue(traitType, out value);
            }

            public CarrierBatchResult FinishFrame()
            {
                if (mApplied.HasValue)
                    throw new InvalidOperationException("The previous frame has not been published.");

                var operations = mPending.ToArray();
                mPending.Clear();
                var result = CarrierBatchExecutor.Execute(operations, Create, Attach, Modify, Tag, mWorking.Remove,
                    combineValueWrites: true);
                mApplied = (operations, result);
                return result;
            }

            public void PublishNextFrame()
            {
                var (operations, result) = mApplied ?? throw new InvalidOperationException("There is no frame to publish.");
                var snapshot = new Dictionary<int, Entry>(mWorking.Count);
                foreach (var pair in mWorking)
                    snapshot.Add(pair.Key, new Entry(pair.Value));
                var previous = mPublished;
                mPublished = snapshot;
                mApplied = null;

                for (var i = 0; i < result.Results.Count; i++)
                {
                    var outcome = result.Results[i];
                    if (!outcome.Success)
                        continue;

                    var kind = operations[i].Kind;
                    // 同帧创建再销毁不会进入任何已发布快照，不发送看不见的变更。
                    var visibleChange = kind == CarrierOperationKind.DestroyCarrier
                        ? previous.ContainsKey(outcome.CarrierId) && !snapshot.ContainsKey(outcome.CarrierId)
                        : snapshot.ContainsKey(outcome.CarrierId);
                    if (visibleChange)
                        Changed?.Invoke(kind, outcome.CarrierId);
                }
            }

            private int Create(string typeName)
            {
                if (typeName != CarrierType)
                    return 0;
                var id = ++mLastId;
                mWorking.Add(id, new Entry());
                return id;
            }

            private bool Attach(int id, Type traitType, string _) =>
                traitType == TraitType && mWorking.TryGetValue(id, out var entry) && entry.CurrentValues.TryAdd(traitType, 100);

            private bool Modify(int id, Type traitType, string key, IReadOnlyList<CarrierModifier> modifiers)
            {
                if (key != ValueKey || !mWorking.TryGetValue(id, out var entry) ||
                    !entry.CurrentValues.TryGetValue(traitType, out var current) ||
                    !Mmc.TryEvaluate(current, modifiers, out var value))
                    return false;

                entry.CurrentValues[traitType] = value;
                return true;
            }

            private bool Tag(int id, string tag) => mWorking.TryGetValue(id, out var entry) && entry.Tags.Add(tag);

            private sealed class Entry
            {
                public Entry()
                {
                    CurrentValues = new Dictionary<Type, double>();
                    Tags = new HashSet<string>();
                }

                public Entry(Entry source)
                {
                    CurrentValues = new Dictionary<Type, double>(source.CurrentValues);
                    Tags = new HashSet<string>(source.Tags);
                }

                public Dictionary<Type, double> CurrentValues { get; }
                public HashSet<string> Tags { get; }
            }
        }
    }
}
