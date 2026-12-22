using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;
using Unity.Entities;
using StoragePayload = NexusFramework.ECS.ECSCarrierService.CarrierPayload;

namespace NexusFramework.ECS.Tests
{
    public sealed class ECSCarrierStorageTests
    {
        private const string TypeA = "core:actor/a";
        private const string TypeB = "core:actor/b";
        private const string DomainA = "carrier.instance/" + TypeA;

        [Test]
        public void ReportNumericSlotStorageWithIndependentBasis()
        {
            var type = typeof(ECSCarrierService).GetNestedType("AttributeSlot",
                System.Reflection.BindingFlags.NonPublic);
            Assert.That(type, Is.Not.Null);
            int bytes = System.Runtime.InteropServices.Marshal.SizeOf(type);
            Assert.That(bytes, Is.GreaterThanOrEqualTo(2 * sizeof(int) + 2 * sizeof(double)));
            UnityEngine.Debug.Log($"ECS_SLOT bytes={bytes} offsets=" +
                $"{System.Runtime.InteropServices.Marshal.OffsetOf(type, "Basis")}," +
                $"{System.Runtime.InteropServices.Marshal.OffsetOf(type, "Value")}");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RegistersMatchingServicesRegardlessOfOrder(bool runtimeFirst)
        {
            using var host = new Host(runtimeFirst);
            var defaultWorld = World.DefaultGameObjectInjectionWorld;
            host.Initialize();

            Assert.That(host.GetService<ICarrierService>(), Is.SameAs(host.Carrier));
            Assert.That(host.GetService<ITagService>(), Is.SameAs(host.Tags));
            Assert.That(host.Carrier.ReadMode, Is.EqualTo(CarrierReadMode.Snapshot));
            Assert.That(World.DefaultGameObjectInjectionWorld, Is.SameAs(defaultWorld));
            var type = host.Carrier.RegisterType(" core : actor/a ");
            Assert.That(type, Is.Positive);
            Assert.That(host.Carrier.GetTypeId(TypeA), Is.EqualTo(type));
            Assert.That(host.Carrier.GetTypeName(type), Is.EqualTo(TypeA));
            Assert.That(host.Carrier.RegisterType(TypeA), Is.EqualTo(type));

            var child = host.Tags.InternTag(" actor . alert ");
            Assert.That(host.Tags.TryGetTagId("actor", out var parent), Is.True);
            Assert.That(host.Tags.GetTagKey(child), Is.EqualTo("actor.alert"));
            Assert.That(host.Tags.MatchesOrIsAncestor(child, parent), Is.True);
            Assert.That(host.Tags.MatchesOrIsAncestor(parent, child), Is.False);
        }

        [Test]
        public void RootAndTraitAreStoredInEntitiesWithoutPublicRealtimeAccess()
        {
            using var host = new Host();
            host.Initialize();
            var type = host.Carrier.RegisterType(TypeA);
            var id = host.Carrier.CreateStoredCarrier(type);
            Assert.That(host.Carrier.TryGetStoredEntity(id, out var entity), Is.True);
            var root = host.Runtime.Entities.GetComponentData<ECSCarrierService.CarrierRoot>(entity);
            Assert.That((root.Id, root.TypeId), Is.EqualTo((id, type)));
            Assert.That(host.Carrier.AttachStoredPayload(id, new StoragePayload { Value = 9 }), Is.False);
            Assert.That(host.Carrier.RegisterStoredTrait(typeof(string)), Is.False);
            Assert.That(host.Carrier.RegisterStoredTrait(typeof(StoragePayload)), Is.True);
            Assert.That(host.Carrier.AttachStoredPayload(id, new StoragePayload { Value = 9 }), Is.True);
            Assert.That(host.Carrier.AttachStoredPayload(id, new StoragePayload { Value = 16 }), Is.False);
            Assert.That(host.Carrier.TryGetStoredPayload(id, out var payload), Is.True);
            Assert.That(payload.Value, Is.EqualTo(9));
            Assert.That(host.Carrier.FindStoredWithPayload(), Is.EqualTo(new[] { id }));

            Assert.That(host.Carrier.IsCarrierValid(id), Is.False);
            Assert.That(host.Carrier.GetAllCarriers(), Is.Empty);
            Assert.That(host.Tags.IsCarrierKnown(id), Is.False);
            Assert.That(host.Carrier.Submit(new[] { CarrierOperation.DestroyCarrier(id) }).State, Is.EqualTo(CarrierBatchState.Rejected));
            Assert.That(host.Carrier.DestroyCarrier(id), Is.False);
            Assert.That(host.Carrier.CreateCarrier(TypeB), Is.Zero);
            Assert.That(host.CreateCarrier(TypeB), Is.Zero);
            Assert.That(host.Carrier.IsTypeRegistered(TypeB), Is.False);
            Assert.DoesNotThrow(() => host.Tags.OnCarrierDestroyed(id));
            Assert.That(host.Carrier.TryGetStoredEntity(id, out _), Is.True);

            Assert.That(host.Carrier.RemoveStoredPayload(id), Is.True);
            Assert.That(host.Carrier.TryGetStoredPayload(id, out _), Is.False);
            Assert.That(host.Carrier.FindStoredWithPayload(), Is.Empty);
        }

        [Test]
        public void DestroyClearsStorageBeforeTheOriginalDomainCanReuseItsId()
        {
            using var host = new Host();
            host.Initialize();
            var a = host.Carrier.RegisterType(TypeA);
            var b = host.Carrier.RegisterType(TypeB);
            var id = host.Carrier.CreateStoredCarrier(a);
            var other = host.Carrier.CreateStoredCarrier(b);
            Assert.That(id, Is.Positive.And.Not.EqualTo(other));
            Assert.That(host.Carrier.TryGetStoredEntity(id, out var entity), Is.True);
            host.Carrier.RegisterStoredTrait(typeof(StoragePayload));
            host.Carrier.AttachStoredPayload(id, new StoragePayload { Value = 7 });

            Assert.That(host.Carrier.DestroyStoredCarrier(id), Is.True);
            Assert.That(host.Carrier.DestroyStoredCarrier(id), Is.False);
            Assert.That(host.Runtime.Entities.Exists(entity), Is.False);
            Assert.That(host.Carrier.FindStoredByType(a), Is.Empty);
            Assert.That(host.Carrier.FindStoredByType(b), Is.EqualTo(new[] { other }));
            Assert.That(host.Carrier.FindStoredWithPayload(), Is.Empty);
            Assert.That(host.Ids.IsAlive(DomainA, id), Is.True);
            Assert.That(host.Ids.Allocate("carrier.instance"), Is.Zero);
            Assert.That(host.Ids.Release(DomainA, id), Is.False);
            Assert.That(host.Carrier.CreateStoredCarrier(a), Is.Not.EqualTo(id));

            host.Runtime.ReleaseRetiredIds();
            Assert.That(host.Ids.IsAlive(DomainA, id), Is.False);
            Assert.That(host.Carrier.CreateStoredCarrier(b), Is.Not.EqualTo(id));
            Assert.That(host.Carrier.CreateStoredCarrier(a), Is.EqualTo(id));
            Assert.That(host.Carrier.TryGetStoredEntity(id, out var replacement), Is.True);
            Assert.That(replacement, Is.Not.EqualTo(entity));
            Assert.That(host.Runtime.Entities.Exists(replacement), Is.True);
            Assert.That(host.Runtime.Entities.Exists(entity), Is.False);
            Assert.That(host.Carrier.TryGetStoredPayload(id, out _), Is.False);
        }

        [Test]
        public void EqualRuntimeIdsDoNotCoupleArchitectures()
        {
            using var first = new Host(id: 241);
            using var second = new Host(id: 242);
            first.Initialize();
            second.Initialize();
            var firstId = first.Carrier.CreateStoredCarrier(first.Carrier.RegisterType(TypeA));
            var secondId = second.Carrier.CreateStoredCarrier(second.Carrier.RegisterType(TypeA));
            Assert.That(firstId, Is.Positive.And.EqualTo(secondId));
            Assert.That(HasWorld(241), Is.True);
            Assert.That(HasWorld(242), Is.True);

            var closingBeforeNotification = false;
            first.RegisterEvent<ArchitectureBeforeShutdownEvent>(_ =>
                closingBeforeNotification = ((IArchitectureLifecycleCoordinator)first).IsClosing && !first.Runtime.CanAccess);
            first.Shutdown();

            Assert.That(closingBeforeNotification, Is.True);
            Assert.That(HasWorld(241), Is.False);
            Assert.That(HasWorld(242), Is.True);
            Assert.That(second.Carrier.TryGetStoredEntity(secondId, out _), Is.True);
            Assert.That(second.Ids.IsAlive(DomainA, secondId), Is.True);
        }

        [Test]
        public void RejectsMismatchedPairBeforeCreatingAWorld()
        {
            using var host = new Host(true, id: 243, mismatched: true);
            Assert.Throws<InvalidOperationException>(() => host.Initialize());
            Assert.That(host.State, Is.EqualTo(ArchitectureState.InitializationFailed));
            Assert.That(HasWorld(243), Is.False);
        }

        [Test]
        public void StartupRollbackDisposesWorldWithoutRunningNormalShutdownPreparation()
        {
            using var host = new Host(true, id: 244, failStartup: true);
            Assert.Throws<InvalidOperationException>(() => host.Initialize());
            Assert.That(host.HadWorldDuringInitialization, Is.True);
            Assert.That(host.PreparationRan, Is.False);
            Assert.That(host.Runtime.CanAccess, Is.False);
            Assert.That(HasWorld(244), Is.False);
            Assert.That(host.Ids.IsAlive(DomainA, host.CreatedDuringInitialization), Is.False);
        }

        [Test]
        public void ShutdownPreparationRunsBetweenLifecycleCallbacks()
        {
            using var host = new Host();
            host.Initialize();
            var preparedDuringBeforeShutdown = true;
            host.RegisterEvent<ArchitectureBeforeShutdownEvent>(_ => preparedDuringBeforeShutdown = host.PreparationRan);
            host.Shutdown();
            Assert.That(preparedDuringBeforeShutdown, Is.False);
            Assert.That(host.PreparedDuringOnShutdown, Is.True);
        }

        [Test]
        public void DirectComponentLifecycleCallsCannotChangeAnActiveWorld()
        {
            using var host = new Host(id: 245);
            host.Initialize();
            var world = FindWorld(245);
            Assert.Throws<InvalidOperationException>(((ICanInit)host.Runtime).Init);
            Assert.Throws<InvalidOperationException>(((ICanInit)host.Runtime).Deinit);
            Assert.Throws<InvalidOperationException>(((ICanInit)host.Carrier).Deinit);
            Assert.Throws<InvalidOperationException>(((ICanInit)host.Tags).Deinit);
            Assert.That(FindWorld(245), Is.SameAs(world));
            Assert.That(host.Runtime.CanAccess, Is.True);
        }

        [Test]
        public void ShutdownAcceptsAnAlreadyDisposedWorld()
        {
            using var host = new Host(id: 246);
            host.Initialize();
            FindWorld(246).Dispose();
            Assert.That(host.Runtime.CanAccess, Is.False);
            Assert.DoesNotThrow(host.Shutdown);
            Assert.That(host.State, Is.EqualTo(ArchitectureState.Shutdown));
        }

        [Test]
        public void AttributeSetsOwnSameNamedSlotsIndependently()
        {
            using var host = new Host();
            host.Initialize();
            var initial = new Dictionary<string, double> { ["current"] = 10 };
            Assert.That(host.Carrier.RegisterAttributeSet<Stock>(initial), Is.True);
            initial["current"] = 999;
            Assert.That(host.Carrier.RegisterAttributeSet<Cash>(new Dictionary<string, double> { ["current"] = double.NaN }), Is.False);
            Assert.That(host.Carrier.RegisterAttributeSet<Cash>(new Dictionary<string, double> { ["current"] = 20 }), Is.True);
            var id = host.Carrier.CreateStoredCarrier(host.Carrier.RegisterType(TypeA));
            Assert.That(host.Carrier.AttachStoredAttributeSet(id, typeof(Stock)), Is.True);
            Assert.That(host.Carrier.AttachStoredAttributeSet(id, typeof(Cash)), Is.True);
            Assert.That(host.Carrier.AttachStoredAttributeSet(id, typeof(Stock)), Is.False);
            var stock = Bind<Stock>(host, id);
            var cash = Bind<Cash>(host, id);
            Assert.That(host.Carrier.TryBindStoredAttribute(id, typeof(Stock), "Current", out _), Is.False);
            var copy = host.Carrier.CopyStoredAttributeSet(id, typeof(Stock));
            var supplied = new[] { new CarrierModifier(CarrierModifierOperation.BaseAdd, 3) };
            var edit = new ECSCarrierService.NumericOperation(stock, supplied);
            supplied[0] = new CarrierModifier(CarrierModifierOperation.BaseAdd, 999);
            Assert.That(host.Carrier.ApplyStoredNumericPhase(new[] { edit }), Is.EqualTo(new[] { true }));
            Assert.That(copy["current"], Is.EqualTo(10));
            Assert.That(Read(host, stock), Is.EqualTo(13));
            Assert.That(Read(host, cash), Is.EqualTo(20));
            Assert.That(host.Carrier.RemoveStoredAttributeSet(id, typeof(Stock)), Is.True);
            Assert.That(host.Carrier.TryGetStoredValue(stock, out _), Is.False);
            Assert.That(host.Carrier.CopyStoredAttributeSet(id, typeof(Stock)), Is.Null);
            Assert.That(Read(host, cash), Is.EqualTo(20));
            Assert.That(host.Carrier.TryGetValue(id, typeof(Cash), "current", out _), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RulesReadOnePrestateAndMergeWithDirectModifiers(bool reverse)
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Carrier.RegisterAttributeSet<Stock>(new Dictionary<string, double> { ["current"] = 10 }), Is.True);
            var type = host.Carrier.RegisterType(TypeA);
            var source = host.Carrier.CreateStoredCarrier(type);
            var target = host.Carrier.CreateStoredCarrier(type);
            var from = Bind<Stock>(host, source);
            var to = Bind<Stock>(host, target);
            Assert.That(host.Carrier.AttachStoredAttributeSet(source, typeof(Stock)), Is.True);
            Assert.That(host.Carrier.AttachStoredAttributeSet(target, typeof(Stock)), Is.True);
            Assert.That(host.Carrier.RegisterAttributeRule("core:rule/add-stock", AddInput), Is.True);
            var changeSource = Edit(from, CarrierModifierOperation.BaseAdd, 5);
            var rule = new ECSCarrierService.NumericOperation(to, "core:rule/add-stock", 2, new[] { from });
            var multiply = Edit(to, CarrierModifierOperation.Multiply, 2);
            var operations = reverse ? new[] { rule, multiply, changeSource } : new[] { changeSource, rule, multiply };
            Assert.That(host.Carrier.ApplyStoredNumericPhase(operations), Is.EqualTo(new[] { true, true, true }));
            Assert.That(Read(host, from), Is.EqualTo(15));
            Assert.That(Read(host, to), Is.EqualTo(60));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InvalidRulesFailWholeSlotButNotUnrelatedSlots(bool throws)
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Carrier.RegisterAttributeSet<Stock>(new Dictionary<string, double> { ["current"] = 10 }), Is.True);
            var type = host.Carrier.RegisterType(TypeA);
            var a = host.Carrier.CreateStoredCarrier(type);
            var b = host.Carrier.CreateStoredCarrier(type);
            Assert.That(host.Carrier.AttachStoredAttributeSet(a, typeof(Stock)), Is.True);
            Assert.That(host.Carrier.AttachStoredAttributeSet(b, typeof(Stock)), Is.True);
            var first = Bind<Stock>(host, a);
            var second = Bind<Stock>(host, b);
            bool Evaluate(ECSCarrierService.AttributeRuleContext context, double parameter, out IReadOnlyList<CarrierModifier> modifiers)
            {
                if (throws) throw new InvalidOperationException("Injected rule failure.");
                return AddInput(context, parameter, out modifiers);
            }
            Assert.That(host.Carrier.RegisterAttributeRule("core:rule/read", Evaluate), Is.True);
            var input = throws ? first : default;
            var result = host.Carrier.ApplyStoredNumericPhase(new[]
            {
                Edit(first, CarrierModifierOperation.BaseAdd, 3),
                new ECSCarrierService.NumericOperation(first, "core:rule/read", 1, new[] { input }),
                Edit(second, CarrierModifierOperation.BaseAdd, 5)
            });
            Assert.That(result, Is.EqualTo(new[] { false, false, true }));
            Assert.That(Read(host, first), Is.EqualTo(10));
            Assert.That(Read(host, second), Is.EqualTo(15));
        }

