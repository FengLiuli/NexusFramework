using System.Collections.Generic;
using System.Diagnostics;
using Luban.SimpleJSON;
using NexusFramework.Config;
using NexusFramework.DataCarrier;
using NexusFramework.Inventory.Demo;
using NUnit.Framework;
using static NexusFramework.Inventory.Demo.InventoryDemoBattle;

namespace NexusFramework.Inventory.Tests
{
    public sealed class InventoryDemoTests
    {
        private const string Potion = "core:item.potion", Acme = "com.acme:item.potion", Ring = "core:item.ring";

        [Test]
        public void ResourcesOverrideAndRetirementReachInventory()
        {
            using var host = new InventoryDemoHost();
            host.Start();
            Assert.That(host.TryGet(Potion, out var potion), Is.True);
            Assert.That(potion.MaxStack, Is.EqualTo(6));
            Assert.That(host.TryGet(Acme, out var acme), Is.True);
            Assert.That(acme.MaxStack, Is.EqualTo(9));
            Assert.That(acme.NameKey, Is.EqualTo(Acme + ".name"));
            Assert.That(acme.Tags, Is.EquivalentTo(new[] { "core:tag.common" }));
            var inventory = host.Inventory;
            int bag = Ok(inventory.CreateContainer(ContainerMode.Unordered, 2));
            Assert.That(host.Rows.IsVoid("core:item.retired"), Is.True);
            Assert.That(inventory.Add(bag, "core:item.retired", 1).Succeeded, Is.False);
            Ok(inventory.Add(bag, Potion, 6));
            Ok(inventory.Add(bag, Acme, 9));
            Assert.That(inventory.GetItems(bag), Has.Count.EqualTo(2));
        }

        [Test]
        public void EquipmentAndUseDrivePublishedAttributesAndRestore()
        {
            string saved;
            using (var session = new Session())
            {
                var inv = session.Host.Inventory;
                int bag = Ok(inv.CreateContainer(ContainerMode.Unordered, 3));
                int hand = Ok(inv.CreateContainer(ContainerMode.FixedSlots, 1, InventoryDemoHost.Layout));
                int ring = Ok(inv.Add(bag, Ring, 1));
                int potion = Ok(inv.Add(bag, Potion, 2));
                int other = Ok(inv.Add(bag, Acme, 1));
                Assert.That(inv.Move(other, hand, 0).Error, Is.EqualTo(InventoryError.RuleRejected));
                Assert.That(inv.Use(ring).Error, Is.EqualTo(InventoryError.NotUsable));
                Assert.That(inv.Use(potion, 3).Succeeded, Is.False);
                session.Check(0, 10, 40);
                Ok(inv.Move(ring, hand, 0));
                session.Check(1, 13, 40);
                Ok(inv.Serialize(hand, out saved));
                Ok(inv.Use(potion, 2));
                Ok(inv.Use(other));
                session.Check(3, 13, 55);
                Assert.That(inv.GetItems(bag), Is.Empty);
                Ok(inv.Move(ring, bag));
                session.Check(1, 10, 55);
            }
            using var reload = new Session();
            var restored = reload.Host.Inventory;
            Ok(restored.Deserialize(saved, out var snapshot));
            int slot = Ok(restored.Restore(snapshot));
            Assert.That(restored.TryGetItem(restored.GetSlotItem(slot, 0), out var item), Is.True);
            Assert.That((item.DefinitionKey, item.Durability), Is.EqualTo((Ring, (int?)100)));
            reload.Check(1, 13, 40);
            Ok(restored.DestroyContainer(slot, true));
            reload.Check(1, 10, 40);
        }

        [Test]
        public void DestroyedOwnerReportsFailureAfterCommittedUse()
        {
            using var session = new Session();
            var inv = session.Host.Inventory;
            int bag = Ok(inv.CreateContainer(ContainerMode.Unordered, 1));
            int item = Ok(inv.Add(bag, Potion, 1));
            session.DestroyOwner();
            Ok(inv.Use(item));
            session.CheckFailedRequest();
            Assert.That(inv.TryGetItem(item, out _), Is.False);
        }

