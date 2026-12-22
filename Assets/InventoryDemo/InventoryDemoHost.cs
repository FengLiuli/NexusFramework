using System;
using System.Collections.Generic;
using inventorydemo;
using NexusFramework.Config;
using NexusFramework.DataCarrier;
using NexusFramework.GAS;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NexusFramework.GAS.Models;

namespace NexusFramework.Inventory.Demo
{
    public sealed class InventoryDemoHost : Architecture, IItemDefinitionProvider
    {
        public const string Layout = "core:layout.hand";
        public const string Table = "tbinventoryitem";
        private readonly IDataPackDataSource mSource;
        private readonly IItemDefinitionProvider mReplacement;
        private ConfigItemDefinitionProvider<InventoryRow> mDefinitions;
        public override string ArchitectureType => "InventoryDemo";
        public ITableReader<InventoryRow> Rows { get; private set; }
        public IInventoryService Inventory => GetService<IInventoryService>();
        public InventoryDemoHost(IDataPackDataSource source = null) => mSource = source ?? new ResourcesDataPackSource();

        // 保留表作为装备配方来源，允许替换库存读取的物品定义。
        public InventoryDemoHost(IDataPackDataSource source, IItemDefinitionProvider definitions) : this(source) =>
            mReplacement = definitions ?? throw new ArgumentNullException(nameof(definitions));

        protected override void RegisterComponents()
        {
            RegisterCoreDefaults();
            RegisterModel(new TableModel());
            RegisterService<IInventoryService>(new InventoryService(this, equipment: new Dictionary<string, string[]>
            {
                [Layout] = new[] { "core:slot.hand" }
            }));
        }

        public void Start()
        {
            Initialize();
            var model = GetModel<TableModel>();
            foreach (var pack in ConfigPackRegistration.RegisterAll(model, mSource))
            {
                var error = pack.Diagnostic ?? pack.Tables[0].Diagnostic;
                if (error != null) throw new InvalidOperationException($"Inventory pack: {error.Code}: {error.Message}");
            }
            if (!model.TryGetTable<InventoryRow>(Table, out var rows))
                throw new InvalidOperationException("Inventory table missing.");
            Rows = rows;
            mDefinitions = new ConfigItemDefinitionProvider<InventoryRow>(rows, row => new ItemDefinition(
                row.StackLimit, row.Category, row.Durability, row.UseEffect,
                string.IsNullOrEmpty(row.Slot) ? null : new[] { row.Slot }, row.NameKey, row.DescriptionKey,
                row.IconKey, row.Tags.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)));
        }

        public bool TryGet(string key, out ItemDefinition definition) =>
            (mReplacement ?? mDefinitions).TryGet(key, out definition);

        public void Bind(InventoryDemoBattle battle, int actor, Action<CarrierBatchResult> report)
        {
            if (mBound || report == null || !battle.TryGetAttribute(actor, InventoryDemoBattle.Stats, InventoryDemoBattle.Power, out _))
                throw new InvalidOperationException("Expected one live inventory owner and a result handler.");
            mBound = true;
            mActor = actor;
            mBattle = battle;
            RegisterEvent<EquipmentChanged>(change =>
            {
                if (Rows.TryGet(change.DefinitionKey, out var row) && row.EquipEffect == "core:effect.power")
                    report(battle.RequestApplyEffect(change.Equipped ? InventoryDemoBattle.Equip : InventoryDemoBattle.Unequip, actor));
            });
            RegisterEvent<ItemUsed>(used =>
            {
                if (used.Confirmed || used.EffectKey != "core:effect.heal") return;
                for (var i = 0; i < used.Quantity; i++) report(battle.RequestApplyEffect(InventoryDemoBattle.Heal, actor));
            });
        }
        private bool mBound;
        private InventoryDemoBattle mBattle;
        private int mActor;

        // 一次预留只对应一次战斗操作，避免多件请求部分成功。
        public CarrierBatchResult RequestUse(int item)
        {
            var inventory = Inventory;
            if (!mBound || !inventory.ReserveUse(item, out var ticket).Succeeded) return CarrierBatchResult.Rejected;
            CarrierBatchResult request;
            try
            {
                request = ticket.EffectKey == "core:effect.heal"
                    ? mBattle.RequestApplyEffect(InventoryDemoBattle.Heal, mActor) : CarrierBatchResult.Rejected;
            }
            catch
            {
                inventory.ResolveUse(ticket, false);
                throw;
            }
            if (request.State == CarrierBatchState.Queued)
            {
                if (!request.Receipt.TryRegisterCompletion(Complete)) Complete(request.Receipt);
            }
            else inventory.ResolveUse(ticket, request.State == CarrierBatchState.Executed && Accepted(request.Results));
            return request;

            void Complete(CarrierBatchReceipt receipt) => inventory.ResolveUse(ticket, receipt.Error == null && Accepted(receipt.Results));
            bool Accepted(IReadOnlyList<CarrierOperationResult> results) => results.Count == 1 &&
                results[0].Status == CarrierOperationStatus.Succeeded && results[0].CarrierId == mActor;
        }
    }

    public sealed class InventoryDemoBattle : GASArchitecture
    {
        public const int Owner = 1, Stats = 1, Health = 1, Power = 2;
        internal const int Heal = 1, Equip = 2, Unequip = 3;
        protected override float BattleFixedStep => 0.125f;
        private readonly float mHealing;

        public InventoryDemoBattle() : this(5) { }

        public InventoryDemoBattle(float healing)
        {
            if (!(healing > 0) || float.IsInfinity(healing)) throw new ArgumentOutOfRangeException(nameof(healing));
            mHealing = healing;
        }

        /// <summary>仅转发已经发布的变化。视图可以不绑定，不能据此扣除物品。</summary>
        public CueBinding<GASAttributeChangedEvent> AttributeCue { get; private set; }

        protected override void OnInit()
        {
            base.OnInit();
            AttributeCue = new CueBinding<GASAttributeChangedEvent>();
            RegisterEvent<GASAttributeChangedEvent>(AttributeCue.Present);
            var model = GetModel<ConfigModel>();
            model.RegisterAttrSetDef(Stats, new AttrSetDef
            {
                AttrSetCode = Stats, Attributes = new[]
                {
                    new AttrInitDef { Code = Health, InitValue = 40 },
                    new AttrInitDef { Code = Power, InitValue = 10 }
                }
            });
            model.RegisterAscConfig(Owner, new AscConfigData { Level = 1, AttrSetIds = new[] { Stats } });
            Register(Heal, Health, GEOperation.Add, mHealing);
            Register(Equip, Power, GEOperation.Add, 3);
            Register(Unequip, Power, GEOperation.Minus, 3);

            void Register(int id, int attribute, GEOperation operation, float value) =>
                model.RegisterEffect(id, new GameplayEffectComponentConfig[]
                {
                    new MCConfModifiers { modifierSettings = new[] { new ModifierSetting
                    {
                        AttrSetCode = Stats, AttrCode = attribute, Operation = operation, Magnitude = value,
                        MMC = new GAS.ECS.MMCConfig()
                    } } }
                });
        }

        protected override void OnShutdown()
        {
            AttributeCue?.Dispose();
            base.OnShutdown();
        }
    }
}
