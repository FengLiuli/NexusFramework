using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(SGInstantEffect))]
    [DisableAutoCreation]
    public partial struct SExecuteInstantEffectModifiers : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CEffectInstance>();
            state.RequireForUpdate<MCModifiers>();
            state.RequireForUpdate<CEffectInUsage>();
            state.RequireForUpdate<WipApplyEffect>();
        }


        public void OnUpdate(ref SystemState state)
        {
            // Instant Effect = 没有CDuration组件的Effect

            var ecb = new EntityCommandBuffer(Allocator.Temp);

            foreach (var (_,_, modifiers, inUsage, ge) in
                     SystemAPI.Query<
                         RefRO<CEffectInstance>,
                         RefRO<WipApplyEffect>,
                         MCModifiers,
                         RefRO<CEffectInUsage>
                     >().WithNone<CDuration>().WithEntityAccess())
            {
                var change = false;
                var usage = inUsage.ValueRO;
                foreach (var modifier in modifiers.Modifiers)
                    change |= AttributeHelper.ApplyInstantModifier(state.EntityManager, ge, usage.Source, usage.Target, modifier);

                if (change) ecb.AddComponent<CAttributeIsDirty>(usage.Target);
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
