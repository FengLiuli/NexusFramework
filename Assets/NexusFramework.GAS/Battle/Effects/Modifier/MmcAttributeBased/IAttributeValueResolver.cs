using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public interface IAttributeValueResolver
    {
        float Resolve(EntityManager em, Entity ascEntity, int attrSetCode, int attrCode);
    }
}