        [Test]
        public void RuleCannotChangeWorldOrLifecycleDuringEvaluation()
        {
            using var host = new Host();
            host.Initialize();
            Assert.That(host.Carrier.RegisterAttributeSet<Stock>(new Dictionary<string, double> { ["current"] = 10 }), Is.True);
            var id = host.Carrier.CreateStoredCarrier(host.Carrier.RegisterType(TypeA));
            Assert.That(host.Carrier.AttachStoredAttributeSet(id, typeof(Stock)), Is.True);
            var field = Bind<Stock>(host, id);
            bool Evaluate(ECSCarrierService.AttributeRuleContext context, double parameter, out IReadOnlyList<CarrierModifier> modifiers)
            {
                Assert.Throws<InvalidOperationException>(host.Shutdown);
                Assert.Throws<InvalidOperationException>(host.Pause);
                Assert.That(host.Carrier.DestroyStoredCarrier(id), Is.False);
                Assert.That(host.Tags.AddStoredTag(id, "warehouse.blocked"), Is.False);
                Assert.That(context.TryRead(1, out _), Is.False);
                return AddInput(context, parameter, out modifiers);
            }
            Assert.That(host.Carrier.RegisterAttributeRule("core:rule/protected", Evaluate), Is.True);
            var operation = new ECSCarrierService.NumericOperation(field, "core:rule/protected", 1, new[] { field });
            var input = new SingleOperationList(() =>
            {
                Assert.Throws<InvalidOperationException>(host.Shutdown);
                Assert.That(host.Carrier.DestroyStoredCarrier(id), Is.False);
                return operation;
            });
            Assert.That(host.Carrier.ApplyStoredNumericPhase(input), Is.EqualTo(new[] { true }));
            Assert.That(Read(host, field), Is.EqualTo(20));
            Assert.That(host.Carrier.DestroyStoredCarrier(id), Is.True);
        }

