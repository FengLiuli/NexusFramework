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

        protected override void OnDeinit()
        {
            if (ExWorld is { IsCreated: true })
            {
                // 回收 SingletonGameplayTagMap 的 NativeContainer
                var q = ExWorld.EntityManager.CreateEntityQuery(
                    Unity.Entities.ComponentType.ReadOnly<ECS.SingletonGameplayTagMap>());
                var entities = q.ToEntityArray(Unity.Collections.Allocator.Temp);
                foreach (var e in entities)
                {
                    if (ExWorld.EntityManager.HasComponent<ECS.SingletonGameplayTagMap>(e))
                    {
                        var map = ExWorld.EntityManager.GetComponentData<ECS.SingletonGameplayTagMap>(e);
                        if (map.Map.IsCreated)
                        {
                            // 回收每个 ComGameplayTag 的子 NativeArray
                            var values = map.Map.GetValueArray(Unity.Collections.Allocator.Temp);
                            foreach (var v in values)
                            {
                                if (v.Parents.IsCreated) v.Parents.Dispose();
                                if (v.Children.IsCreated) v.Children.Dispose();
                            }
                            values.Dispose();
                            map.Map.Dispose();
                        }
                    }
                }
                entities.Dispose();
                q.Dispose();

                ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(ExWorld);
                ExWorld.Dispose();
                ExWorld = null;
                EntityManager = default;
            }
        }
    }
}
