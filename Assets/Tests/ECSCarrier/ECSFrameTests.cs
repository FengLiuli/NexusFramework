using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;
using UnityEngine;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;

namespace NexusFramework.ECS.Tests
{
    public sealed class ECSFrameTests
    {
        private const string TypeKey = "core:frame/item";
        private const string ValueKey = "value";
        private const string TagKey = "core.frame.visible";

        [Test]
        public void KeyedSetsRejectPartialGroupsAndPublishOnlyMountedFields()
        {
            using var host = new Host();
            const string stockKey = "test:stock";
            const string cashKey = "test:cash";
            const string otherField = "other";
            var carrier = host.Carrier;
            Assert.That(carrier.RegisterAttributeSet(stockKey, new Dictionary<string, double>
                { [ValueKey] = 10, [otherField] = 11 }), Is.True);
            Assert.That(carrier.RegisterAttributeSet(" test : stock ", new Dictionary<string, double>
                { [ValueKey] = 100 }), Is.False);
            Assert.That(carrier.RegisterAttributeSet(cashKey, new Dictionary<string, double> { [ValueKey] = 20 }), Is.True);
            Assert.That(carrier.TryGetAttributeSet(stockKey, out var stock), Is.True);
            Assert.That(carrier.TryGetAttributeSet(cashKey, out var cash), Is.True);
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var create = host.CreateValue();
            host.Advance();
            var id = create.Results[0].CarrierId;

            IReadOnlyDictionary<string, double> invalid = new Dictionary<string, double> { ["missing"] = 1 };
            Assert.That(carrier.AttachStoredAttributeSets(id, new[] { (stock, invalid), (cash, null) }), Is.False);
            Assert.That(carrier.AttachStoredAttributeSets(id, new[] { (cash, (IReadOnlyDictionary<string, double>)null), (stock, invalid) }), Is.False);
            IReadOnlyDictionary<string, double> sparse = new Dictionary<string, double> { [otherField] = 12 };
            Assert.That(carrier.AttachStoredAttributeSets(id, new[] { (stock, sparse), (cash, null) }), Is.True);
            Assert.That(carrier.AttachStoredAttributeSets(id, new[] { (stock, (IReadOnlyDictionary<string, double>)null) }), Is.False);
            host.Submit(Change(id, 1));
            host.Runtime.EndFrame();
            Assert.That(carrier.TryGetAttributeValue(id, stockKey, otherField, out _), Is.False);
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(carrier.TryGetAttributeValue(id, stockKey, ValueKey, out _), Is.False);
            Assert.That(carrier.TryGetAttributeValue(id, stockKey, otherField, out var stockValue), Is.True);
            Assert.That(carrier.TryGetAttributeValue(id, cashKey, ValueKey, out var cashValue), Is.True);
            Assert.That((stockValue, cashValue, host.ValueOf(id)), Is.EqualTo((12d, 20d, 11d)));
        }

