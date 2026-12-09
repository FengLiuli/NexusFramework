using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGRemoveEffect))]
    [UpdateBefore(typeof(SRemoveEffectFromAscBuffList))]
    [DisableAutoCreation]
    public partial struct SRemoveGrantedAbilityOnRemove : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<WipRemoveEffect>();

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var timer = SystemAPI.TryGetSingleton<GlobalTimer>(out var current) ? current : default;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<WipRemoveEffect>(),
                ComponentType.ReadOnly<CEffectInstance>(), ComponentType.ReadOnly<MCGrantedAbilityRuntime>());
            using var effects = query.ToEntityArray(Allocator.Temp);
            foreach (var effect in effects)
                if (manager.Exists(effect)) CleanupAbilityHelper.ReleaseEffectGrants(manager, effect, timer);
        }
    }
}
