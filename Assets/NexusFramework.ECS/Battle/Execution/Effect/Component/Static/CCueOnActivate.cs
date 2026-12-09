using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public struct CCueOnActivate : IComponentData
    {
        public NativeArray<Entity> cues;
    }

    public sealed class ConfCueOnActivate : ConfCueBase
    {
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            var entities = CreateCueEntityArray(entityManager, ge);
            entityManager.AddComponent<CCueOnActivate>(ge);
            entityManager.SetComponentData(ge, new CCueOnActivate
            {
                cues = entities
            });
        }
    }
}