        [Test]
        public void FixedAndSourcedTagAttachmentsHaveIndependentLifetimes()
        {
            using var host = new Host();
            host.Initialize();
            var id = host.Carrier.CreateStoredCarrier(host.Carrier.RegisterType(TypeA));
            var sourceA = Guid.Empty;
            var sourceB = Guid.NewGuid();
            Assert.That(host.Tags.AddStoredTag(id, "warehouse.stock", sourceA), Is.True);
            Assert.That(host.Tags.AddStoredTag(id, " warehouse . stock ", sourceA), Is.False);
            Assert.That(host.Tags.AddStoredTag(id, "warehouse.stock", sourceB), Is.True);
            Assert.That(host.Tags.AddStoredTag(id, "warehouse.stock"), Is.True);
            Assert.That(host.Tags.CopyStoredTags(id), Is.EqualTo(new[] { "warehouse.stock" }));
            Assert.That(host.Tags.HasStoredTag(id, "warehouse"), Is.True);
            Assert.That(host.Tags.HasStoredTag(id, "warehouse", exact: true), Is.False);
            Assert.That(host.Tags.RemoveStoredTag(id, "warehouse.stock", sourceA), Is.True);
            Assert.That(host.Tags.RemoveStoredTag(id, "warehouse.stock"), Is.True);
            Assert.That(host.Tags.HasStoredTag(id, "warehouse.stock", exact: true), Is.True);
            Assert.That(host.Tags.AddStoredTag(id, "warehouse.stock"), Is.True);
            Assert.That(host.Tags.RemoveStoredTag(id, "warehouse.stock", sourceB), Is.True);
            Assert.That(host.Tags.HasStoredTag(id, "warehouse.stock", exact: true), Is.True);
            Assert.That(host.Tags.RemoveStoredTag(id, "warehouse.stock"), Is.True);
            Assert.That(host.Tags.HasStoredTag(id, "warehouse.stock"), Is.False);
            Assert.That(host.Tags.HasTag(id, "warehouse.stock"), Is.False);
        }

