using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public struct CEffectBasicInfo : IComponentData
    {
        /// <summary>
        /// 仅调试显示用，不建议作为运算逻辑的依据
        /// </summary>
        public FixedString32Bytes name; 
        
        // -------------------------------------以下是RUNTIME数据，不需要初始化---------------------------------------//

    }
    
    public sealed class ConfEffectBasicInfo:GameplayEffectComponentConfig
    {
        public string Name;

        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            entityManager.SetName(ge, $"GE_{Name}_V{ge.Version}_{ge.Index}");
            entityManager.AddComponent<CEffectBasicInfo>(ge);
            entityManager.SetComponentData(ge, new CEffectBasicInfo
            {
                name = Name
            });
        }
    }
}