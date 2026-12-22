using inventorydemo;
using NexusFramework.Config;
using NUnit.Framework;
#if NF_INVENTORY
using NexusFramework.Inventory;
#endif

namespace NexusFramework.Potion.Tests
{
    // Compiled with the actual InventoryDemo generated registration and resource packs.
    public sealed class BookTests
    {
        private const string Item = "core:item.potion";
        private const string Table = "tbinventoryitem";

        private sealed class Host : Architecture
        {
            public override string ArchitectureType => "PotionBook";
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterModel(new TableModel());
            }
        }

        [Test]
        public void BaseAndPatchedBookRemainIndependent()
        {
            using var baseline = new Host();
            using var merged = new Host();
            baseline.Initialize();
            merged.Initialize();
            var source = new ResourcesDataPackSource();
            var model = baseline.GetModel<TableModel>();
            var other = merged.GetModel<TableModel>();
            var pack = ConfigPackRegistration.Register(model, source);
            Assert.IsNull(pack.Diagnostic);
            Assert.IsNull(pack.Tables[0].Diagnostic);
            foreach (var result in ConfigPackRegistration.RegisterAll(other, source))
            {
                Assert.IsNull(result.Diagnostic);
                Assert.IsNull(result.Tables[0].Diagnostic);
            }
            Assert.IsTrue(model.TryGetTable<InventoryRow>(Table, out var plain));
            Assert.IsTrue(other.TryGetTable<InventoryRow>(Table, out var rows));
            Assert.IsTrue(plain.TryGet(Item, out var a));
            Assert.IsTrue(rows.TryGet(Item, out var b));
            Assert.AreEqual(5, a.StackLimit);
            Assert.AreEqual(6, b.StackLimit);
            Assert.AreEqual("core:effect.heal", b.UseEffect);
            Assert.AreEqual(Item + ".name", b.NameKey);
            Assert.AreEqual(a.IconKey, b.IconKey);
            baseline.Shutdown();
            Assert.AreEqual(0, plain.Count);
            Assert.IsTrue(rows.Contains(Item));
#if NF_INVENTORY
            var provider = new ConfigItemDefinitionProvider<InventoryRow>(rows,
                row => new ItemDefinition(row.StackLimit, row.Category, useEffect: row.UseEffect));
            using var owner = new Owner(provider);
            owner.Initialize();
            var inventory = owner.GetService<IInventoryService>();
            var first = inventory.CreateContainer(ContainerMode.Unordered, 1);
            var second = inventory.CreateContainer(ContainerMode.Unordered, 1);
            Assert.IsTrue(first.Succeeded && second.Succeeded);
            var item = inventory.Add(first.Handle, Item, 2);
            var copy = inventory.Add(second.Handle, Item, 2);
            Assert.IsTrue(item.Succeeded && copy.Succeeded);
            Assert.AreNotEqual(item.Handle, copy.Handle);
            Assert.IsTrue(inventory.Use(item.Handle).Succeeded);
            Assert.IsTrue(inventory.TryGetItem(item.Handle, out var used) && used.Count == 1);
            Assert.IsTrue(inventory.TryGetItem(copy.Handle, out var untouched) && untouched.Count == 2);
            Assert.AreEqual(6, b.StackLimit);
            UnityEngine.Debug.Log("NF_POTION inventory use=1 copy=2 limit=6");
#else
            UnityEngine.Debug.Log("NF_POTION book core=5 com.acme=6 effect=core:effect.heal");
#endif
        }

#if NF_INVENTORY
        private sealed class Owner : Architecture
        {
            private readonly IItemDefinitionProvider _provider;
            public Owner(IItemDefinitionProvider provider) => _provider = provider;
            public override string ArchitectureType => "PotionInventory";
            protected override void RegisterComponents()
            {
                RegisterCoreDefaults();
                RegisterService<IInventoryService>(new InventoryService(_provider));
            }
        }
#endif
    }
}
