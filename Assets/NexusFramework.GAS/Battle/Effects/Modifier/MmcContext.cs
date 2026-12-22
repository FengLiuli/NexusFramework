using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public sealed class MmcContext
    {
        public Entity Source;
        public Entity Target;
        public Entity EffectEntity;
        internal EntityManager EntityManager;
    }
}