        [Test]
        public void TagReverseQueryUsesLiveCandidatesAndDropsDestroyedAttachments()
        {
            using var host = new Host();
            host.Initialize();
            var type = host.Carrier.RegisterType(TypeA);
            var neverTagged = host.Carrier.CreateStoredCarrier(type);
            var removed = host.Carrier.CreateStoredCarrier(type);
            var blocked = host.Carrier.CreateStoredCarrier(type);
            Assert.That(host.Tags.AddStoredTag(removed, "warehouse.blocked"), Is.True);
            Assert.That(host.Tags.RemoveStoredTag(removed, "warehouse.blocked"), Is.True);
            Assert.That(host.Tags.AddStoredTag(blocked, "warehouse.blocked"), Is.True);
            Assert.That(host.Tags.AddStoredTag(blocked, "warehouse.stock"), Is.True);
            Assert.That(host.Tags.FindStoredCarriersWithTags(new TagQuery(none: new[] { "warehouse.blocked" })),
                Is.EquivalentTo(new[] { neverTagged, removed }));
            Assert.That(host.Tags.FindStoredCarriersWithTags(new TagQuery(all: new[] { "warehouse" },
                any: new[] { "warehouse.stock", "unknown" }, none: new[] { "warehouse.closed" })), Is.EqualTo(new[] { blocked }));
            Assert.That(host.Carrier.DestroyStoredCarrier(blocked), Is.True);
            host.Runtime.ReleaseRetiredIds();
            Assert.That(host.Carrier.CreateStoredCarrier(type), Is.EqualTo(blocked));
            Assert.That(host.Tags.CopyStoredTags(blocked), Is.Empty);
            Assert.That(host.Tags.FindStoredCarriersWithTags(new TagQuery(all: new[] { "warehouse" })), Is.Empty);
        }

