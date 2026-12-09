using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public struct GEAppliedEvent
    {
        public Entity Target;
        public Entity Source;
        public int EffectCode;
    }

    public struct GEActivatedEvent
    {
        public Entity Target;
        public int EffectCode;
    }

    public struct GERemovedEvent
    {
        public Entity Target;
        public int EffectCode;
    }

    public struct AttributeChangedEvent
    {
        public Entity Target;
        public int AttrSetCode;
        public int AttrCode;
        public float OldValue;
        public float NewValue;
    }

    public struct AttributeBaseChangedEvent
    {
        public Entity Target;
        public int AttrSetCode;
        public int AttrCode;
        public float OldValue;
        public float NewValue;
    }

    public struct AbilityActivatedEvent
    {
        public Entity Owner;
        public int AbilityCode;
    }

    public struct AbilityEndedEvent
    {
        public Entity Owner;
        public int AbilityCode;
    }

    public struct AbilityCancelledEvent
    {
        public Entity Owner;
        public int AbilityCode;
    }

    public struct EffectStackChangedEvent
    {
        public Entity EffectEntity;
        public int OldStackCount;
        public int NewStackCount;
    }
}
