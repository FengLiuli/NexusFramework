using System;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    /// <summary>管理技能费用与冷却效果的原型配方及其独立实例。</summary>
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

        /// <summary>按配方生成实体；若组件加载失败则释放已安装的原生资源，避免留下孤立原型。</summary>
        private static Entity CreateFromRecipe(EntityManager em, GameplayEffectComponentConfig[] configs)
        {
            var entity = em.CreateEntity();
            try
            {
                foreach (var config in configs) config.LoadToGameplayEffectEntity(em, entity);
                return entity;
            }
            catch
            {
                SDestroyEffects.DisposePrototype(em, entity);
                throw;
            }
        }

        private sealed class EffectRecipe : IComponentData
        {
            public GameplayEffectComponentConfig[] Configs;
        }
    }
}