        private static ECSCarrierService.BoundAttribute Bind<T>(Host host, int carrierId)
        {
            Assert.That(host.Carrier.TryBindStoredAttribute(carrierId, typeof(T), "current", out var field), Is.True);
            return field;
        }

        private static double Read(Host host, ECSCarrierService.BoundAttribute field)
        {
            Assert.That(host.Carrier.TryGetStoredValue(field, out var value), Is.True);
            return value;
        }

        private static ECSCarrierService.NumericOperation Edit(ECSCarrierService.BoundAttribute field,
            CarrierModifierOperation operation, double value) => new(field, new[] { new CarrierModifier(operation, value) });

        private static bool AddInput(ECSCarrierService.AttributeRuleContext context, double parameter,
            out IReadOnlyList<CarrierModifier> modifiers)
        {
            modifiers = null;
            if (!context.TryRead(0, out var value)) return false;
            modifiers = new[] { new CarrierModifier(CarrierModifierOperation.BaseAdd, value * parameter) };
            return true;
        }

        private sealed class SingleOperationList : IReadOnlyList<ECSCarrierService.NumericOperation>
        {
            private readonly Func<ECSCarrierService.NumericOperation> mRead;

            internal SingleOperationList(Func<ECSCarrierService.NumericOperation> read) => mRead = read;
            public int Count => 1;
            public ECSCarrierService.NumericOperation this[int index] => index == 0 ? mRead() : throw new ArgumentOutOfRangeException(nameof(index));
            public IEnumerator<ECSCarrierService.NumericOperation> GetEnumerator() { yield return this[0]; }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private class Stock : IDataTrait
        {
            public string TraitTypeName => GetType().Name;
            public IDataTrait Clone() => (IDataTrait)MemberwiseClone();
            public string ToJson() => "{}";
            public void FromJson(string json) { }
        }

