using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial struct SEventForwarder : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            // 桥挂在转发器的系统实体上，归当前 World 所有。
            state.EntityManager.AddComponentObject(state.SystemHandle, new GASInternalBridge());
        }

        public void OnUpdate(ref SystemState state)
        {
            state.EntityManager.GetComponentObject<GASInternalBridge>(state.SystemHandle).Drain();
        }

        public void OnDestroy(ref SystemState state)
        {
            state.EntityManager.GetComponentObject<GASInternalBridge>(state.SystemHandle).Reset();
        }
    }
}
