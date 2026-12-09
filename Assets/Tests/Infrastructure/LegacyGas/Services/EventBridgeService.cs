using NexusFramework;
using NexusFramework.GAS.ECS;

namespace NexusFramework.GAS.Services
{
    public class EventBridgeService : AbstractService
    {
        private GASInternalBridge _bridge;

        protected override void OnInit()
        {
            _bridge = Architecture.GetService<WorldService>().EventBridge;
            _bridge.OnEventEnqueued += Dispatch;
        }

        protected override void OnDeinit()
        {
            // 正常关闭时 WorldService 先销毁 World，必须用初始化时捕获的桥退订。
            if (_bridge == null) return;
            _bridge.OnEventEnqueued -= Dispatch;
            _bridge = null;
        }

        private void Dispatch(object evt)
        {
            switch (evt)
            {
                case GEAppliedEvent e:          this.SendEvent(e); break;
                case GEActivatedEvent e:        this.SendEvent(e); break;
                case GERemovedEvent e:          this.SendEvent(e); break;
                case AttributeChangedEvent e:   this.SendEvent(e); break;
                case AttributeBaseChangedEvent e: this.SendEvent(e); break;
                case AbilityActivatedEvent e:   this.SendEvent(e); break;
                case AbilityEndedEvent e:       this.SendEvent(e); break;
                case AbilityCancelledEvent e:   this.SendEvent(e); break;
                case EffectStackChangedEvent e: this.SendEvent(e); break;
            }
        }
    }
}
