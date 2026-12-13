using System;
using System.Collections.Generic;
using NexusFramework.ContentPacks.Sdk;

namespace NexusFramework.ContentPacks
{
    public enum PackState { Stopped, Starting, Running, Stopping, Faulted }

    public sealed class PackFailure
    {
        public string Stage { get; }
        public string SourceId { get; }
        public string Message { get; }
        public PackStep Step { get; }

        internal PackFailure(string stage, string sourceId, string message, PackStep step = null)
        {
            Stage = stage;
            SourceId = sourceId;
            Message = message;
            Step = step;
        }
    }

    public sealed class PackReport
    {
        public IReadOnlyList<PackFailure> Failures { get; }
        public bool Success => Failures.Count == 0;

        internal PackReport(List<PackFailure> failures) => Failures = failures.AsReadOnly();
    }

    // 单宿主线程、整批启停。运行期间不修改已提交的来源集合。
    public sealed class LocalPackRuntime
    {
        public static Version SdkVersion { get; } = new Version(1, 0, 0);
        public PackState State { get; private set; }
        public IReadOnlyList<string> ActivePackIds { get; private set; } = Array.Empty<string>();

        private readonly ILocalPackHost _host;
        private readonly Dictionary<string, ServicePolicy> _policies = new Dictionary<string, ServicePolicy>(StringComparer.Ordinal);
        private readonly Stack<(PackStep step, IPackOperation operation)> _applied = new Stack<(PackStep, IPackOperation)>();

        public LocalPackRuntime(ILocalPackHost host, IReadOnlyDictionary<string, ServicePolicy> policies = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            if (policies == null) return;
            foreach (var pair in policies)
            {
                if (!Enum.IsDefined(typeof(ServicePolicy), pair.Value)) throw new ArgumentException("Invalid service policy.");
                _policies.Add(pair.Key, pair.Value);
            }
        }

        public PackReport Start(IEnumerable<BundleManifest> catalog, IEnumerable<string> enabled)
        {
            if (State != PackState.Stopped) return InvalidState();
            State = PackState.Starting;
            var failures = new List<PackFailure>();
            PackStep current = null;
            try
            {
                var plan = new LocalPackPlan(catalog, enabled, SdkVersion, _policies, failures);
                if (failures.Count == 0)
                {
                    foreach (var step in plan.Steps)
                    {
                        current = step;
                        var operation = _host.Prepare(step) ?? throw new InvalidOperationException("Missing operation.");
                        // 先入栈，使半途失败的挂接也会释放。
                        _applied.Push((step, operation));
                        operation.Apply();
                    }
                    ActivePackIds = plan.Order.AsReadOnly();
                    State = PackState.Running;
                    return new PackReport(failures);
                }
            }
            catch (Exception error)
            {
                failures.Add(new PackFailure(current?.Phase.ToString() ?? "Validate", current?.Pack.Id, error.Message, current));
            }
            Release(failures, "Rollback");
            return new PackReport(failures);
        }

        public PackReport Stop()
        {
            if (State != PackState.Running && State != PackState.Stopped) return InvalidState();
            var failures = new List<PackFailure>();
            Release(failures, "Stop");
            return new PackReport(failures);
        }

        private void Release(List<PackFailure> failures, string stage)
        {
            State = PackState.Stopping;
            ActivePackIds = Array.Empty<string>();
            var before = failures.Count;
            while (_applied.Count != 0)
            {
                var entry = _applied.Pop();
                try { entry.operation.Dispose(); }
                catch (Exception error)
                {
                    failures.Add(new PackFailure(stage, entry.step.Pack.Id, error.Message, entry.step));
                }
            }
            // 撤销失败意味着宿主状态不确定，不能复用本实例。
            State = before == failures.Count ? PackState.Stopped : PackState.Faulted;
        }

        private PackReport InvalidState() => new PackReport(new List<PackFailure>
        {
            new PackFailure("State", null, $"Operation rejected while {State}.")
        });
    }
}
