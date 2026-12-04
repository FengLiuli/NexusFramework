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
            IIdService service = new IDService();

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
            IIdService service = new IDService();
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
            IIdService service = new IDService();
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
            var service = architecture.GetService<IIdService>();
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
            IIdService first = new IDService();
            IIdService second = new IDService();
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

        [TestCase("carrier.type")]
        [TestCase("carrier.instance")]
        [TestCase("core.tag")]
        [TestCase("gas.tag")]
        public void ReservedDomain_RequiresMatchingLiveAccessForEveryWrite(string domain)
        {
            IIdService service = new IDService();
            IIdService other = new IDService();
            var access = new IdDomainAccess(service, domain);
            const string key = "readable.entry";

            Assert.That(service.Intern(domain, key), Is.Zero);
            Assert.That(service.Allocate(" " + domain + " ", 5), Is.Zero);
            Assert.That(service.TryBind(domain, key, 1), Is.False);
            Assert.That(service.TryBind(domain, key, 1, new IdDomainAccess(other, domain)), Is.False);
            Assert.That(service.TryBind(domain, key, 1, new IdDomainAccess(service, Domain)), Is.False);
            Assert.That(service.TryBind(domain, key, 1, access), Is.True);
            Assert.That(access.Domain, Is.EqualTo(domain));
            Assert.That(access.Allows(service, domain), Is.True);

            Assert.That(service.Intern(domain, key), Is.Zero, "An idempotent write still requires access.");
            Assert.That(service.TryBind(domain, key, 1), Is.False);
            Assert.That(service.Release(domain, key), Is.False);
            Assert.That(service.Release(domain, 1), Is.False);
            Assert.That(service.TryGetId(domain, key, out var id), Is.True);
            Assert.That(id, Is.EqualTo(1));
            Assert.That(service.TryGetKey(domain, 1, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(key));

            access.Revoke();
            Assert.That(access.Allows(service, domain), Is.False);
            Assert.That(service.Release(domain, key, access), Is.False);
            Assert.That(service.Allocate(domain, 5, access), Is.Zero);
            Assert.That(service.IsAlive(domain, 1), Is.True);
        }

        [TestCase("carrier.type")]
        [TestCase("core.tag")]
        [TestCase("gas.tag")]
        public void FixedDomain_SkipsReleasedExplicitIdsButAllowsExplicitRestoration(string domain)
        {
            IIdService service = new IDService();
            var access = new IdDomainAccess(service, domain);
            const string key = "stable.key";

            Assert.That(service.TryBind(domain, key, 2, access), Is.True);
            Assert.That(service.Release(domain, key, access), Is.True);
            Assert.That(service.IsAlive(domain, 2), Is.False);
            Assert.That(service.Allocate(domain, access: access), Is.EqualTo(1));
            Assert.That(service.Allocate(domain, access: access), Is.EqualTo(3));
            Assert.That(service.TryBind(domain, key, 2, access), Is.True);
            Assert.That(service.Release(domain, 2, access), Is.True);
            Assert.That(service.Allocate(domain, access: access), Is.EqualTo(4));
        }

        [Test]
        public void CarrierInstanceDomain_ReusesReleasedHandlesWithNewType()
        {
            IIdService service = new IDService();
            const string domain = "carrier.instance";
            var access = new IdDomainAccess(service, domain);
            var id = service.Allocate(domain, 11, access);

            Assert.That(id, Is.Positive);
            Assert.That(service.Release(domain, id, access), Is.True);
            Assert.That(service.Allocate(domain, 12, access), Is.EqualTo(id));
            Assert.That(service.TryGetTypeId(domain, id, out var typeId), Is.True);
            Assert.That(typeId, Is.EqualTo(12));
        }
    }
}
