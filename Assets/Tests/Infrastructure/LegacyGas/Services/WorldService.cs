using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using NexusFramework;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;

namespace NexusFramework.GAS.Services
{
    public class WorldService : AbstractService, IAbilityWorldService
    {
        public World ExWorld { get; private set; }
        public EntityManager EntityManager { get; private set; }
        public GASInternalBridge EventBridge => IsInitialized ? GASInternalBridge.GetFor(EntityManager) : null;

        private bool _running;

        protected override void OnInit()
        {
            ExWorld = new World("GAS_World");
            EntityManager = ExWorld.EntityManager;
            AbilityLogicFactory.BindWorld(EntityManager, Architecture,
                Architecture.GetModel<ConfigModel>(), Architecture.GetModel<GASEntityMapModel>());
            CreateSystems();
            ScriptBehaviourUpdateOrder.AppendWorldToCurrentPlayerLoop(ExWorld);
        }

        public void Run()
        {
            _running = true;
        }

        public void Stop()
        {
            _running = false;
        }

        public bool IsRunning => _running;
        public bool IsInitialized => ExWorld != null && ExWorld.IsCreated;

        internal void SetupGASEntity(Entity entity)
        {
            EntityManager.AddBuffer<BEAttrSet>(entity);
            EntityManager.AddBuffer<BGameplayEffect>(entity);
            EntityManager.AddBuffer<BAbility>(entity);
            EntityManager.AddBuffer<BFixedTag>(entity);
            EntityManager.AddBuffer<BTemporaryTag>(entity);
            EntityManager.AddComponent<CAscBasicData>(entity);
        }

        private void CreateSystems()
        {
            BattleSystemSchedule.Install(ExWorld, Time.fixedDeltaTime);
        }

        internal static void ReleaseTagMaps(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<SingletonGameplayTagMap>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var map = manager.GetComponentData<SingletonGameplayTagMap>(entity).Map;
                if (map.IsCreated)
                {
                    using var values = map.GetValueArray(Allocator.Temp);
                    foreach (var tag in values)
                    {
                        if (tag.Parents.IsCreated) tag.Parents.Dispose();
                        if (tag.Children.IsCreated) tag.Children.Dispose();
                    }
                    map.Dispose();
                }
                manager.DestroyEntity(entity);
            }
        }

        protected override void OnDeinit()
        {
            if (ExWorld is not { IsCreated: true }) return;
            try
            {
                // 旧测试宿主的根没有 CarrierRoot。复用显式销毁路径，回收属性和未处理的效果请求。
                using var timers = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<GlobalTimer>());
                timers.TryGetSingleton<GlobalTimer>(out var timer);
                using var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<BEAttrSet>());
                using var roots = query.ToEntityArray(Allocator.Temp);
                foreach (var root in roots) SDestroyEffects.ReclaimCarrier(EntityManager, root, timer);
            }
            finally
            {
                try { ReleaseTagMaps(EntityManager); }
                finally
                {
                    ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(ExWorld);
                    ExWorld.Dispose();
                    ExWorld = null;
                    EntityManager = default;
                }
            }
        }
    }
}
