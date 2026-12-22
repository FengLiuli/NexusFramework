using System;
using System.Collections.Generic;
using NexusFramework;
using UnityEngine;
using static CoreContractProbe;

internal static class CueContracts
{
    private readonly struct DoorOpened { }

    private readonly struct Rain
    {
        internal readonly int Amount;
        internal Rain(int amount) => Amount = amount;
    }

    private sealed class View : ICueHandler<DoorOpened>, ICueHandler<Rain>
    {
        public int Sounds, Amount, Updates, Clears;
        public bool Throw;

        public void Present(DoorOpened cue)
        {
            if (Throw) throw new InvalidOperationException("door speaker unavailable");
            Sounds++;
        }

        public void Present(Rain cue)
        {
            Updates++;
            Amount = cue.Amount;
        }

        public void Clear()
        {
            Clears++;
            Amount = 0;
            if (Throw) throw new InvalidOperationException("cleanup fault");
        }
    }

    private enum Mode { Absent, Normal, Late, Replace, Fault, Replay }

    private static void Scenario(Mode mode)
    {
        WithHost((service, _) =>
        {
            int opens = 0, rainAmount = 0;
            var sound = new CueBinding<DoorOpened>();
            var rain = new CueBinding<Rain>(() => new Rain(rainAmount));
            var events = service.Architecture.RegisterEvent<DoorOpened>(sound.Present);
            var first = new View { Throw = mode == Mode.Fault };
            var second = new View();
            try
            {
                if (mode != Mode.Absent && mode != Mode.Late)
                {
                    sound.Bind(first);
                    rain.Bind(first);
                    sound.Bind(first);
                    rain.Bind(first);
                    Check(first.Updates == 1 && first.Clears == 0, "idempotent binding");
                }

                // Only gameplay writes these values.
                opens++;
                service.Architecture.SendEvent(new DoorOpened());
                rainAmount = 7;
                rain.Refresh();

                if (mode == Mode.Late)
                {
                    sound.Bind(first);
                    rain.Bind(first);
                    Check(first.Sounds == 0 && first.Amount == 7 && first.Updates == 1, "late binding");
                }
                if (mode == Mode.Replace || mode == Mode.Fault)
                {
                    sound.Bind(second);
                    rain.Bind(second);
                    sound.Unbind(first);
                    rain.Unbind(first);
                    rain.Refresh();
                    Check(first.Clears == 2 && first.Amount == 0 && second.Amount == 7 &&
                          second.Sounds == 0 && second.Updates == 2, "replacement and stale release");
                }
                if (mode == Mode.Replay)
                {
                    rain.Refresh();
                    sound.Refresh();
                    Check(first.Updates == 3 && first.Amount == 7 && first.Sounds == 1, "refresh only state");
                }
                int expected = mode == Mode.Normal || mode == Mode.Replace || mode == Mode.Replay ? 1 : 0;
                Check(opens == 1 && rainAmount == 7 && first.Sounds == expected, "gameplay unaffected");
                if (mode == Mode.Normal)
                {
                    rain.Unbind(first);
                    rain.Unbind(first);
                    Check(first.Clears == 1 && first.Amount == 0, "detach rain once");
                }
            }
            finally
            {
                events.UnRegister();
                sound.Dispose();
                rain.Dispose();
            }
            rain.Dispose();
            rain.Refresh();
            Check(first.Amount == 0 && second.Amount == 0 && first.Clears == (mode == Mode.Absent ? 0 : 2),
                "no retained rain or duplicate release");
            Debug.Log($"CORE_CONTRACT cue {mode} opens={opens} rain={rainAmount} sounds={first.Sounds} active=0");
        });
    }

    internal static void Run()
    {
        var diagnostics = new List<string>();
        void Observe(string message, string trace, LogType type)
        {
            if (type == LogType.Error && message.StartsWith("Error handling cue ", StringComparison.Ordinal))
                diagnostics.Add(message);
        }

        Application.logMessageReceived += Observe;
        try
        {
            foreach (Mode mode in Enum.GetValues(typeof(Mode))) Scenario(mode);
            using var broken = new CueBinding<Rain>(() => throw new InvalidOperationException("rain unavailable"));
            broken.Bind(new View());
        }
        finally { Application.logMessageReceived -= Observe; }
        Check(diagnostics.Count == 4 && diagnostics.Exists(m => m.Contains("DoorOpened on View.Present")) &&
              diagnostics.Exists(m => m.Contains("Rain on View.Refresh")) &&
              diagnostics.Exists(m => m.Contains("Rain on View.Clear")), "handler diagnostics");
        Debug.Log("CORE_CONTRACT cue diagnosed=4");
    }
}
