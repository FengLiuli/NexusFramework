using NexusFramework;
using System;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;

namespace NexusFramework.GAS.Binding
{
    public class GASAttributeBindable : BindableProperty<float>
    {
        private readonly int _carrierId;
        private readonly int _attrSetCode;
        private readonly int _attrCode;
        private readonly float _defaultValue;
        private IUnRegister _eventRegistration;

        public GASAttributeBindable(int carrierId, int attrSetCode, int attrCode, float defaultValue = 0f)
            : base(defaultValue)
        {
            _carrierId = carrierId;
            _attrSetCode = attrSetCode;
            _attrCode = attrCode;
            _defaultValue = defaultValue;
        }

        /// <summary>切换到新宿主的已发布值；属性尚不可读时使用构造时的默认值。</summary>
        public void Bind(IArchitecture architecture)
        {
            if (architecture == null) throw new ArgumentNullException(nameof(architecture));
            Unbind();
            var battle = architecture.GetService<BattleRuntime>();
            var initial = battle != null && battle.TryGetAttribute(_carrierId, _attrSetCode, _attrCode, out var current)
                ? current : _defaultValue;
            // 先保存订阅，初值回调中调用 Unbind 或切换宿主也能正确退订。
            _eventRegistration = architecture.RegisterEvent<GASAttributeChangedEvent>(OnAttributeChanged);
            Value = initial;
        }

        public void Unbind()
        {
            _eventRegistration?.UnRegister();
            _eventRegistration = null;
        }

        private void OnAttributeChanged(GASAttributeChangedEvent e)
        {
            if (e.CarrierId.Equals(_carrierId) && e.AttrSetCode == _attrSetCode && e.AttrCode == _attrCode)
                Value = e.NewValue;
        }
    }
}