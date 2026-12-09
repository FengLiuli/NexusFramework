using System;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;

namespace NexusFramework.Core.Tests
{
    [TestFixture]
    public class IDServiceTests
    {
        private const string Domain = "app.items";

        [Test]
        public void MixedAllocations_ShareOccupancyWithoutFabricatingKeys()
        {
            IIDService service = new IDService();

            Assert.That(service.TryBind(Domain, "app:fixed", 1), Is.True);
            var typed = service.Allocate(Domain, 17);
            var keyed = service.Intern(Domain, " app : apple ");
            var untyped = service.Allocate(Domain);

            Assert.That(typed, Is.EqualTo(2));
            Assert.That(keyed, Is.EqualTo(3));
            Assert.That(untyped, Is.EqualTo(4));
            Assert.That(service.Intern(Domain, "app:apple"), Is.EqualTo(keyed));
            Assert.That(service.TryGetId(Domain, "app : apple", out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(keyed));
            Assert.That(service.TryGetKey(Domain, keyed, out var key), Is.True);
            Assert.That(key, Is.EqualTo("app:apple"));
            Assert.That(service.IsAlive(Domain, typed), Is.True);
            Assert.That(service.TryGetKey(Domain, typed, out key), Is.False);
            Assert.That(key, Is.Null);
            Assert.That(service.TryGetTypeId(Domain, typed, out var type), Is.True);
            Assert.That(type, Is.EqualTo(17));
            Assert.That(service.TryGetTypeId(Domain, untyped, out type), Is.False);
            Assert.That(type, Is.Zero);
        }

        [Test]
        public void ExplicitBind_RejectsConflictsAndSupportsSparseCode()
        {
            IIDService service = new IDService();
            const int code = int.MaxValue;

            Assert.That(service.TryBind(Domain, "app:built-in", code), Is.True);
            Assert.That(service.TryBind(Domain, " app : built-in ", code), Is.True);
            Assert.That(service.TryBind(Domain, "app:built-in", 9), Is.False);
            Assert.That(service.TryBind(Domain, "app:other", code), Is.False);
            var unkeyed = service.Allocate(Domain, 27);
            Assert.That(unkeyed, Is.EqualTo(1));
            Assert.That(service.TryBind(Domain, "app:other", unkeyed), Is.False);

            Assert.That(service.TryGetId(Domain, "app:built-in", out var existing), Is.True);
            Assert.That(existing, Is.EqualTo(code));
            Assert.That(service.TryGetKey(Domain, code, out var key), Is.True);
            Assert.That(key, Is.EqualTo("app:built-in"));
            Assert.That(service.TryGetId(Domain, "app:other", out _), Is.False);
            Assert.That(service.TryGetKey(Domain, unkeyed, out _), Is.False);
            Assert.That(service.TryGetTypeId(Domain, unkeyed, out var typeId), Is.True);
            Assert.That(typeId, Is.EqualTo(27));
            Assert.That(service.IsAlive(Domain, 9), Is.False);
        }

        [Test]
        public void ReleaseByIdOrKey_RemovesBothDirectionsAndReusesInLifoOrder()
        {
            IIDService service = new IDService();
            var first = service.Intern(Domain, "app:first");
            var second = service.Intern(Domain, "app:second");
            var third = service.Allocate(Domain, 17);

            Assert.That(service.Release(Domain, first), Is.True);
            Assert.That(service.Release(Domain, "app : second"), Is.True);
            Assert.That(service.Release(Domain, "app:first"), Is.False);
            Assert.That(service.Release(Domain, second), Is.False);
            Assert.That(service.Release(Domain, third), Is.True);
            Assert.That(service.Release(Domain, third), Is.False);

            Assert.That(service.TryGetId(Domain, "app:first", out _), Is.False);
            Assert.That(service.TryGetId(Domain, "app:second", out _), Is.False);
            Assert.That(service.TryGetKey(Domain, first, out _), Is.False);
            Assert.That(service.TryGetKey(Domain, second, out _), Is.False);
            Assert.That(service.TryGetTypeId(Domain, third, out _), Is.False);
            Assert.That(service.IsAlive(Domain, third), Is.False);

            Assert.That(service.Intern(Domain, "app:replacement"), Is.EqualTo(third));
            Assert.That(service.TryGetTypeId(Domain, third, out _), Is.False);
            Assert.That(service.TryBind(Domain, "app:explicit-reuse", second), Is.True);
            Assert.That(service.Allocate(Domain), Is.EqualTo(first));
            Assert.That(service.Allocate(Domain), Is.EqualTo(4));
        }

        [Test]
        public void ComposedService_RejectsDirectDeinit_AndStopsIssuingIdsAfterShutdown()
        {
            using var architecture = CarrierTestHost.Start(out var carriers);
            var service = architecture.GetService<IIDService>();
            var first = carriers.CreateCarrier("app:actor");
            Assert.That(first, Is.GreaterThan(0));
            Assert.Throws<InvalidOperationException>(() => service.Deinit());
            Assert.That(carriers.IsCarrierValid(first), Is.True);
            Assert.That(carriers.CreateCarrier("app:actor"), Is.Not.EqualTo(first));
            architecture.Shutdown();
            Assert.That(service.Allocate(Domain), Is.Zero);
        }

        [Test]
        public void DomainState_IsolatedByNameAndServiceAndClearedOnDeinit()
        {
            IIDService first = new IDService();
            IIDService second = new IDService();
            first.Init();
            second.Init();

            Assert.That(first.Intern(Domain, "app:apple"), Is.EqualTo(1));
            Assert.That(first.Allocate("app.npcs", 13), Is.EqualTo(1));
            Assert.That(second.Intern(Domain, "app:other"), Is.EqualTo(1));
            Assert.That(second.TryGetId(Domain, "app:apple", out _), Is.False);
            Assert.That(first.TryGetId("app.npcs", "app:apple", out _), Is.False);
            Assert.That(first.TryGetTypeId(Domain, 1, out _), Is.False);
            first.Deinit();

            Assert.That(first.IsAlive(Domain, 1), Is.False);
            Assert.That(first.IsAlive("app.npcs", 1), Is.False);
            Assert.That(second.TryGetId(Domain, "app:other", out var otherId), Is.True);
            Assert.That(otherId, Is.EqualTo(1));
        }

        [TestCase("app.fixed", false, "app.fixed")]
        [TestCase("app.groups/", true, "app.groups/first")]
        public void ReservedDomain_RequiresMatchingLiveAccessForEveryWrite(string scope, bool prefix, string domain)
        {
            var service = new IDService();
            var other = new IDService();
            var owner = new IdDomainTestOwner(new IdDomainDeclaration(scope, isPrefix: prefix));
            var unrelated = new IdDomainTestOwner(new IdDomainDeclaration("app.unrelated"));
            var otherOwner = new IdDomainTestOwner(new IdDomainDeclaration(scope, isPrefix: prefix));
            var reservations = IdDomainTestOwner.BindStandalone(service, owner, unrelated);
            IdDomainTestOwner.BindStandalone(other, otherOwner);
            var access = owner.Access;
            const string key = "readable.entry";

            Assert.That(service.Intern(domain, key), Is.Zero);
            Assert.That(service.Allocate(" " + domain + " ", 5), Is.Zero);
            Assert.That(service.TryBind(domain, key, 1), Is.False);
            Assert.That(service.TryBind(domain, key, 1, otherOwner.Access), Is.False);
            Assert.That(service.TryBind(domain, key, 1, unrelated.Access), Is.False);
            Assert.That(service.TryBind(domain, key, 1, new IdDomainAccess(reservations, owner.IdDomains[0])), Is.False);
            Assert.That(service.TryBind(domain, key, 1, access), Is.True);
            Assert.That(access.Domain, Is.EqualTo(scope));
            Assert.That(access.Allows(service, domain), Is.True);

            Assert.That(service.Intern(domain, key), Is.Zero, "An idempotent write still requires access.");
            Assert.That(service.TryBind(domain, key, 1), Is.False);
            Assert.That(service.Release(domain, key), Is.False);
            Assert.That(service.Release(domain, 1), Is.False);
            Assert.That(service.TryGetId(domain, key, out var id), Is.True);
            Assert.That(id, Is.EqualTo(1));
            Assert.That(service.TryGetKey(domain, 1, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(key));

            reservations.Revoke();
            Assert.That(access.Allows(service, domain), Is.False);
            Assert.That(service.Release(domain, key, access), Is.False);
            Assert.That(service.Allocate(domain, 5, access), Is.Zero);
            Assert.That(service.IsAlive(domain, 1), Is.True);
        }

        [Test]
        public void Prefix_ProtectsUncreatedChildrenButNotAdjacentNames()
        {
            var service = new IDService();
            var owner = new IdDomainTestOwner(new IdDomainDeclaration("app.groups/", isPrefix: true));
            IdDomainTestOwner.BindStandalone(service, owner);

            Assert.That(service.Allocate("app.groups/future"), Is.Zero);
            Assert.That(service.Allocate("app.groups/", access: owner.Access), Is.Zero);
            Assert.That(service.Allocate("app.groups/"), Is.Zero);
            Assert.That(service.Allocate("app.groups"), Is.Positive);
            Assert.That(service.Allocate("app.groups-other/future"), Is.Positive);
            Assert.That(service.Allocate("app.groups/future", access: owner.Access), Is.Positive);
        }

        [TestCase(IdDomainKeyMode.IdKey, " app : stable ", "app:stable")]
        [TestCase(IdDomainKeyMode.PlainText, " a:b:c ", "a:b:c")]
        public void FixedDomain_SkipsReleasedExplicitIdsButAllowsExplicitRestoration(
            IdDomainKeyMode mode, string untrimmed, string key)
        {
            var service = new IDService();
            const string domain = "app.fixed";
            var owner = new IdDomainTestOwner(new IdDomainDeclaration(domain, reuseReleasedIds: false, keyMode: mode));
            IdDomainTestOwner.BindStandalone(service, owner);
            var access = owner.Access;

            Assert.That(service.TryBind(domain, untrimmed, 2, access), Is.True);
            Assert.That(service.TryGetKey(domain, 2, out var stored), Is.True);
            Assert.That(stored, Is.EqualTo(key));
            Assert.That(service.Release(domain, untrimmed, access), Is.True);
            Assert.That(service.IsAlive(domain, 2), Is.False);
            Assert.That(service.Allocate(domain, access: access), Is.EqualTo(1));
            Assert.That(service.Allocate(domain, access: access), Is.EqualTo(3));
            Assert.That(service.TryBind(domain, key, 2, access), Is.True);
            Assert.That(service.Release(domain, 2, access), Is.True);
            Assert.That(service.Allocate(domain, access: access), Is.EqualTo(4));
        }

        [Test]
        public void SharedSequence_UsesOneCursorAndKeepsReleasedIdsInTheirOwnDomains()
        {
            var service = new IDService();
            var other = new IDService();
            var declaration = new IdDomainDeclaration("app.shared/", isPrefix: true, shareNewIds: true);
            var owner = new IdDomainTestOwner(declaration);
            var otherOwner = new IdDomainTestOwner(declaration);
            IdDomainTestOwner.BindStandalone(service, owner);
            IdDomainTestOwner.BindStandalone(other, otherOwner);
            const string a = "app.shared/a";
            const string b = "app.shared/b";

            Assert.That(service.TryOpenDomain(a, null), Is.False);
            Assert.That(service.TryOpenDomain(a, otherOwner.Access), Is.False);
            Assert.That(service.TryOpenDomain(owner.Access.Domain, owner.Access), Is.False);
            Assert.That(service.TryOpenDomain(a, owner.Access), Is.True);
            Assert.That(service.TryBind(b, "explicit", 1, owner.Access), Is.False);
            Assert.That(service.Intern(b, "keyed", owner.Access), Is.Zero);
            var first = service.Allocate(a, access: owner.Access);
            Assert.That(first, Is.EqualTo(1));
            Assert.That(service.TryOpenDomain(a, owner.Access), Is.True);
            Assert.That(service.IsAlive(a, first), Is.True);
            Assert.That(service.Allocate(b, access: owner.Access), Is.EqualTo(2));
            Assert.That(other.Allocate(b, access: otherOwner.Access), Is.EqualTo(first));
            Assert.That(service.Release(b, first, owner.Access), Is.False);
            Assert.That(service.Release(a, first, owner.Access), Is.True);
            Assert.That(service.Allocate(b, access: owner.Access), Is.EqualTo(3));
            Assert.That(service.Allocate(a, access: owner.Access), Is.EqualTo(first));
        }

        [Test]
        public void SharedSequence_StopsAtIntMaxValueButCanReuseInItsOriginalDomain()
        {
            var sequence = new IDModel.IdSequence();
            var next = typeof(IDModel.IdSequence).GetField("mNextId",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            next.SetValue(sequence, int.MaxValue);
            var first = new IDModel.DomainState(true, IdDomainKeyMode.IdKey, sequence);
            var second = new IDModel.DomainState(true, IdDomainKeyMode.IdKey, sequence);

            Assert.That(first.Allocate(null, 0), Is.EqualTo(int.MaxValue));
            Assert.That(second.Allocate(null, 0), Is.Zero);
            Assert.That(first.Release(int.MaxValue), Is.True);
            Assert.That(second.Allocate(null, 0), Is.Zero);
            Assert.That(first.Allocate(null, 0), Is.EqualTo(int.MaxValue));
            Assert.That(first.Allocate(null, 0), Is.Zero);
        }
    }

    internal sealed class IdDomainTestOwner : AbstractService, IIdDomainConsumer
    {
        internal IdDomainTestOwner(IdDomainDeclaration declaration) => IdDomains = new[] { declaration };

        public System.Collections.Generic.IReadOnlyList<IdDomainDeclaration> IdDomains { get; }
        internal IdDomainAccess Access { get; private set; }
        internal int BindCount { get; private set; }
        internal Action OnBind { get; set; }

        public void BindIdDomain(IIDService ids, IdDomainAccess access)
        {
            ++BindCount;
            Access = access;
            OnBind?.Invoke();
        }

        internal static IdDomainReservations BindStandalone(IIDService ids, params IdDomainTestOwner[] owners)
        {
            var reservations = new IdDomainReservations(ids, owners);
            ids.BindDomainReservations(reservations);
            reservations.BindConsumers();
            return reservations;
        }

        protected override void OnInit() { }
        protected override void OnDeinit() { }
    }
}