        [Test]
        public void ReservedUseWaitsForSuccessAndDoesNotRepeatHealing()
        {
            using var session = new Session();
            var inv = session.Host.Inventory;
            int bag = Ok(inv.CreateContainer(ContainerMode.Unordered, 1));
            int item = Ok(inv.Add(bag, Potion, 2));
            var used = new List<ItemUsed>();
            session.Host.RegisterEvent<ItemUsed>(used.Add);
            var request = session.Host.RequestUse(item);
            Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
            Assert.That(session.Host.RequestUse(item).State, Is.EqualTo(CarrierBatchState.Rejected));
            Assert.That(inv.TryGetItem(item, out var before) && before.Count == 2, Is.True);
            Assert.That(used, Is.Empty);
            session.Check(0, 10, 45);
            Assert.That(request.Receipt.Results[0].Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
            Assert.That(inv.TryGetItem(item, out var after) && after.Count == 1, Is.True);
            Assert.That(used.Count == 1 && used[0].Confirmed, Is.True);
            session.Check(0, 10, 45);
            Ok(inv.Use(item));
            session.Check(1, 10, 50);
            Assert.That(used.Count == 2 && !used[1].Confirmed, Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CancelledOrInvalidOwnerPreservesReservedItem(bool cancel)
        {
            using var session = new Session();
            var inv = session.Host.Inventory;
            int bag = Ok(inv.CreateContainer(ContainerMode.Unordered, 1));
            int item = Ok(inv.Add(bag, Potion, 1));
            var used = new List<ItemUsed>();
            session.Host.RegisterEvent<ItemUsed>(used.Add);
            if (!cancel) session.DestroyOwner();
            var request = session.Host.RequestUse(item);
            session.Fail(request, cancel);
            Assert.That(used, Is.Empty);
            Assert.That(inv.TryGetItem(item, out var current) && current.Count == 1, Is.True);
            Ok(inv.Remove(item, 1));
        }

        private sealed class Session : System.IDisposable
        {
            internal readonly InventoryDemoHost Host = new();
            private readonly InventoryDemoBattle mBattle = new();
            private readonly List<CarrierBatchResult> mRequests = new();
            private readonly int mActor;

            internal Session()
            {
                mBattle.Initialize();
                Assert.That(mBattle.GetService<ICarrierService>().RegisterType("InventoryOwner"), Is.Positive);
                Assert.That(mBattle.TryBeginFrame(), Is.True);
                var receipt = mBattle.RequestCreateGASCarrier("InventoryOwner", Owner).Receipt;
                mBattle.EndFrame(0);
                Assert.That(mBattle.TryBeginFrame(), Is.True);
                mActor = receipt.Results[0].CarrierId;
                Host.Start();
                Host.Bind(mBattle, mActor, mRequests.Add);
            }

            internal void DestroyOwner()
            {
                var receipt = mBattle.RequestDestroyGASCarrier(mActor).Receipt;
                mBattle.EndFrame(0.125f);
                Assert.That(mBattle.TryBeginFrame(), Is.True);
                Assert.That(receipt.Results[0].Status, Is.EqualTo(CarrierOperationStatus.Succeeded));
                Assert.That(mBattle.TryGetAttribute(mActor, Stats, Health, out _), Is.False);
            }

            internal void Fail(CarrierBatchResult request, bool cancel)
            {
                if (!cancel && request.State == CarrierBatchState.Rejected) return;
                Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
                if (cancel) mBattle.Dispose();
                else
                {
                    mBattle.EndFrame(0.125f);
                    Assert.That(mBattle.TryBeginFrame(), Is.True);
                }
                Assert.That(request.Receipt.IsCompleted, Is.True);
                Assert.That(request.Receipt.Results[0].Status, Is.EqualTo(cancel
                    ? CarrierOperationStatus.Cancelled : CarrierOperationStatus.ValidationFailed));
            }

            internal void CheckFailedRequest()
            {
                Assert.That(mRequests, Has.Count.EqualTo(1));
                var request = mRequests[0];
                if (request.State == CarrierBatchState.Rejected) return;
                Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
                mBattle.EndFrame(0.125f);
                Assert.That(mBattle.TryBeginFrame(), Is.True);
                Assert.That(request.Receipt.IsCompleted, Is.True);
                Assert.That(request.Receipt.Results[0].Status, Is.EqualTo(CarrierOperationStatus.ValidationFailed));
            }

            internal void Check(int count, float power, float health)
            {
                Assert.That(mRequests, Has.Count.EqualTo(count));
                mBattle.EndFrame(0.125f);
                Assert.That(mBattle.TryBeginFrame(), Is.True);
                foreach (var request in mRequests)
                {
                    Assert.That(request.State, Is.EqualTo(CarrierBatchState.Queued));
                    Assert.That(request.Receipt.IsCompleted, Is.True);
                    Assert.That(request.Receipt.Results, Is.Not.Empty);
                    foreach (var result in request.Receipt.Results)
                        Assert.That((result.Status, result.CarrierId), Is.EqualTo((CarrierOperationStatus.Succeeded, mActor)));
                }
                mRequests.Clear();
                Assert.That(mBattle.TryGetAttribute(mActor, Stats, Power, out var p), Is.True);
                Assert.That(mBattle.TryGetAttribute(mActor, Stats, Health, out var h), Is.True);
                Assert.That((p, h), Is.EqualTo((power, health)));
            }

            public void Dispose() { Host.Dispose(); mBattle.Dispose(); }
        }

        [Test]
        public void TenThousandGeneratedDefinitions()
        {
            var core = new DataPackId("core");
            var source = new MemoryDataPackSource();
            var template = new ResourcesDataPackSource().Load(core, InventoryDemoHost.Table)[0].ToString();
            var rows = new JSONArray();
            var keys = new string[10000];
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i] = "core:item.sample." + i;
                rows.Add(JSON.Parse(template.Replace(Potion, keys[i])));
            }
            source.SetTable(core, InventoryDemoHost.Table, rows);
            source.SetTable(new DataPackId("com.acme"), InventoryDemoHost.Table, new JSONArray());
            using var host = new InventoryDemoHost(source);
            var timer = Stopwatch.StartNew();
            host.Start();
            timer.Stop();
            var load = timer.Elapsed.TotalMilliseconds;
            Assert.That(host.Rows.Count, Is.EqualTo(keys.Length));
            int hits = 0;
            timer.Restart();
            foreach (var key in keys)
                if (host.Rows.TryGet(key, out var row) && row.ID == key && row.StackLimit == 5) hits++;
            timer.Stop();
            Assert.That(hits, Is.EqualTo(keys.Length));
            UnityEngine.Debug.Log($"R007 definitions={hits} loadMs={load:F4} lookupMs={timer.Elapsed.TotalMilliseconds:F4}");
            int bag = Ok(host.Inventory.CreateContainer(ContainerMode.Unordered, 1));
            Ok(host.Inventory.Add(bag, keys[9999], 5));
        }

        private static int Ok(InventoryResult result)
        {
            Assert.That(result.Error, Is.EqualTo(InventoryError.None));
            return result.Handle;
        }
    }
}
