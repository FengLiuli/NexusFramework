using System;
using System.Collections.Generic;
using NexusFramework;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using UnityEngine;
using static CoreContractProbe;

internal static class ServiceReplacement
{
    [Serializable]
    public sealed class Score : DataTrait { public NumericData Points = new NumericData(10); }

    public interface IScoring : IService
    {
        bool Award(int carrier);
    }

    public interface ICountedScoring : IScoring
    {
        int Calculations { get; }
    }

    private readonly struct Awarded { }

    // Existing call sites only know IScoring. A project owns the re-entry policy.
    private class Scoring : AbstractService, IScoring
    {
        public int Starts, Stops, Notifications;
        private bool awarding;
        private IUnRegister subscription;

        protected override void OnInit()
        {
            Starts++;
            subscription = Architecture.RegisterEvent<Awarded>(_ => Notifications++);
        }

        protected override void OnDeinit()
        {
            subscription.UnRegister();
            Stops++;
        }

        public bool Award(int carrier)
        {
            if (awarding || !Initialized || Architecture is not IArchitectureLifecycleCoordinator lifecycle ||
                lifecycle.IsClosing || Architecture.State != ArchitectureState.Initialized) return false;

            using (lifecycle.ProtectExecution())
            {
                awarding = true;
                try
                {
                    var changed = Architecture.GetService<ICarrierService>().ModifyValue(
                        carrier, typeof(Score), nameof(Score.Points),
                        new[] { new CarrierModifier(CarrierModifierOperation.BaseAdd, 5) });
                    if (changed) lifecycle.SendProtectedEvent(new Awarded());
                    return changed;
                }
                finally { awarding = false; }
            }
        }
    }

    // One object implements both the old contracts and the optional extension.
    private sealed class CountedScoring : Scoring, ICountedScoring, IMMCUtility
    {
        private readonly MMCUtility arithmetic = new MMCUtility();
        public int Calculations { get; private set; }

        public bool TryEvaluate(double current, IReadOnlyList<CarrierModifier> modifiers, out double result)
        {
            Calculations++;
            return arithmetic.TryEvaluate(current, modifiers, out result);
        }
    }

    private sealed class Session : Architecture
    {
        public override string ArchitectureType => "Scoring";
        public readonly Scoring Service;
        private readonly bool fail;
        public bool RolledBack;

        public Session(bool extended, bool fail = false)
        {
            Service = extended ? new CountedScoring() : new Scoring();
            this.fail = fail;
        }

        protected override void RegisterComponents()
        {
            if (Service is CountedScoring extended)
            {
                RegisterModel<IIDModel>(new IDModel());
                RegisterModel<ICarrierModel>(new BaseCarrierModel());
                RegisterModel<ITagModel>(new BaseTagModel());
                RegisterUtility<IMMCUtility>(extended);
                RegisterService<IIDService>(new IDService());
                RegisterService<ICarrierService>(new BaseCarrierService());
                RegisterService<ITagService>(new BaseTagService());
                RegisterService<ICountedScoring>(extended);
            }
            else RegisterCoreDefaults();

            RegisterService<IScoring>(Service);
            Require<IScoring>();
        }

        protected override void OnInit()
        {
            OnStartupRollback(() => RolledBack = true);
            if (fail) throw new InvalidOperationException("planned startup failure");
        }
    }

    private static int Start(Session session)
    {
        session.Initialize();
        Check(session.Service.Starts == 1 && ReferenceEquals(session.GetService<IScoring>(), session.Service),
            "one scoring instance");
        int carrier = session.GetService<ICarrierService>().CreateCarrier("probe:score");
        Check(session.GetService<ICarrierService>().AddTrait<Score>(carrier), "initial score");
        return carrier;
    }

    private static void Award(Session session, int carrier, int total)
    {
        Check(session.GetService<IScoring>().Award(carrier) &&
              session.GetService<ICarrierService>().GetTrait<Score>(carrier).Points.CurrentValue == total,
              "same scoring behavior");
    }

    internal static void Run()
    {
        foreach (bool extended in new[] { false, true })
        {
            var failed = new Session(extended, fail: true);
            try { failed.Initialize(); }
            catch (InvalidOperationException e) when (e.Message == "planned startup failure") { }
            Check(failed.State == ArchitectureState.InitializationFailed && failed.RolledBack &&
                  failed.Service.Starts == 1 && failed.Service.Stops == 1 && !failed.Service.Initialized,
                  "rollback and release");

            var first = new Session(extended);
            var other = new Session(extended);
            int a = Start(first), b = Start(other);
            try
            {
                Award(first, a, 15);
                Award(other, b, 15);
                if (extended)
                {
                    var stats = first.GetService<ICountedScoring>();
                    Check(ReferenceEquals(stats, first.GetUtility<IMMCUtility>()) &&
                          ReferenceEquals(stats, first.GetService<IScoring>()) && stats.Calculations > 0,
                          "original and extended contracts");
                }
                else Check(first.GetUtility<IMMCUtility>() is MMCUtility, "default calculator");

                bool nested = true, queued = false;
                ShutdownRequest request = null;
                first.RegisterEvent<Awarded>(_ =>
                {
                    nested = first.GetService<IScoring>().Award(a);
                    request = first.RequestShutdown();
                    queued = request.State == ShutdownRequestState.Queued &&
                             !request.IsCompleted && first.Service.Stops == 0;
                });
                Check(first.GetService<IScoring>().Award(a), "accepted operation");
                Check(!nested && queued && request.Success && first.Service.Notifications == 2 &&
                      first.Service.Stops == 1 && first.State == ArchitectureState.Shutdown &&
                      !first.Service.Award(a), "notification and deferred shutdown");
                Award(other, b, 20);
                Check(other.Service.Notifications == 2 && other.Service.Stops == 0, "other session still live");
            }
            finally
            {
                if (first.State == ArchitectureState.Initialized) first.Shutdown();
                other.Shutdown();
            }
            Check(other.Service.Stops == 1 && !first.RolledBack && !other.RolledBack, "one release per instance");
            Debug.Log($"CORE_CONTRACT service extended={extended} scores=15,20 rollback=1 reentry=0 queued=1 stops=1,1");
        }
    }
}