        [Test]
        public void CrossSubmissionDependenciesPublishTogetherAndCallbacksWriteTheNextFrame()
        {
            using var host = new Host();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var pending = new CarrierPendingReference();
            var add = host.Submit(CarrierOperation.AddTrait(pending, typeof(ValueTrait)),
                CarrierOperation.AddTag(pending, TagKey));
            var create = host.Submit(CarrierOperation.CreateCarrier(TypeKey, pending), Change(pending, 2));
            var observed = new List<Status>();
            CarrierBatchReceipt next = null;
            var callbackValue = -1d;
            var callbackTag = false;
            var nextAccepted = false;
            Assert.That(add.TryRegisterCompletion(receipt => observed.Add(receipt.Results[0].Status)), Is.True);
            Assert.That(create.TryRegisterCompletion(receipt =>
            {
                observed.Add(receipt.Results[1].Status);
                var id = receipt.Results[0].CarrierId;
                callbackValue = host.Carrier.TryGetValue(id, typeof(ValueTrait), ValueKey, out var value) ? value : -1;
                callbackTag = host.Tags.HasTag(id, TagKey);
                var result = host.Carrier.Submit(new[] { Change(id, 3) });
                nextAccepted = result.State == CarrierBatchState.Queued;
                next = result.Receipt;
            }), Is.True);

            host.Runtime.EndFrame();
            Assert.That(host.Carrier.TotalCarrierCount, Is.Zero);
            Assert.That(create.IsCompleted, Is.False);
            Assert.That(observed, Is.Empty);
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var carrier = create.Results[0].CarrierId;
            Assert.That(observed, Is.EqualTo(new[] { Status.Succeeded, Status.Succeeded }));
            Assert.That(callbackValue, Is.EqualTo(12));
            Assert.That(callbackTag && nextAccepted, Is.True);
            Assert.That(host.ValueOf(carrier), Is.EqualTo(12));
            Assert.That(next.IsCompleted, Is.False);
            Assert.That(next.ExecutionFrame, Is.EqualTo(create.ExecutionFrame + 1));

            host.Runtime.EndFrame();
            Assert.That(host.ValueOf(carrier), Is.EqualTo(12));
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(next.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(host.ValueOf(carrier), Is.EqualTo(15));
        }

        [Test]
        public void PublishedQueriesStayConsistentWhenTraitsTagsAndCarriersAreRemoved()
        {
            using var host = new Host();
            var carriers = host.GetService<ICarrierService>();
            var tags = host.GetService<ITagService>();
            var type = carriers.GetTypeId(TypeKey);
            var otherTypeKey = "core:frame/other";
            var otherType = carriers.RegisterType(otherTypeKey);
            Assert.That(host.Carrier.RegisterAttributeSet(new Dictionary<string, double> { [ValueKey] = 1 },
                values => new FlagTrait { Value = values[ValueKey] }), Is.True);
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var first = new CarrierPendingReference();
            var second = new CarrierPendingReference();
            var source = Guid.NewGuid();
            const string excluded = "core.frame.blocked";
            var query = new TagQuery(all: new[] { "core.frame" }, any: new[] { TagKey, excluded }, none: new[] { excluded });
            var disjointQuery = new TagQuery(all: new[] { TagKey }, any: new[] { excluded });
            var created = host.Submit(CarrierOperation.CreateCarrier(TypeKey, first),
                CarrierOperation.AddTrait(first, typeof(ValueTrait)), CarrierOperation.AddTrait(first, typeof(FlagTrait)),
                CarrierOperation.AddSourcedTag(first, TagKey, source), CarrierOperation.CreateCarrier(otherTypeKey, second),
                CarrierOperation.AddTrait(second, typeof(ValueTrait)), CarrierOperation.AddTag(second, excluded));
            host.Advance();
            Assert.That(created.Results.Select(result => result.Status), Is.All.EqualTo(Status.Succeeded));
            var a = created.Results[0].CarrierId;
            var b = created.Results[4].CarrierId;
            var previousType = carriers.GetCarriersByType(otherType);
            var previousTraits = carriers.FindCarriersWithTraits(typeof(ValueTrait), typeof(FlagTrait));
            var previousTags = tags.FindCarriersWithTags(query);
            Assert.That(carriers.GetCarriersByType(type), Is.EqualTo(new[] { a }));
            Assert.That(previousType, Is.EqualTo(new[] { b }));
            Assert.That(previousTraits, Is.EqualTo(new[] { a }));
            Assert.That(previousTags, Is.EqualTo(new[] { a }));
            Assert.That(tags.FindCarriersWithTags(disjointQuery), Is.Empty);
            Assert.That(carriers.TotalTraitCount, Is.EqualTo(3));

            var removed = new List<(int Carrier, string Key, bool StillMatches)>();
            host.RegisterEvent<CarrierTagRemovedEvent>(evt =>
                removed.Add((evt.Carrier, evt.Key, tags.FindCarriersWithTags(query).Contains(evt.Carrier))));
            var changed = host.Submit(CarrierOperation.RemoveTrait(a, typeof(FlagTrait)),
                CarrierOperation.RemoveSourcedTag(a, TagKey, source), CarrierOperation.DestroyCarrier(b));
            host.Runtime.EndFrame();
            Assert.That(changed.IsCompleted, Is.False);
            Assert.That(removed, Is.Empty);
            Assert.That(carriers.TotalTraitCount, Is.EqualTo(3));
            Assert.That(carriers.FindCarriersWithTraits(typeof(ValueTrait), typeof(FlagTrait)), Is.EqualTo(new[] { a }));
            Assert.That(tags.FindCarriersWithTags(query), Is.EqualTo(new[] { a }));

            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(changed.Results.Select(result => result.Status), Is.All.EqualTo(Status.Succeeded));
            Assert.That(carriers.GetCarrierCount(type), Is.EqualTo(1));
            Assert.That(carriers.GetCarrierCount(otherType), Is.Zero);
            Assert.That(carriers.GetCarriersByType(otherType), Is.Empty);
            Assert.That(carriers.TotalTraitCount, Is.EqualTo(1));
            Assert.That(carriers.FindCarriersWithTrait<ValueTrait>(), Is.EqualTo(new[] { a }));
            Assert.That(carriers.FindCarriersWithTraits(typeof(ValueTrait), typeof(FlagTrait)), Is.Empty);
            Assert.That(tags.FindCarriersWithTags(query), Is.Empty);
            Assert.That(removed, Is.EqualTo(new[] { (a, TagKey, false) }));
            Assert.That(previousType, Is.EqualTo(new[] { b }));
            Assert.That(previousTraits, Is.EqualTo(new[] { a }));
            Assert.That(previousTags, Is.EqualTo(new[] { a }));

            var replacement = host.Submit(CarrierOperation.CreateCarrier(otherTypeKey));
            host.Advance();
            Assert.That(replacement.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(replacement.Results[0].CarrierId, Is.EqualTo(b));
            Assert.That(carriers.GetCarriersByType(otherType), Is.EqualTo(new[] { b }));
            Assert.That(carriers.FindCarriersWithTrait<ValueTrait>(), Is.EqualTo(new[] { a }));
            Assert.That(tags.FindCarriersWithTag("core.frame"), Is.Empty);
        }

        [Test]
        public void SubmittedRuleReadsPrestateAndPublishesAlongsideDirectChanges()
        {
            using var host = new Host();
            const string ruleKey = "core:frame/read-value";
            Assert.That(host.Carrier.RegisterAttributeRule(ruleKey,
                (ECSCarrierService.AttributeRuleContext context, double factor, out IReadOnlyList<CarrierModifier> modifiers) =>
                {
                    var found = context.TryRead(0, out var value);
                    modifiers = found ? Add(value * factor) : null;
                    return found;
                }), Is.True);
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var reader = host.CreateValue();
            var input = host.CreateValue();
            host.Advance();
            var a = reader.Results[0].CarrierId;
            var b = input.Results[0].CarrierId;
            var seedInput = host.Submit(Change(b, 5));
            host.Advance();
            Assert.That(seedInput.Results.Single().Status, Is.EqualTo(Status.Succeeded));
            var inputField = new CarrierField(b, typeof(ValueTrait), ValueKey);
            var result = host.Submit(Change(b, 7), Change(a, 3),
                CarrierOperation.EvaluateRule(new CarrierField(a, typeof(ValueTrait), ValueKey), ruleKey, 2, new[] { inputField }));
            host.Runtime.EndFrame();
            Assert.That(result.IsCompleted, Is.False);
            Assert.That((host.ValueOf(a), host.ValueOf(b)), Is.EqualTo((10d, 15d)));

            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(result.Results.Select(item => item.Status), Is.All.EqualTo(Status.Succeeded));
            Assert.That((host.ValueOf(a), host.ValueOf(b)), Is.EqualTo((43d, 22d)));
        }

        [Test]
        public void BetweenFramesWriteCannotFollowReusedCarrierId()
        {
            using var host = new Host();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var created = host.CreateValue();
            host.Advance();
            var id = created.Results[0].CarrierId;
            var oldIds = host.Carrier.GetAllCarriers();
            var destroy = host.Submit(CarrierOperation.DestroyCarrier(id));
            host.Runtime.EndFrame();
            Assert.That(host.Carrier.IsCarrierValid(id), Is.True);
            var stale = host.Submit(Change(id, 100));
            var replacement = host.CreateValue();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(destroy.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(host.Carrier.GetAllCarriers(), Is.Empty);
            Assert.That(oldIds, Is.EqualTo(new[] { id }));

            host.Advance();
            Assert.That(replacement.Results[0].CarrierId, Is.EqualTo(id));
            Assert.That(stale.Results[0].Status, Is.EqualTo(Status.Conflict));
            Assert.That(host.ValueOf(id), Is.EqualTo(10));
        }

        [Test]
        public void ShutdownRequestedByReceiptFinishesDispatchAndCancelsOnlyUnpublishedWork()
        {
            using var host = new Host();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var create = host.CreateValue();
            var later = host.Submit(CarrierOperation.CreateCarrier(TypeKey));
            ShutdownRequest shutdown = null;
            CarrierBatchReceipt queued = null;
            var deferredInCallback = false;
            var rejectedAfterRequest = false;
            var laterSawPublishedCarrier = false;
            Assert.That(create.TryRegisterCompletion(receipt =>
            {
                var id = receipt.Results[0].CarrierId;
                queued = host.Carrier.Submit(new[] { Change(id, 1) }).Receipt;
                shutdown = host.RequestShutdown();
                deferredInCallback = shutdown.State == ShutdownRequestState.Queued && !shutdown.IsCompleted;
                rejectedAfterRequest = host.Carrier.Submit(new[] { Change(id, 1) }).State == CarrierBatchState.Rejected;
            }), Is.True);
            Assert.That(later.TryRegisterCompletion(receipt =>
                laterSawPublishedCarrier = host.Carrier.IsCarrierValid(receipt.Results[0].CarrierId)), Is.True);
            host.Runtime.EndFrame();

            Assert.That(host.Runtime.TryBeginFrame(), Is.False);
            Assert.That(deferredInCallback && rejectedAfterRequest && laterSawPublishedCarrier, Is.True);
            Assert.That(queued.Results[0].Status, Is.EqualTo(Status.Cancelled));
            Assert.That(shutdown.IsCompleted && shutdown.Success, Is.True);
            Assert.That(host.State, Is.EqualTo(ArchitectureState.Shutdown));
        }

        [Test]
        public void TagNotificationsUseEffectiveDiffAndSuppressRemovalsOnDestruction()
        {
            using var host = new Host();
            var notices = new List<string>();
            host.RegisterEvent<CarrierTagAddedEvent>(e => notices.Add("+" + e.Key));
            host.RegisterEvent<CarrierTagRemovedEvent>(e => notices.Add("-" + e.Key));
            host.RegisterEvent<CarrierDestroyedEvent>(_ => notices.Add("destroyed"));
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var create = host.CreateValue();
            host.Advance();
            var id = create.Results[0].CarrierId;
            var source = Guid.NewGuid();
            host.Submit(CarrierOperation.AddTag(id, TagKey), CarrierOperation.AddSourcedTag(id, TagKey, source));
            host.Advance();
            Assert.That(notices, Is.EqualTo(new[] { "+" + TagKey }));
            Assert.That(host.Tags.FindCarriersWithTag("core.frame"), Is.EqualTo(new[] { id }));

            host.Submit(CarrierOperation.RemoveTag(id, TagKey));
            host.Advance();
            Assert.That(notices, Is.EqualTo(new[] { "+" + TagKey }));
            Assert.That(host.Tags.HasTag(id, TagKey), Is.True);
            host.Submit(CarrierOperation.DestroyCarrier(id));
            host.Advance();
            Assert.That(notices, Is.EqualTo(new[] { "+" + TagKey, "destroyed" }));
            Assert.That(host.Tags.FindCarriersWithTag("core.frame"), Is.Empty);
        }

        [Test]
        public void InvalidAtomicWriteDoesNotPartiallyApplyAndValidWritesPublishTogether()
        {
            using var host = new Host();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var first = host.CreateValue();
            var second = host.CreateValue();
            host.Advance();
            var a = first.Results[0].CarrierId;
            var b = second.Results[0].CarrierId;
            var rejected = host.Submit(CarrierOperation.ModifyValuesAtomically(new[]
            {
                new CarrierValueWrite(new CarrierField(a, typeof(ValueTrait), ValueKey), Add(4)),
                new CarrierValueWrite(new CarrierField(b, typeof(ValueTrait), "missing"), Add(5))
            }));
            var accepted = host.Submit(CarrierOperation.ModifyValuesAtomically(new[]
            {
                new CarrierValueWrite(new CarrierField(a, typeof(ValueTrait), ValueKey), Add(2)),
                new CarrierValueWrite(new CarrierField(b, typeof(ValueTrait), ValueKey), Add(3))
            }));
            host.Runtime.EndFrame();
            Assert.That(new[] { host.ValueOf(a), host.ValueOf(b) }, Is.EqualTo(new[] { 10d, 10d }));
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            Assert.That(rejected.Results.Single().Status, Is.EqualTo(Status.ValidationFailed));
            Assert.That(accepted.Results.Single().Status, Is.EqualTo(Status.Succeeded));
            Assert.That(new[] { host.ValueOf(a), host.ValueOf(b) }, Is.EqualTo(new[] { 12d, 13d }));
        }

        [Test]
        public void SameFrameCancellationNeverPublishesAnIdAndReferenceCannotBeRebound()
        {
            using var host = new Host();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var pending = new CarrierPendingReference();
            var removed = host.Submit(CarrierOperation.DestroyCarrier(pending), CarrierOperation.DestroyCarrier(pending));
            var created = host.Submit(CarrierOperation.CreateCarrier(TypeKey, pending), Change(pending, 2));
            host.Advance();
            Assert.That(removed.Results.Select(result => result.Status), Is.EqualTo(new[] { Status.Succeeded, Status.Conflict }));
            Assert.That(created.Results.Select(result => result.Status), Is.EqualTo(new[] { Status.Superseded, Status.Superseded }));
            Assert.That(created.Results[0].CarrierId, Is.Zero);
            Assert.That(host.Carrier.TotalCarrierCount, Is.Zero);
            var reused = host.Submit(CarrierOperation.CreateCarrier(TypeKey, pending));
            var fresh = host.CreateValue();
            host.Advance();
            Assert.That(reused.Results[0].Status, Is.EqualTo(Status.ValidationFailed));
            Assert.That(fresh.Results[0].CarrierId, Is.EqualTo(1));
        }

        [Test]
        public void PausingFromNotificationKeepsCollectionWithoutDispatchingAgain()
        {
            using var host = new Host();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            var first = host.CreateValue();
            CarrierBatchReceipt next = null;
            var callbacks = 0;
            first.TryRegisterCompletion(receipt =>
            {
                callbacks++;
                next = host.Submit(Change(receipt.Results[0].CarrierId, 2));
                host.Pause();
            });
            host.Runtime.EndFrame();
            Assert.That(host.Runtime.TryBeginFrame(), Is.False);
            Assert.That(host.Runtime.TryBeginFrame(), Is.False);
            Assert.That(host.Carrier.GetTrait<ValueTrait>(first.Results[0].CarrierId).Value, Is.EqualTo(10));
            var dto = host.Carrier.GetTrait<ValueTrait>(first.Results[0].CarrierId);
            dto.Value = -1;
            Assert.That(host.Carrier.GetTrait<ValueTrait>(first.Results[0].CarrierId).Value, Is.EqualTo(10));
            host.Resume();
            Assert.That(host.Runtime.TryBeginFrame(), Is.True);
            host.Advance();
            Assert.That(callbacks, Is.EqualTo(1));
            Assert.That(next.Results[0].Status, Is.EqualTo(Status.Succeeded));
            Assert.That(host.ValueOf(first.Results[0].CarrierId), Is.EqualTo(12));
        }

        private static CarrierOperation Change(CarrierTarget target, double delta) =>
            CarrierOperation.ModifyValue(target, typeof(ValueTrait), ValueKey, Add(delta));

        private static CarrierModifier[] Add(double delta) => new[] { new CarrierModifier(CarrierModifierOperation.BaseAdd, delta) };

        [Serializable]
        private sealed class ValueTrait : IDataTrait
        {
            public double Value;
            public string TraitTypeName => nameof(ValueTrait);
            public IDataTrait Clone() => new ValueTrait { Value = Value };
            public string ToJson() => JsonUtility.ToJson(this);
            public void FromJson(string json) => JsonUtility.FromJsonOverwrite(json, this);
        }

        [Serializable]
        private sealed class FlagTrait : IDataTrait
        {
            public double Value;
            public string TraitTypeName => nameof(FlagTrait);
            public IDataTrait Clone() => new FlagTrait { Value = Value };
            public string ToJson() => JsonUtility.ToJson(this);
            public void FromJson(string json) => JsonUtility.FromJsonOverwrite(json, this);
        }

        private sealed class Host : Architecture
        {
            internal readonly ECSRuntimeService Runtime = new();
            internal readonly ECSCarrierService Carrier;
            internal readonly ECSTagService Tags;

            internal Host()
            {
                Carrier = new ECSCarrierService(Runtime);
                Tags = new ECSTagService(Runtime);
                Initialize();
                Assert.That(Carrier.RegisterType(TypeKey), Is.Positive);
                Assert.That(Carrier.RegisterAttributeSet(new Dictionary<string, double> { [ValueKey] = 10 },
                    values => new ValueTrait { Value = values[ValueKey] }), Is.True);
            }

            public override string ArchitectureType => "ecs-frame-test";

            protected override void RegisterComponents()
            {
                RegisterService(Runtime);
                RegisterService<ICarrierService>(Carrier);
                RegisterService<ITagService>(Tags);
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
            }

            internal CarrierBatchReceipt Submit(params CarrierOperation[] operations)
            {
                var result = Carrier.Submit(operations);
                Assert.That(result.State, Is.EqualTo(CarrierBatchState.Queued));
                Assert.That(result.Receipt, Is.Not.Null);
                return result.Receipt;
            }

            internal CarrierBatchReceipt CreateValue()
            {
                var pending = new CarrierPendingReference();
                return Submit(CarrierOperation.CreateCarrier(TypeKey, pending), CarrierOperation.AddTrait(pending, typeof(ValueTrait)));
            }

            internal void Advance()
            {
                Runtime.EndFrame();
                Assert.That(Runtime.TryBeginFrame(), Is.True);
            }

            internal double ValueOf(int id)
            {
                Assert.That(Carrier.TryGetValue(id, typeof(ValueTrait), ValueKey, out var value), Is.True);
                return value;
            }
        }
    }
}