        private sealed class Cash : Stock { }

        private static bool HasWorld(int id) => FindWorld(id) != null;

        private static World FindWorld(int id)
        {
            foreach (var world in World.All)
                if (world.Name == $"NexusFramework ECS ({id})") return world;
            return null;
        }

        private sealed class Host : Architecture
        {
            private readonly bool mRuntimeFirst;
            private readonly bool mFailStartup;
            internal readonly ECSRuntimeService Runtime = new();
            internal readonly ECSCarrierService Carrier;
            internal readonly ECSTagService Tags;
            internal readonly IDService Ids = new();
            internal bool PreparationRan;
            internal bool PreparedDuringOnShutdown;
            internal bool HadWorldDuringInitialization;
            internal int CreatedDuringInitialization;

            internal Host(bool runtimeFirst = false, byte id = 0, bool mismatched = false, bool failStartup = false) : base(id)
            {
                mRuntimeFirst = runtimeFirst;
                mFailStartup = failStartup;
                Carrier = new ECSCarrierService(Runtime);
                Tags = new ECSTagService(mismatched ? new ECSRuntimeService() : Runtime);
            }

            public override string ArchitectureType => "ecs-a-test";

            protected override void RegisterComponents()
            {
                if (mRuntimeFirst) RegisterService(Runtime);
                RegisterService<ICarrierService>(Carrier);
                RegisterService<ITagService>(Tags);
                RegisterService<IIDService>(Ids);
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
                if (!mRuntimeFirst) RegisterService(Runtime);
            }

            protected override void OnInit()
            {
                ((IArchitectureLifecycleCoordinator)this).RegisterShutdownPreparation(() => PreparationRan = true);
                if (!mFailStartup) return;
                HadWorldDuringInitialization = HasWorld(ArchitectureId);
                CreatedDuringInitialization = Carrier.CreateStoredCarrier(Carrier.RegisterType(TypeA));
                throw new InvalidOperationException("Injected ECS startup failure.");
            }

            protected override void OnShutdown() => PreparedDuringOnShutdown = PreparationRan;
        }
    }
}
