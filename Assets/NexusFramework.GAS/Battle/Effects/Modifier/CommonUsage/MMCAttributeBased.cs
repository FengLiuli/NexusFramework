using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public sealed class MMCAttributeBased : ModMagnitudeCalculationBase<AttributeBasedMmcParam>
    {
        private static readonly IAttributeValueResolver Resolver = new DefaultAttributeValueResolver();
        private bool _snapshotCaptured;
        private float _snapshotValue;

        public override float CalculateMagnitude(MmcContext mmcContext, float magnitude)
        {
            float attrValue;
            if (Parameter.CaptureType == AttributeCaptureType.SnapShot)
            {
                if (!_snapshotCaptured)
                {
                    _snapshotValue = ResolveAttributeValue(mmcContext);
                    _snapshotCaptured = true;
                }
                attrValue = _snapshotValue;
            }
            else
            {
                attrValue = ResolveAttributeValue(mmcContext);
            }

            return attrValue * Parameter.K + Parameter.B;
        }

        protected override void OnAdded(MmcContext mmcContext, int targetAttrSetCode, int targetAttrCode)
        {
        }

        protected override void OnRemoved()
        {
        }

        private float ResolveAttributeValue(MmcContext mmcContext)
        {
            var entity = Parameter.FromType == AttributeFromType.Source
                ? mmcContext.Source
                : mmcContext.Target;

            if (entity == Entity.Null) return 0f;

            return Resolver.Resolve(mmcContext.EntityManager, entity, Parameter.AttrSetCode, Parameter.AttrCode);
        }
    }
}
