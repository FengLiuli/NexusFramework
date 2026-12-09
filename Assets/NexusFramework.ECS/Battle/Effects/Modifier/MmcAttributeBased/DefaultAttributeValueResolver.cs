using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public class DefaultAttributeValueResolver : IAttributeValueResolver
    {
        // 属性型 MMC 读取计算基础值，而不是受持续效果修正的当前值。
        public float Resolve(EntityManager em, Entity ascEntity, int attrSetCode, int attrCode) =>
            AttributeHelper.TryRead(em, ascEntity, attrSetCode, attrCode, out var data) ? data.BaseValue : 0f;
    }
}
