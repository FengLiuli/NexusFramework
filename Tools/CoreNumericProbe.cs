using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NexusFramework;
using NexusFramework.DataCarrier;
using Op = NexusFramework.DataCarrier.CarrierModifierOperation;

public static class CoreNumericProbe
{
    private sealed class Host : Architecture
    {
        public override string ArchitectureType => "NumericProbe";
        protected override void RegisterComponents() => RegisterCoreDefaults();
        protected override void OnInit() { }
    }

    [Serializable]
    public sealed class Stats : DataTrait
    {
        public NumericData Power = new(100);
        [NumericRange(0, 100)] public NumericData Energy = new(90);
        public int Level = 1;
        public List<int> Items = new() { 3 };
    }

    [Serializable] public sealed class Single : DataTrait { public NumericData Power = new(100); }
    [Serializable] public sealed class Wide : DataTrait
    {
        public NumericData Power = new(100);
        public NumericData B, C, D, E, F, G, H;
    }

    private static readonly CarrierModifier[] Increment = { new(Op.BaseAdd, 1) };
    private static readonly CarrierModifier Scale = new(Op.BaseAdd, .5);
    private const string Source = "probe:boost";

    private static void Require(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException(step);
    }

    private static CarrierField Create(BaseCarrierService service, Type type)
    {
        var id = service.CreateCarrier("probe:unit");
        Require(id > 0 && service.AddTrait(id, type), "Create");
        return new CarrierField(id, type, "Power");
    }

    private static void Check(BaseCarrierService service, CarrierField field, double basis, double current)
    {
        Require(service.TryGetNumeric(field, out var value) && value.BaseValue == basis && value.CurrentValue == current,
            "Unexpected numeric pair");
        Require(service.TryGetValue(field.Target.CarrierId, field.TraitType, field.Key, out var read) && read == current,
            "Unexpected default read");
    }

    private static void WithHost(Action<BaseCarrierService> run)
    {
        var host = new Host();
        host.Initialize();
        try { run((BaseCarrierService)host.GetService<ICarrierService>()); }
        finally { host.Shutdown(); }
    }

    private static void Verify(BaseCarrierService service)
    {
        var a = Create(service, typeof(Stats));
        var id = a.Target.CarrierId;
        var other = Create(service, typeof(Stats));
        Require(service.AddContribution(a, Source, new CarrierModifier(Op.BaseAdd, 20)), "Equip");
        Check(service, a, 100, 120);
        var copy = service.GetTrait<Stats>(id);
        copy.Items.Clear();
        var clone = (Stats)copy.Clone();
        Require(clone.Power.BaseValue == 100 && clone.Power.CurrentValue == 120 &&
            service.GetTrait<Stats>(id).Items.Count == 1, "Detached copy");
        Require(!service.ModifyValue(id, typeof(Stats), "Level", Increment), "Ordinary field");
        Require(service.ModifyValue(id, typeof(Stats), "Power", new[] { new CarrierModifier(Op.BaseAdd, 10) }), "Upgrade");
        var restored = new CarrierField(service.DeserializeCarrier(service.SerializeCarrier(id)), typeof(Stats), "Power");
        Check(service, restored, 110, 110);
        Require(service.AddContribution(restored, Source, new CarrierModifier(Op.BaseAdd, 20)), "Restore");
        Check(service, restored, 110, 130);
        Require(service.RemoveContribution(restored, Source), "Remove restored source");
        Check(service, restored, 110, 110);
        Require(service.Recalculate(a), "Recalculate");
        Check(service, a, 110, 130);
        Require(service.SetContributionActive(a, Source, false), "Disable");
        Check(service, a, 110, 110);
        Require(service.SetContributionActive(a, Source, true), "Enable");
        Check(service, a, 110, 130);
        Require(service.RemoveContribution(a, Source), "Unequip");
        Check(service, a, 110, 110);
        Check(service, other, 100, 100);
        Require(service.ModifyValue(id, typeof(Stats), "Energy", new[] { new CarrierModifier(Op.BaseAdd, 20),
            new CarrierModifier(Op.BaseSubtract, 10) }), "Clamp");
        Check(service, new CarrierField(id, typeof(Stats), "Energy"), 100, 100);
        foreach (NumericRefresh policy in Enum.GetValues(typeof(NumericRefresh)))
        {
            var input = Create(service, typeof(Stats));
            var target = Create(service, typeof(Stats));
            var increase = new[] { new CarrierModifier(Op.BaseAdd, 100) };
            Require(service.ModifyValue(target.Target.CarrierId, typeof(Stats), "Power", increase), "Target");
            Require(service.AddContribution(target, Source, Scale, new NumericInput(input, NumericValueKind.Base, policy)), "Link");
            Check(service, target, 200, 250);
            Require(!service.AddContribution(input, Source, Scale, new NumericInput(target, NumericValueKind.Current, policy)), "Cycle accepted");
            Require(service.ModifyValue(input.Target.CarrierId, typeof(Stats), "Power", increase), "Raise");
            Check(service, target, 200, policy == NumericRefresh.Automatic ? 300 : 250);
            Require(service.Recalculate(target), "Refresh");
            Check(service, target, 200, policy == NumericRefresh.Capture ? 250 : 300);
            Require(service.DestroyCarrier(input.Target.CarrierId), "Destroy input");
            Check(service, target, 200, 200);
            var replacement = Create(service, typeof(Stats));
            Require(replacement.Target.CarrierId == input.Target.CarrierId, "Missing ID reuse");
            Require(service.ModifyValue(replacement.Target.CarrierId, typeof(Stats), "Power", increase), "Replacement");
            Check(service, target, 200, 200);
        }
    }

