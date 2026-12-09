namespace NexusFramework.GAS.Queries
{
    public class QueryAttributeValue : AbstractQuery<float>
    {
        public int Target;
        public int AttrSetCode;
        public int AttrCode;

        protected override float OnDo() =>
            ((GASArchitecture)Architecture).TryGetAttribute(Target, AttrSetCode, AttrCode, out var value) ? value : 0f;
    }
}
