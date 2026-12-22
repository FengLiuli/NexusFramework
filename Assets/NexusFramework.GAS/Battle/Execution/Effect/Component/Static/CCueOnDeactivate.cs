using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public struct CCueOnDeactivate : IComponentData
    {
        public NativeArray<Entity> cues;
    }

    public sealed class ConfCueOnDeactivate : ConfCueBase
    {
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            var entities = CreateCueEntityArray(entityManager, ge);
            entityManager.AddComponent<CCueOnDeactivate>(ge);
            entityManager.SetComponentData(ge, new CCueOnDeactivate
            {
                cues = entities
            });
        }
    }
}