    private static void VerifyTopology(BaseCarrierService service)
    {
        var a = Create(service, typeof(Single));
        var b = Create(service, typeof(Single));
        var c = Create(service, typeof(Single));
        var d = Create(service, typeof(Single));
        var external = Create(service, typeof(Single));
        void Link(CarrierField from, CarrierField to, string key, NumericRefresh mode = NumericRefresh.Automatic) =>
            Require(service.AddContribution(to, key, Scale, new NumericInput(from, NumericValueKind.Current, mode)), key);
        void Raise(CarrierField f) => Require(service.ModifyValue(f.Target.CarrierId, f.TraitType, f.Key, Increment), "Raise");

        // 两条路径汇合，动态输入不得在上游写回之前取值。
        Link(a, d, "probe:direct");
        Link(a, b, "probe:left");
        Link(a, b, "probe:parallel");
        Link(b, c, "probe:middle");
        Link(c, d, "probe:dynamic", NumericRefresh.Dynamic);
        Link(external, d, "probe:external");
        Check(service, d, 100, 300);
        Raise(a);
        Check(service, d, 100, 300.75);
        Require(!service.AddContribution(a, "probe:cycle", Scale,
            new NumericInput(d, NumericValueKind.Current, NumericRefresh.Automatic)), "Cycle accepted");
        Require(!service.AddContribution(b, "probe:bad", new CarrierModifier(Op.Divide, 0)), "Invalid edge");
        Raise(a);
        Check(service, d, 100, 301.5);
        Require(service.SetContributionActive(b, "probe:parallel", false), "Disable input");
        Raise(a);
        Check(service, b, 100, 151.5);
        Check(service, d, 100, 289.375);
        Require(service.SetContributionActive(b, "probe:parallel", true), "Enable input");
        Require(service.RemoveContribution(d, "probe:direct"), "Unlink");
        Check(service, d, 100, 250.75);
        Raise(a);
        Check(service, d, 100, 250.75);
        Raise(external);
        Check(service, d, 100, 251.5);
        Require(service.DestroyCarrier(b.Target.CarrierId), "Remove middle");
        Check(service, c, 100, 100);
        Raise(external);
        Check(service, d, 100, 201);
    }

