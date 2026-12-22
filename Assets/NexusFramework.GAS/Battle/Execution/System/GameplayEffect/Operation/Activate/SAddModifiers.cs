using Unity.Burst;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGActivateEffect))]
    [UpdateBefore(typeof(SActivateEnd))]
    [DisableAutoCreation]
    public partial struct SAddModifiers : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<WipActivateEffect>();
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<MCModifiers>();
            state.RequireForUpdate<CEffectInUsage>();
        }

        // [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var ecb = new EntityCommandBuffer(Unity.Collections.Allocator.Temp);

            foreach (var (_, _, modifiersComp, inUsage, ge) in
                     SystemAPI.Query<
                         RefRO<CEffectInstance>,
                         RefRO<WipActivateEffect>,
                         MCModifiers,
                         RefRO<CEffectInUsage>>().WithEntityAccess())
            {
                // 标记相关属性为Dirty
                var modifiers = modifiersComp.Modifiers;
                var targetAsc = inUsage.ValueRO.Target;
                var isAttrDirty = false;
                foreach (var modifier in modifiers)
                {
                    modifier.MMC?.OnAddMmc(ge, state.EntityManager, modifier.AttrSetCode, modifier.AttrCode);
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
