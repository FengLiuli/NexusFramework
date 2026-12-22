using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public abstract class ConfCueBase : GameplayEffectComponentConfig
    {
        public GameplayCueConfig[] cues;

        public NativeArray<Entity> CreateCueEntityArray(EntityManager entityManager, Entity ge, IGASEntityResolver resolver = null)
        {
            bool HasTags(int[] tags) => tags != null && tags.Length > 0;

            resolver ??= AbilityLogicFactory.GetWorldContext(entityManager)?.TargetResolver;
            var entities = new Entity[cues.Length];
            int count = 0;
            foreach (var c in cues)
            {
                var logic = c.CreateCue(resolver);
                if (logic == null) continue;
                var i = count++;
                entities[i] = entityManager.CreateEntity();

                entityManager.AddComponent<ECCuePlayable>(entities[i]);
                entityManager.SetComponentEnabled<ECCuePlayable>(entities[i], false);

                entityManager.AddComponent<ECCuePlaying>(entities[i]);
                entityManager.SetComponentEnabled<ECCuePlaying>(entities[i], false);

                entityManager.AddComponent<ECKillCue>(entities[i]);
                entityManager.SetComponentEnabled<ECKillCue>(entities[i], false);

                entityManager.AddComponent<MCCue>(entities[i]);
                logic.BindWorld(entityManager);
                var instantCue = CueHelper.InitInstantCueFromEffect(
                    new MCCue(logic), entities[i], ge);
                entityManager.SetComponentData(entities[i], instantCue);

                if (HasTags(c.ImmunityAllTags) || HasTags(c.ImmunityAnyTags) || HasTags(c.ImmunityNoneTags))
                {
                    entityManager.AddComponent<CPlayImmunitedTags>(entities[i]);
                    entityManager.SetComponentData(entities[i], new CPlayImmunitedTags
                    {
                        requirement = new TagRequirementData
                        {
                            all = new NativeArray<int>(c.ImmunityAllTags ?? System.Array.Empty<int>(), Allocator.Persistent),
                            any = new NativeArray<int>(c.ImmunityAnyTags ?? System.Array.Empty<int>(), Allocator.Persistent),
                            none = new NativeArray<int>(c.ImmunityNoneTags ?? System.Array.Empty<int>(), Allocator.Persistent)
                        }
                    });
                }

                if (HasTags(c.RequiredAllTags) || HasTags(c.RequiredAnyTags) || HasTags(c.RequiredNoneTags))
                {
                    entityManager.AddComponent<CPlayRequiredTags>(entities[i]);
                    entityManager.SetComponentData(entities[i], new CPlayRequiredTags
                    {
                        requirement = new TagRequirementData
                        {
                            all = new NativeArray<int>(c.RequiredAllTags ?? System.Array.Empty<int>(), Allocator.Persistent),
                            any = new NativeArray<int>(c.RequiredAnyTags ?? System.Array.Empty<int>(), Allocator.Persistent),
                            none = new NativeArray<int>(c.RequiredNoneTags ?? System.Array.Empty<int>(), Allocator.Persistent)
                        }
                    });
                }
            }

            if (count != entities.Length) System.Array.Resize(ref entities, count);
            return new NativeArray<Entity>(entities, Allocator.Persistent);
        }

        public virtual void LoadToGameplayCueEntity(Entity cueEntity)
        {
        }
    }
}
