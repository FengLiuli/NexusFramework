using System;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    internal static class GEConfigHelper
    {
        public static Entity CreateGameplayEffectEntity(EntityManager em, GameplayEffectComponentConfig[] configs)
        {
            var recipe = (GameplayEffectComponentConfig[])configs.Clone();
            var entity = CreateFromRecipe(em, recipe);
            em.AddComponentObject(entity, new EffectRecipe { Configs = recipe });
            return entity;
        }

        internal static Entity CreateFromPrototype(EntityManager em, Entity prototype)
        {
            if (!em.Exists(prototype) || !em.HasComponent<EffectRecipe>(prototype))
                throw new InvalidOperationException("The effect prototype does not own a construction recipe.");
            return CreateFromRecipe(em, em.GetComponentObject<EffectRecipe>(prototype).Configs);
        }

        private static Entity CreateFromRecipe(EntityManager em, GameplayEffectComponentConfig[] configs)
        {
            var entity = em.CreateEntity();
            foreach (var config in configs)
                config.LoadToGameplayEffectEntity(em, entity);
            return entity;
        }

        private sealed class EffectRecipe : IComponentData
        {
            public GameplayEffectComponentConfig[] Configs;
        }
    }
}
