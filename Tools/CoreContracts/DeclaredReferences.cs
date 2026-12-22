using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.DataCarrier;
using UnityEngine;
using static CoreContractProbe;

internal static class DeclaredReferences
{
    public struct Item : IIdRefDomain { public string Name => Items; }
    public struct Skill : IIdRefDomain { public string Name => Skills; }

    [Serializable]
    public sealed class Loadout : DataTrait
    {
        public int Level;
        public NumericData Health;
        public List<int> Runes;
        public IdRef<Item> Main, Other;
        public IdRef<Skill> Ability;
    }

    [Serializable]
    public sealed class Shortcut : DataTrait
    {
        public IdRef<Item> Target;
    }

    internal static void Run()
    {
        string save = null;
        int original = 0;
        WithHost((service, ids) =>
        {
            original = ids.Intern(Items, Key);
            var seed = new Loadout
            {
                Level = original, Health = new NumericData(100), Runes = new List<int> { 5 },
                Main = new IdRef<Item>(original), Other = new IdRef<Item>(original),
                Ability = new IdRef<Skill>(ids.Intern(Skills, Key))
            };
            int a = Spawn(service, seed), b = Spawn(service, seed);
            Check(service.AddTrait(a, typeof(Shortcut), new Shortcut { Target = seed.Main }.ToJson()), "shortcut");
            var health = new CarrierField(a, typeof(Loadout), nameof(Loadout.Health));
            Check(service.AddContribution(health, "probe:buff",
                new CarrierModifier(CarrierModifierOperation.BaseAdd, 20)), "typed buff");
            var copy = (Loadout)service.GetTrait<Loadout>(a).Clone();
            Check(copy.Health.BaseValue == 100 && copy.Health.CurrentValue == 120 &&
                  copy.Main.Id == original && copy.Other.Id == original, "typed copy");
            copy.Runes.Clear();
            copy.Main = default;
            save = service.SerializeCarrier(a);
            var live = service.GetTrait<Loadout>(a);
            var other = service.GetTrait<Loadout>(b);
            Check(live.Runes[0] == 5 && live.Main.Id == original && live.Other.Id == original &&
                  live.Health.CurrentValue == 120 && other.Health.CurrentValue == 100 &&
                  other.Runes[0] == 5 && seed.Runes.Count == 1, "typed isolation");
            Check(service.RemoveContribution(health, "probe:buff") &&
                  service.GetTrait<Loadout>(a).Health.CurrentValue == 100, "typed buff removed");
            var entry = Entry(JsonUtility.FromJson<CarrierSerializationData>(save));
            var body = JsonUtility.FromJson<Loadout>(entry.data);
            Check(entry.idRefs.Length == 3 && entry.idRefs.All(r => r.key == Key) &&
                  body.Main.Id == 0 && body.Other.Id == 0 && body.Ability.Id == 0 &&
                  body.Level == original, "typed stable save");
        });

        WithHost((service, ids) =>
        {
            Check(ids.Intern(Items, "probe:replacement") == original, "reuse");
            int item = ids.Intern(Items, Key), skill = ids.Intern(Skills, Key);
            Check(item > 0 && item != original && skill == original, "domain setup");
            int restored = service.DeserializeCarrier(save);
            var copy = service.GetTrait<Loadout>(restored);
            Check(copy.Main.Id == item && copy.Other.Id == item && copy.Ability.Id == skill &&
                  copy.Level == original && copy.Runes[0] == 5 && copy.Health.BaseValue == 100 &&
                  copy.Health.CurrentValue == 100 && service.GetTrait<Shortcut>(restored).Target.Id == item,
                  "typed remap and second trait");

            Loadout Alter(Action<TraitSerializationData> change)
            {
                var data = JsonUtility.FromJson<CarrierSerializationData>(save);
                var entry = Entry(data);
                var stale = JsonUtility.FromJson<Loadout>(entry.data);
                stale.Main = new IdRef<Item>(original);
                entry.data = stale.ToJson();
                change(entry);
                return service.GetTrait<Loadout>(service.DeserializeCarrier(JsonUtility.ToJson(data)));
            }

            var reordered = Alter(e => Array.Reverse(e.idRefs));
            Check(reordered.Main.Id == item && reordered.Ability.Id == skill, "field order");
            var crossed = Alter(e => e.idRefs.Single(r => r.field == nameof(Loadout.Main)).domain = Skills);
            Check(crossed.Main.Id == 0 && crossed.Other.Id == item && crossed.Ability.Id == skill, "wrong domain");
            var duplicate = Alter(e => e.idRefs.Single(r => r.field == nameof(Loadout.Other)).field = nameof(Loadout.Main));
            Check(duplicate.Main.Id == 0 && duplicate.Other.Id == 0 && duplicate.Ability.Id == skill, "duplicate");
            var absent = Alter(e => e.idRefs = null);
            Check(absent.Main.Id == 0 && absent.Other.Id == 0 && absent.Ability.Id == 0, "missing metadata");
            Debug.Log($"CORE_CONTRACT typed old={original} item={item} skill={skill} wrong-domain={crossed.Main.Id} " +
                      $"second={crossed.Other.Id} missing-metadata={absent.Main.Id} duplicate={duplicate.Main.Id}");
        });

        WithHost((service, ids) =>
        {
            Check(ids.Intern(Items, "probe:replacement") == original, "retired key reuse");
            int skill = ids.Intern(Skills, Key);
            int restored = service.DeserializeCarrier(save);
            var missing = service.GetTrait<Loadout>(restored);
            Check(missing.Main.Id == 0 && missing.Other.Id == 0 && missing.Ability.Id == skill &&
                  service.GetTrait<Shortcut>(restored).Target.Id == 0, "retired key with live namesake");
        });
    }

    private static TraitSerializationData Entry(CarrierSerializationData data) =>
        data.traits.Single(t => t.typeName == nameof(Loadout));
}
