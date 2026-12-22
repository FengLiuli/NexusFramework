using System;
using System.Collections.Generic;
using NexusFramework;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using UnityEngine;

public static class CoreContractProbe
{
    internal const string Items = "probe.items";
    internal const string Skills = "probe.skills";
    internal const string Key = "probe:shared";

    private sealed class Host : Architecture
    {
        public override string ArchitectureType => "CoreContracts";
        protected override void RegisterComponents() => RegisterCoreDefaults();
        protected override void OnInit() { }
    }

    internal static void WithHost(Action<BaseCarrierService, IIDService> test)
    {
        var host = new Host();
        host.Initialize();
        try { test((BaseCarrierService)host.GetService<ICarrierService>(), host.GetService<IIDService>()); }
        finally { host.Shutdown(); }
    }

    internal static void Check(bool result, string condition)
    {
        if (!result) throw new InvalidOperationException("CORE_CONTRACT_FAIL " + condition);
    }

    [Serializable]
    public sealed class Legacy : DataTrait, IIdRefTrait
    {
        public int Level;
        public List<int> Runes;
        public NumericData Health;
        public int First, Second;

        public void CaptureIdRefs(List<IdRef> refs)
        {
            refs.Add(new IdRef { Domain = Items, Id = First });
            refs.Add(new IdRef { Domain = Items, Id = Second });
            First = Second = 0;
        }

        public void ApplyIdRefs(IReadOnlyList<IdRef> refs)
        {
            First = refs[0].Id;
            Second = refs[1].Id;
        }
    }

    internal static int Spawn(BaseCarrierService service, IDataTrait seed)
    {
        int id = service.CreateCarrier("probe:unit");
        Check(id > 0 && service.AddTrait(id, seed.GetType(), seed.ToJson()), "attach");
        return id;
    }

    private static void CheckLegacy()
    {
        string save = null;
        int original = 0;
        WithHost((service, ids) =>
        {
            original = ids.Intern(Items, Key);
            Check(original > 0, "source key");
            var seed = new Legacy
            {
                Level = original, Runes = new List<int> { 5 }, Health = new NumericData(100),
                First = original, Second = original
            };
            int a = Spawn(service, seed), b = Spawn(service, seed);
            var health = new CarrierField(a, typeof(Legacy), nameof(Legacy.Health));
            Check(service.AddContribution(health, "probe:buff",
                new CarrierModifier(CarrierModifierOperation.BaseAdd, 20)), "add buff");
            var copy = service.GetTrait<Legacy>(a);
            Check(copy.Health.BaseValue == 100 && copy.Health.CurrentValue == 120, "numeric pair");
            copy.Runes.Clear();
            copy.First = 0;
            save = service.SerializeCarrier(a);
            var live = service.GetTrait<Legacy>(a);
            var other = service.GetTrait<Legacy>(b);
            Check(live.Runes.Count == 1 && live.First == original && live.Second == original &&
                  other.Runes.Count == 1 && other.Health.CurrentValue == 100 && seed.Runes.Count == 1,
                  "isolated list and reference");
            Check(service.RemoveContribution(health, "probe:buff") &&
                  service.GetTrait<Legacy>(a).Health.CurrentValue == 100, "remove buff");
            var saved = JsonUtility.FromJson<CarrierSerializationData>(save).traits[0];
            var body = JsonUtility.FromJson<Legacy>(saved.data);
            Check(saved.idRefs.Length == 2 && saved.idRefs[0].key == Key && saved.idRefs[1].key == Key &&
                  body.First == 0 && body.Second == 0 && body.Level == original, "stable identities only");
        });
        WithHost((service, ids) =>
        {
            Check(ids.Intern(Items, "probe:other") == original, "reused number");
            int newId = ids.Intern(Items, Key);
            int wrongId = ids.Intern(Skills, Key);
            Check(newId > 0 && newId != original && wrongId == original, "distinct domains");
            var restored = service.GetTrait<Legacy>(service.DeserializeCarrier(save));
            Check(restored.First == newId && restored.Second == newId && restored.Level == original &&
                  restored.Health.CurrentValue == 100 && restored.Runes[0] == 5, "legacy restore");
            // The old callback owns domain validation. Demonstrate the result of blindly trusting positions.
            var switched = JsonUtility.FromJson<CarrierSerializationData>(save);
            switched.traits[0].idRefs[0].domain = Skills;
            var crossed = service.GetTrait<Legacy>(service.DeserializeCarrier(JsonUtility.ToJson(switched)));
            Debug.Log($"CORE_CONTRACT legacy old={original} new={newId} wrong-domain={crossed.First} second={crossed.Second}");
        });
        WithHost((service, ids) =>
        {
            Check(ids.Intern(Items, "probe:other") == original, "retired key");
            var missing = service.GetTrait<Legacy>(service.DeserializeCarrier(save));
            Check(missing.First == 0 && missing.Second == 0, "missing key");
        });
    }

    public static void Run()
    {
        CheckLegacy();
        DeclaredReferences.Run();
        ServiceReplacement.Run();
        CueContracts.Run();
        Debug.Log("CORE_CONTRACT_PASS");
    }
}
