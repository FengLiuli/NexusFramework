using Unity.Burst;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGDeactivateEffect))]
    [UpdateBefore(typeof(SDeactivateEnd))]
    [DisableAutoCreation]
    public partial struct SRemoveModifiers : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<WipDeactivateEffect>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<MCModifiers>();
            state.RequireForUpdate<CEffectInUsage>();
        }

        //[BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var ecb = new EntityCommandBuffer(Unity.Collections.Allocator.Temp);
            foreach (var (entity, _, inUsage, modifiersComp, ge) in
                     SystemAPI.Query<
                         RefRO<CEffectInstance>,
                         RefRO<WipDeactivateEffect>,
                         RefRO<CEffectInUsage>,
                         MCModifiers>().WithEntityAccess())
            {
                var modifiers = modifiersComp.Modifiers;
                var targetAsc = inUsage.ValueRO.Target;
                var isAttrDirty = false;
                foreach (var modifier in modifiers)
                {
                    modifier.MMC?.OnRemoveMmc();
                    isAttrDirty |= AttributeHelper.MarkDirty(state.EntityManager, targetAsc, modifier.AttrSetCode, modifier.AttrCode);
                }
                if (isAttrDirty) ecb.AddComponent<CAttributeIsDirty>(targetAsc);
            }
            
            ecb.Playback(state.EntityManager);
            ecb.Dispose();
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {

        }
    }
}
