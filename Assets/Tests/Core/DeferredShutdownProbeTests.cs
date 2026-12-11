using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using NUnit.Framework;

namespace NexusFramework.Core.Tests
{
    public class DeferredShutdownProbeTests
    {
        private const string CarrierType = "test.shutdown.actor";
        private const string CarrierDomain = "carrier.instance/" + CarrierType;

        [TestCase(false)]
        [TestCase(true)]
        public void CarrierBatch_FinishesAcceptedWorkAndRejectsNewWork(bool protectBatch)
        {
            using var host = new ProbeArchitecture();
            host.Initialize();
            var carrier = host.GetService<ICarrierService>();
            var ids = host.GetService<IIDService>();
            var first = carrier.CreateCarrier(CarrierType);
            var second = carrier.CreateCarrier(CarrierType);
            Assert.That(first, Is.Positive);
            Assert.That(second, Is.Positive.And.Not.EqualTo(first));
            Assert.That(ids.IsAlive(CarrierDomain, first) && ids.IsAlive(CarrierDomain, second), Is.True);

            var destroyed = new List<int>();
            ShutdownRequest request = null;
            var completedInCallback = false;
            var nestedState = CarrierBatchState.Executed;
            var idsAtSecondNotification = false;
            var idsReleasedBeforeShutdown = false;
            host.Stopping = () => idsReleasedBeforeShutdown =
                !ids.IsAlive(CarrierDomain, first) && !ids.IsAlive(CarrierDomain, second);
            host.RegisterEvent<CarrierDestroyedEvent>(evt =>
            {
                destroyed.Add(evt.Carrier);
                if (evt.Carrier == second)
                {
                    idsAtSecondNotification = ids.IsAlive(CarrierDomain, first) && ids.IsAlive(CarrierDomain, second);
                    return;
                }

                request = host.RequestShutdown();
                completedInCallback = request.IsCompleted;
                nestedState = carrier.Submit(new[] { CarrierOperation.CreateCarrier(CarrierType) }).State;
            });

            var operations = new[] { CarrierOperation.DestroyCarrier(first), CarrierOperation.DestroyCarrier(second) };
            var lifecycle = (IArchitectureLifecycleCoordinator)host;
            CarrierBatchResult batch;
            using (protectBatch ? lifecycle.ProtectExecution() : null)
            {
                batch = carrier.Submit(operations);
                Assert.That(request, Is.Not.Null);
                Assert.That(request.IsCompleted, Is.EqualTo(!protectBatch));
                Assert.That(host.ShutdownCount, Is.EqualTo(protectBatch ? 0 : 1));
            }

            Assert.That(completedInCallback, Is.False);
            Assert.That(destroyed, Is.EqualTo(new[] { first, second }));
            Assert.That(batch.Results[0].Success && batch.Results[1].Success, Is.True);
            Assert.That(idsAtSecondNotification, Is.True);
            Assert.That(idsReleasedBeforeShutdown, Is.True);
            Assert.That(nestedState, Is.EqualTo(CarrierBatchState.Rejected));
            Assert.That(request.IsCompleted && request.Success, Is.True);
            Assert.That(host.State, Is.EqualTo(ArchitectureState.Shutdown));
            Assert.That(host.ShutdownCount, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NestedCommandAndEvent_DefersShutdownThroughQueryFailure(bool protectQuery)
        {
            using var host = new ProbeArchitecture();
            host.Initialize();
            var trace = new List<string>();
            var expected = new InvalidOperationException("Query failed.");
            host.Stopping = () => trace.Add("shutdown");
            ShutdownRequest request = null;
            host.RegisterEvent<ProbeEvent>(_ =>
            {
                trace.Add("event");
                request = host.RequestShutdown();
                trace.Add(request.IsCompleted ? "completed" : "queued");
            });
            var command = new ProbeCommand(owner => owner.SendEvent(new ProbeEvent()));
            var query = new ProbeQuery(owner =>
            {
                owner.SendCommand(command);
                trace.Add("command returned");
                throw expected;
            });

            var lifecycle = (IArchitectureLifecycleCoordinator)host;
            var actual = Assert.Throws<InvalidOperationException>(() =>
            {
                using (protectQuery ? lifecycle.ProtectExecution() : null)
                    host.SendQuery(query);
            });

            Assert.That(actual, Is.SameAs(expected));
            Assert.That(trace, Is.EqualTo(new[] { "event", "queued", "command returned", "shutdown" }));
            Assert.That(request.IsCompleted && request.Success, Is.True);
            Assert.That(host.ShutdownCount, Is.EqualTo(1));
        }

        [Test]
        public void TagBatch_FinishesNotificationsAndRejectsNewWrites()
        {
            using var host = new ProbeArchitecture();
            host.Initialize();
            var carrier = host.GetService<ICarrierService>();
            var tags = host.GetService<ITagService>();
            var id = carrier.CreateCarrier(CarrierType);
            var notifications = new List<string>();
            ShutdownRequest request = null;
            var rejected = false;
            var pendingOnSecond = false;
            host.RegisterEvent<CarrierTagAddedEvent>(evt =>
            {
                notifications.Add(evt.Key);
                if (request == null)
                {
                    request = host.RequestShutdown();
                    rejected = !tags.AddTag(id, "test.reentrant") && !carrier.DestroyCarrier(id);
                }
                else pendingOnSecond = !request.IsCompleted && tags.HasExactTag(id, evt.Key);
            });

            var batch = carrier.Submit(new[]
            {
                CarrierOperation.AddTag(id, "test.first"), CarrierOperation.AddTag(id, "test.second"),
                CarrierOperation.DestroyCarrier(id)
            });
            Assert.That(notifications, Is.EqualTo(new[] { "test.first", "test.second" }));
            Assert.That(rejected && pendingOnSecond, Is.True);
            Assert.That(batch.Results[0].Success && batch.Results[1].Success && batch.Results[2].Success, Is.True);
            Assert.That(request.IsCompleted && request.Success, Is.True);
        }

        [Test]
        public void IndependentEvent_CanPauseAndDrainsAfterAllListeners()
        {
            using var host = new ProbeArchitecture();
            host.Initialize();
            var trace = new List<string>();
            var transition = ArchitectureState.NotInitialized;
            ShutdownRequest request = null;
            var commandRejected = false;
            var queryRejected = false;
            host.Stopping = () => trace.Add("shutdown");
            host.RegisterEvent<BlockedEvent>(_ => trace.Add("unexpected"));
            host.RegisterEvent<ProbeEvent>(_ => trace.Add(request.IsCompleted ? "early shutdown" : "last listener"));
            host.RegisterEvent<ProbeEvent>(_ =>
            {
                host.Pause();
                transition = host.State;
                request = host.RequestShutdown();
                try { host.SendCommand(new ProbeCommand(_ => trace.Add("unexpected"))); }
                catch (InvalidOperationException) { commandRejected = true; }
                try { host.SendQuery(new ProbeQuery(_ => 0)); }
                catch (InvalidOperationException) { queryRejected = true; }
                host.SendEvent(new BlockedEvent());
            });

            host.SendEvent(new ProbeEvent());
            Assert.That(transition, Is.EqualTo(ArchitectureState.Paused));
            Assert.That(commandRejected && queryRejected, Is.True);
            Assert.That(trace, Is.EqualTo(new[] { "last listener", "shutdown" }));
            Assert.That(request.IsCompleted && request.Success, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PauseTransition_DrainsAfterHookEvenWhenItThrows(bool resume)
        {
            using var host = new ProbeArchitecture();
            host.Initialize();
            if (resume) host.Pause();
            var expected = new InvalidOperationException("Transition failed.");
            ShutdownRequest request = null;
            var pendingInHook = false;
            host.ChangingPause = () =>
            {
                pendingInHook = request != null && !request.IsCompleted;
                throw expected;
            };
            if (resume) host.RegisterEvent<ArchitectureBeforeResumeEvent>(_ => request = host.RequestShutdown());
            else host.RegisterEvent<ArchitectureBeforePauseEvent>(_ => request = host.RequestShutdown());

            TestDelegate transition = resume ? host.Resume : host.Pause;
            Assert.That(Assert.Throws<InvalidOperationException>(transition), Is.SameAs(expected));
            Assert.That(pendingInHook, Is.True);
            Assert.That(request.IsCompleted && request.Success, Is.True);
            Assert.That(host.ShutdownCount, Is.EqualTo(1));
        }

        [Test]
        public void FailingQueryAndFailingCleanup_ReportBothErrors()
        {
            var host = new ProbeArchitecture();
            host.Initialize();
            var queryError = new InvalidOperationException("Query failed.");
            var cleanupError = new InvalidOperationException("Cleanup failed.");
            host.Stopping = () => throw cleanupError;
            ShutdownRequest request = null;
            var pauseRejected = false;
            var query = new ProbeQuery(_ =>
            {
                try { host.Pause(); }
                catch (InvalidOperationException) { pauseRejected = true; }
                request = host.RequestShutdown();
                throw queryError;
            });

            Assert.That(Assert.Throws<InvalidOperationException>(() => host.SendQuery(query)), Is.SameAs(queryError));
            Assert.That(pauseRejected && request.IsCompleted && !request.Success, Is.True);
            Assert.That(((AggregateException)request.Error).Flatten().InnerExceptions, Has.Member(cleanupError));
            Assert.That(host.State, Is.EqualTo(ArchitectureState.ShutdownFailed));
        }

        [Test]
        public void Restore_FinishesSavedTagsAndRejectsDirectCreationAfterRequest()
        {
            using var source = new ProbeArchitecture();
            source.Initialize();
            var sourceCarriers = (BaseCarrierService)source.GetService<ICarrierService>();
            var original = sourceCarriers.CreateCarrier(CarrierType);
            Assert.That(sourceCarriers.AddTrait<RestoreProbeTrait>(original), Is.True);
            Assert.That(source.GetService<ITagService>().AddTag(original, "test.saved"), Is.True);
            var json = sourceCarriers.SerializeCarrier(original);

            using var target = new ProbeArchitecture();
            target.Initialize();
            var carrier = (BaseCarrierService)target.GetService<ICarrierService>();
            var tags = target.GetService<ITagService>();
            ShutdownRequest request = null;
            var pendingInRestore = false;
            var rejectedCreation = false;
            var hadSavedTagAtShutdown = false;
            target.Stopping = () =>
            {
                foreach (var id in carrier.GetAllCarriers())
                    hadSavedTagAtShutdown |= tags.HasExactTag(id, "test.saved");
            };
            RestoreProbeTrait.Restoring = () =>
            {
                request = target.RequestShutdown();
                pendingInRestore = !request.IsCompleted;
                rejectedCreation = carrier.CreateCarrier(CarrierType) == 0;
            };
            try { Assert.That(carrier.DeserializeCarrier(json), Is.Positive); }
            finally { RestoreProbeTrait.Restoring = null; }

            Assert.That(pendingInRestore && rejectedCreation && hadSavedTagAtShutdown, Is.True);
            Assert.That(request.IsCompleted && request.Success, Is.True);
        }

        [Serializable]
        public sealed class RestoreProbeTrait : DataTrait
        {
            internal static Action Restoring;
            public override void FromJson(string json) => Restoring?.Invoke();
        }

        private struct BlockedEvent { }
        private struct ProbeEvent { }

        private sealed class ProbeCommand : AbstractCommand
        {
            private readonly Action<IArchitecture> mExecute;
            public ProbeCommand(Action<IArchitecture> execute) => mExecute = execute;
            protected override void OnExecute() => mExecute(Architecture);
        }

        private sealed class ProbeQuery : AbstractQuery<int>
        {
            private readonly Func<IArchitecture, int> mQuery;
            public ProbeQuery(Func<IArchitecture, int> query) => mQuery = query;
            protected override int OnDo() => mQuery(Architecture);
        }

        private sealed class ProbeArchitecture : Architecture
        {
            public override string ArchitectureType => "DeferredShutdownProbe";
            public Action Stopping { get; set; }
            public Action ChangingPause { get; set; }
            public int ShutdownCount { get; private set; }
            protected override void RegisterComponents() => RegisterCoreDefaults();
            protected override void OnPause() => ChangingPause?.Invoke();
            protected override void OnResume() => ChangingPause?.Invoke();

            protected override void OnShutdown()
            {
                ShutdownCount++;
                Stopping?.Invoke();
            }
        }
    }
}