    private static void Measure(BaseCarrierService service, TextWriter csv, int count, int width, int active, bool fanout, int interval)
    {
        var type = width == 1 ? typeof(Single) : typeof(Wide);
        var sources = new CarrierField[count];
        var targets = new CarrierField[count];
        var startBytes = GC.GetTotalMemory(true);
        for (var i = 0; i < count; i++)
        {
            sources[i] = Create(service, type);
            targets[i] = Create(service, type);
        }
        void Link(int i) => Require(service.AddContribution(targets[i], Source, Scale,
            new NumericInput(sources[fanout ? 0 : i], NumericValueKind.Base, NumericRefresh.Automatic)), "Attach");
        for (var i = 0; i < active; i++) Link(i);
        var heap = GC.GetTotalMemory(true) - startBytes;
        var id = sources[0].Target.CarrierId;
        const int steps = 64;
        var times = new double[5];
        var timer = new Stopwatch();
        var writes = 0;
        void Step(int step)
        {
            if (interval > 0 && step % interval == 0)
            {
                Require(service.RemoveTrait<Single>(id), "Detach");
                Require(!service.TryGetNumeric(sources[0], out _), "Stale input");
                Check(service, targets[0], 100, 100);
                Require(service.AddTrait<Single>(id), "Reattach");
                Link(0);
                writes = 0;
            }
            Require(service.ModifyValue(id, type, "Power", Increment), "Increment");
            writes++;
        }
        for (int sample = -1; sample < times.Length; sample++)
        {
            timer.Restart();
            for (var step = 1; step <= steps; step++) Step(step);
            timer.Stop();
            if (sample >= 0) times[sample] = timer.Elapsed.TotalMilliseconds * 1000 / steps;
            Check(service, sources[0], 100 + writes, 100 + writes);
            for (var i = 0; i < count; i++)
            {
                double increase = fanout || i == 0 ? writes * .5 : 0;
                Check(service, targets[i], 100, i >= active ? 100 : 150 + increase);
            }
        }
        Array.Sort(times);
        // Unity Mono 的线程分配计数恒为零；在独立短窗口估算未回收的堆增量。
        int window = active == 0 ? 1024 : active < 64 ? 16 : 1;
        var deltas = new List<long>();
        for (int sample = 0; sample < 5; sample++)
        {
            long total = 0;
            int segments = Math.Max(1, interval);
            for (int segment = 1; segment <= segments; segment++)
            {
                GC.Collect();
                int collections = GC.CollectionCount(0);
                long before = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                for (int step = 0; step < window; step++) Step(segment + step);
                long delta = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - before;
                if (GC.CollectionCount(0) != collections || delta < 0) { total = -1; break; }
                total += delta;
            }
            if (total > 0) deltas.Add(total / (segments * window));
        }
        deltas.Sort();
        var estimate = deltas.Count > 0 ? deltas[deltas.Count / 2].ToString() : "NA";
        csv.WriteLine(FormattableString.Invariant($"{count},{width},{active},{(fanout ? active : Math.Min(active, 1))},{interval},{times[2]:F3},{estimate},{deltas.Count},{heap}"));
    }

    public static void Run()
    {
        WithHost(Verify);
        WithHost(VerifyTopology);
        GC.Collect();
        long before = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
        var calibration = new byte[1024 * 1024];
        long delta = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - before;
        GC.KeepAlive(calibration);
        UnityEngine.Debug.Log($"CORE_NUMERIC_CALIBRATION payload=1048576 observed={delta}");
        Require(Math.Abs(delta - calibration.Length) < 65536, "Unreliable heap counter");
        var path = Path.Combine(UnityEngine.Application.dataPath, "..", "results.csv");
        using (var csv = new StreamWriter(path))
        {
            csv.WriteLine("pairs,fields_per_trait,active_links,affected_targets,reattach_every,median_us_per_step,estimated_heap_growth_bytes_per_step,valid_windows,heap_delta_bytes");
            foreach (var count in new[] { 64, 512 })
            {
                foreach (var width in new[] { 1, 8 })
                    foreach (var active in new[] { 0, count / 8, count })
                        WithHost(s => Measure(s, csv, count, width, active, false, 0));
                WithHost(s => Measure(s, csv, count, 1, count, true, 0));
                foreach (var interval in new[] { 8, 1 })
                    WithHost(s => Measure(s, csv, count, 1, count, false, interval));
            }
        }
        UnityEngine.Debug.Log("CORE_NUMERIC_PASS");
    }
}
