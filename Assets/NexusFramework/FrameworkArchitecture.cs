using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using UnityEngine;

namespace NexusFramework
{
    #region IOC Container - 简单的IOC容器实现

    /// <summary>
    ///     简单的IOC容器
    /// </summary>
    public class IOCContainer
    {
        private readonly Dictionary<Type, ICanInit> mInstances = new();
        private readonly List<ICanInit> mComponents = new();
        private readonly List<ICanInit> mStarted = new();
        private readonly List<IBelongToArchitecture> mBound = new();
        private bool mFrozen;
        internal IReadOnlyList<ICanInit> Components => mComponents;
        internal ICanInit InitializingComponent { get; private set; }
        internal ICanInit DeinitializingComponent { get; private set; }

        public void Register<T>(T instance) where T : ICanInit
        {
            var key = typeof(T);
            if (mFrozen) throw new InvalidOperationException("Component registrations are frozen.");
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            if (!mInstances.TryAdd(key, instance))
                throw new InvalidOperationException($"Contract '{key.FullName}' is already registered.");
            if (!mComponents.Exists(component => ReferenceEquals(component, instance)))
                mComponents.Add(instance);
        }

        internal void FreezeAndValidate(IEnumerable<Type> required, IArchitecture owner)
        {
            mFrozen = true;
            foreach (var contract in required)
                if (!mInstances.ContainsKey(contract))
                    throw new InvalidOperationException($"Required contract '{contract.FullName}' is not registered.");

            foreach (var component in mComponents)
            {
                if (component is IBelongToArchitecture owned && owned.Architecture != null &&
                    !ReferenceEquals(owned.Architecture, owner))
                    throw new InvalidOperationException($"Component '{component.GetType().FullName}' belongs to another architecture.");
                if (component is not IComponentDependencies dependencies) continue;
                foreach (var contract in dependencies.RequiredContracts)
                    if (!mInstances.ContainsKey(contract))
                        throw new InvalidOperationException($"Component '{component.GetType().FullName}' requires unregistered contract '{contract.FullName}'.");
            }

            foreach (var component in mComponents)
                if (component is IBelongToArchitecture owned)
                {
                    // setter 可能在写入所有者后抛错，回滚仍需检查该组件。
                    mBound.Add(owned);
                    owned.Architecture = owner;
                }
        }

        internal void Detach(IArchitecture owner, List<Exception> errors)
        {
            foreach (var component in mBound)
            {
                try
                {
                    if (ReferenceEquals(component.Architecture, owner)) component.Architecture = null;
                }
                catch (Exception error) { errors.Add(error); }
            }

            mBound.Clear();
        }

        public T Get<T>() where T : class, ICanInit
        {
            var key = typeof(T);
            if (mInstances.TryGetValue(key, out var retInstance)) return retInstance as T;

            return null;
        }

        public void InitAll()
        {
            foreach (var instance in mComponents)
            {
                if (mStarted.Exists(started => ReferenceEquals(instance, started))) continue;
                InitializingComponent = instance;
                try { instance.Init(); }
                finally { InitializingComponent = null; }
                mStarted.Add(instance);
                instance.Initialized = true;
            }
        }

        public void DeInitAll() => DeInitAll(false);

        internal void DeInitAll(bool reverse)
        {
            var errors = new List<Exception>();
            if (reverse) mStarted.Reverse();
            foreach (var instance in mStarted)
            {
                DeinitializingComponent = instance;
                try { instance.Deinit(); }
                catch (Exception error) { errors.Add(error); }
                finally { DeinitializingComponent = null; }
                try { instance.Initialized = false; }
                catch (Exception error) { errors.Add(error); }
            }

            mStarted.Clear();
            if (errors.Count != 0) throw new AggregateException("Component cleanup failed.", errors);
        }

        internal void Clear()
        {
            mInstances.Clear();
            mComponents.Clear();
        }
    }

    #endregion

    #region Event Service - 简单的事件服务实现

    /// <summary>
    ///     类型事件服务
    /// </summary>
    public class TypeEventService
    {
        private readonly Dictionary<Type, List<object>> mEventListeners = new();

        public IUnRegister Register<T>(Action<T> onEvent) where T : struct
        {
            var type = typeof(T);
            if (!mEventListeners.ContainsKey(type)) mEventListeners[type] = new List<object>();

            mEventListeners[type].Add(onEvent);

            return new CustomUnRegister(() =>
            {
                if (mEventListeners.TryGetValue(type, out var list)) list.Remove(onEvent);
            });
        }

        public void Send<T>(T e) where T : struct
        {
            if (mEventListeners.TryGetValue(typeof(T), out var list)) SendListeners(e, list);
        }

        internal void SendProtected<T>(T e) where T : struct
        {
            if (mEventListeners.TryGetValue(typeof(T), out var list)) SendListeners(e, list.ToArray());
        }

        internal Action<T> Capture<T>() where T : struct
        {
            if (!mEventListeners.TryGetValue(typeof(T), out var list) || list.Count == 0) return null;
            var snapshot = list.ToArray();
            return e => SendListeners(e, snapshot);
        }

        private static void SendListeners<T>(T e, IReadOnlyList<object> listeners) where T : struct
        {
            for (var i = listeners.Count - 1; i >= 0; i--)
                try
                {
                    ((Action<T>)listeners[i])(e);
                }
                catch (Exception ex)
                {
                    ReportCallbackError($"event {typeof(T).Name}", ex);
                }
        }

        internal static void ReportCallbackError(string callback, Exception error)
        {
            try { Debug.LogError($"Error handling {callback}: {error.Message}"); }
            catch (Exception) { /* 诊断失败不能中止余下通知。 */ }
        }

        public void UnRegister<T>(Action<T> onEvent) where T : struct
        {
            var type = typeof(T);
            if (mEventListeners.TryGetValue(type, out var list)) list.Remove(onEvent);
        }

        public void Clear()
        {
            mEventListeners.Clear();
        }
    }

    #endregion

    #region Architecture Base Class - 架构基类实现

    /// <summary>
    ///     架构基类 - 参考原版QFramework设计，支持多实例
    /// </summary>
    public abstract class Architecture : IArchitecture, IArchitectureLifecycleCoordinator
    {
        #region 架构标识和状态

        public byte ArchitectureId { get; protected set; }
        public IArchitecture ParentArchitecture { get; set; }
        public abstract string ArchitectureType { get; }
        public ArchitectureState State { get; private set; } = ArchitectureState.NotInitialized;

        #endregion

        #region 内置组件

        private readonly IOCContainer mContainer = new();
        private readonly TypeEventService mTypeEventService = new();
        private static readonly IReadOnlyCollection<Type> CoreRequired = Array.AsReadOnly(new[]
        {
            typeof(ICarrierService), typeof(ITagService), typeof(IIDService)
        });
        private IdDomainReservations mIdDomainReservations;
        private bool mRegistering;
        private bool mTransitioning;
        private bool mClosing;
        private int mExecutionDepth;
        private int mNotificationDepth;
        private bool mChangingPauseState;
        private bool mCompletingShutdown;
        private List<(Action<Exception> Complete, Action OnSuccess)> mShutdownRequests;
        private List<Action> mShutdownPreparations;
        private readonly HashSet<Type> mAdditionalRequired = new();
        private readonly Stack<Action> mStartupRollback = new();
        internal bool IsTransitioning => mTransitioning;
        internal bool IsDeinitializing(ICanInit component) => ReferenceEquals(mContainer.DeinitializingComponent, component);
        internal Exception CleanupError { get; private set; }

        #endregion

        #region 构造函数

        protected Architecture() : this(0) { }

        protected Architecture(byte instanceId) => ArchitectureId = instanceId;

        #endregion

        #region 生命周期管理

        public void Initialize()
        {
            if (mTransitioning || State == ArchitectureState.Initialized || State == ArchitectureState.Paused) return;
            if (State != ArchitectureState.NotInitialized)
                throw new InvalidOperationException("A terminated architecture cannot be initialized again.");

            mTransitioning = true;
            State = ArchitectureState.Initializing;
            try
            {
                mTypeEventService.Send(new ArchitectureBeforeInitEvent { ArchitectureId = ArchitectureId });

                mRegistering = true;
                try { RegisterComponents(); }
                finally { mRegistering = false; }

                foreach (var contract in GetAdditionalRequiredContracts()) mAdditionalRequired.Add(contract);
                mAdditionalRequired.UnionWith(CoreRequired);
                mContainer.FreezeAndValidate(mAdditionalRequired, this);
                BindIdDomains();
                mContainer.InitAll();
                OnInit();
                OnInitialized();
                mStartupRollback.Clear();
                State = ArchitectureState.Initialized;
                mTypeEventService.Send(new ArchitectureAfterInitEvent { ArchitectureId = ArchitectureId });
            }
            catch (Exception startupError)
            {
                var errors = new List<Exception>();
                while (mStartupRollback.Count != 0) TryCleanup(mStartupRollback.Pop(), errors);
                TryCleanup(() => mContainer.DeInitAll(true), errors);
                FinishCleanup(errors);
                State = ArchitectureState.InitializationFailed;
                if (errors.Count == 0) throw;

                errors.Insert(0, startupError);
                CleanupError = new AggregateException("Architecture startup rollback failed.", errors);
                throw CleanupError;
            }
            finally { mTransitioning = false; }
        }

        public void Pause()
        {
            EnsureExecutionNotProtected();
            if (mTransitioning || State != ArchitectureState.Initialized) return;
            mTransitioning = mChangingPauseState = true;
            try
            {
                mTypeEventService.Send(new ArchitectureBeforePauseEvent { ArchitectureId = ArchitectureId });
                State = ArchitectureState.Paused;
                OnPause();
            }
            finally { FinishPauseTransition(); }
        }

        public void Resume()
        {
            EnsureExecutionNotProtected();
            if (mTransitioning || State != ArchitectureState.Paused) return;
            mTransitioning = mChangingPauseState = true;
            try
            {
                mTypeEventService.Send(new ArchitectureBeforeResumeEvent { ArchitectureId = ArchitectureId });
                State = ArchitectureState.Initialized;
                OnResume();
            }
            finally { FinishPauseTransition(); }
        }

        private void FinishPauseTransition()
        {
            mTransitioning = mChangingPauseState = false;
            DrainShutdownRequests();
        }

        bool IArchitectureLifecycleCoordinator.IsClosing => mClosing;
        bool IArchitectureLifecycleCoordinator.HasProtectedExecution => IsLifecycleProtected;
        bool IArchitectureLifecycleCoordinator.IsLifecycleTransitioning => mTransitioning;
        private bool IsLifecycleProtected => mExecutionDepth != 0 || mNotificationDepth != 0;
        internal bool CanAcceptCoreWork => !mClosing && State is not (ArchitectureState.Shutdown or ArchitectureState.InitializationFailed);

        internal static bool TryEnterCoreExecution(IArchitecture architecture, out IDisposable scope)
        {
            scope = null;
            // 自行实现 IArchitecture 的宿主仍管理自己的生命周期。
            if (architecture is not Architecture owner) return true;
            if (!owner.CanAcceptCoreWork) return false;
            scope = new LifecycleScope(owner, notification: false);
            return true;
        }

        private IDisposable EnterCoreExecution() => TryEnterCoreExecution(this, out var scope)
            ? scope
            : throw new InvalidOperationException("The architecture is not accepting new work.");

        internal bool IsClosing => mClosing;

        internal TResult RunExtensionExecution<TResult>(Func<TResult> execute)
        {
            using (ProtectExtensionExecution()) return execute();
        }

        internal void RunExtensionExecution(Action execute)
        {
            using (ProtectExtensionExecution()) execute();
        }

        internal void RunExtensionNotification(Action notify)
        {
            using (ProtectNotification()) notify();
        }

        internal void PublishExtensionEvent<T>(T e) where T : struct
        {
            if (mNotificationDepth == 0)
                throw new InvalidOperationException("Extension events require an active notification boundary.");
            mTypeEventService.SendProtected(e);
        }

        IDisposable IArchitectureLifecycleCoordinator.ProtectExecution() => ProtectExtensionExecution();

        private IDisposable ProtectExtensionExecution()
        {
            if (mClosing || State is not (ArchitectureState.Initializing or ArchitectureState.Initialized))
                throw new InvalidOperationException("The architecture cannot enter protected execution.");
            return new LifecycleScope(this, notification: false);
        }

        IDisposable IArchitectureLifecycleCoordinator.ProtectNotification() => ProtectNotification();

        private IDisposable ProtectNotification()
        {
            if (State is not (ArchitectureState.Initialized or ArchitectureState.Paused or ArchitectureState.Shutting))
                throw new InvalidOperationException("The architecture cannot enter protected notification.");
            return new LifecycleScope(this, notification: true);
        }

        void IArchitectureLifecycleCoordinator.SendProtectedEvent<T>(T e)
        {
            if (mNotificationDepth != 0)
            {
                mTypeEventService.SendProtected(e);
                return;
            }
            using (ProtectNotification()) mTypeEventService.SendProtected(e);
        }

        private void EnsureExecutionNotProtected()
        {
            if (mExecutionDepth != 0)
                throw new InvalidOperationException("Cannot change lifecycle during protected execution.");
        }

        private sealed class LifecycleScope : IDisposable
        {
            private Architecture mOwner;
            private readonly bool mNotification;

            public LifecycleScope(Architecture owner, bool notification)
            {
                mOwner = owner;
                mNotification = notification;
                if (notification) owner.mNotificationDepth++;
                else owner.mExecutionDepth++;
            }

            public void Dispose()
            {
                var owner = mOwner;
                if (owner == null) return;
                mOwner = null;
                if (mNotification) owner.mNotificationDepth--;
                else owner.mExecutionDepth--;
                owner.DrainShutdownRequests();
            }
        }

        bool IArchitectureLifecycleCoordinator.IsInitializing(ICanInit component) => IsInitializing(component);

        internal bool IsInitializing(ICanInit component) =>
            component != null && ReferenceEquals(mContainer.InitializingComponent, component);

        internal void RegisterComponentShutdownPreparation(ICanInit component, Action prepare)
        {
            if (!IsInitializing(component))
                throw new InvalidOperationException("Shutdown preparation must be registered by the initializing component.");
            RegisterShutdownPreparation(prepare);
        }
        bool IArchitectureLifecycleCoordinator.IsDeinitializing(ICanInit component) =>
            component != null && IsDeinitializing(component);

        void IArchitectureLifecycleCoordinator.RegisterShutdownPreparation(Action prepare) => RegisterShutdownPreparation(prepare);

        private void RegisterShutdownPreparation(Action prepare)
        {
            if (prepare == null) throw new ArgumentNullException(nameof(prepare));
            if (State != ArchitectureState.Initializing || mRegistering)
                throw new InvalidOperationException("Shutdown preparation must be registered during initialization.");
            (mShutdownPreparations ??= new List<Action>()).Add(prepare);
        }

        public ShutdownRequest RequestShutdown(Action onSuccessfulShutdown = null)
        {
            if (mCompletingShutdown || State is ArchitectureState.Initializing or ArchitectureState.InitializationFailed ||
                (mTransitioning && !mChangingPauseState)) return ShutdownRequest.Rejected;

            mClosing = true;
            if (!IsLifecycleProtected && !mChangingPauseState)
                return ShutdownRequest.Completed(CompleteShutdown(onSuccessfulShutdown));

            var request = ShutdownRequest.CreateQueued(out var complete);
            (mShutdownRequests ??= new List<(Action<Exception>, Action)>()).Add((complete, onSuccessfulShutdown));
            return request;
        }

        private void DrainShutdownRequests()
        {
            if (IsLifecycleProtected || mTransitioning || mCompletingShutdown || mShutdownRequests == null) return;
            var requests = mShutdownRequests;
            mShutdownRequests = null;
            var error = CompleteShutdown(() =>
            {
                foreach (var request in requests)
                {
                    Exception callbackError = null;
                    try { request.OnSuccess?.Invoke(); }
                    catch (Exception ex) { callbackError = ex; }
                    request.Complete(callbackError);
                }
            });
            if (error != null)
                foreach (var request in requests) request.Complete(error);
        }

        private Exception CompleteShutdown(Action onSuccess)
        {
            mCompletingShutdown = true;
            try
            {
                Shutdown();
                onSuccess?.Invoke();
                return null;
            }
            catch (Exception error) { return error; }
            finally { mCompletingShutdown = false; }
        }

        public void Shutdown()
        {
            if (IsLifecycleProtected)
                throw new InvalidOperationException("Cannot shut down during protected execution or notification. Use RequestShutdown instead.");
            if (mTransitioning) return;
            if (CleanupError != null)
                throw new InvalidOperationException("Architecture cleanup previously failed.", CleanupError);
            if (State == ArchitectureState.Shutdown || State == ArchitectureState.InitializationFailed) return;
            if (State == ArchitectureState.NotInitialized)
            {
                mTypeEventService.Clear();
                State = ArchitectureState.Shutdown;
                return;
            }

            mTransitioning = true;
            mClosing = true;
            var errors = new List<Exception>();
            try
            {
                mTypeEventService.Send(new ArchitectureBeforeShutdownEvent { ArchitectureId = ArchitectureId });
                State = ArchitectureState.Shutting;
                if (mShutdownPreparations != null)
                    foreach (var prepare in mShutdownPreparations) TryCleanup(prepare, errors);
                TryCleanup(OnShutdown, errors);
                TryCleanup(mContainer.DeInitAll, errors);
                var afterShutdown = FinishCleanup(errors, captureAfterShutdown: true);
                if (errors.Count != 0)
                {
                    State = ArchitectureState.ShutdownFailed;
                    CleanupError = new AggregateException("Architecture cleanup failed.", errors);
                    throw CleanupError;
                }
                State = ArchitectureState.Shutdown;
                try { afterShutdown?.Invoke(new ArchitectureAfterShutdownEvent { ArchitectureId = ArchitectureId }); }
                finally { mTypeEventService.Clear(); }
            }
            finally { mTransitioning = false; }
        }

        private Action<ArchitectureAfterShutdownEvent> FinishCleanup(List<Exception> errors, bool captureAfterShutdown = false)
        {
            mShutdownPreparations = null;
            mContainer.Detach(this, errors);
            // 组件清理时的退订已经生效，只保留成功通知所需的订阅。
            var afterShutdown = captureAfterShutdown && errors.Count == 0
                ? mTypeEventService.Capture<ArchitectureAfterShutdownEvent>()
                : null;
            mTypeEventService.Clear();
            TryCleanup(RevokeDomainAccess, errors);
            mContainer.Clear();
            return afterShutdown;
        }

        private static void TryCleanup(Action action, List<Exception> errors)
        {
            try { action(); }
            catch (Exception error) { errors.Add(error); }
        }

        public void Dispose()
        {
            Shutdown();
        }

        #endregion

        #region 子类重写的生命周期方法

        protected virtual void RegisterComponents() { }
        protected virtual IEnumerable<Type> GetAdditionalRequiredContracts() => Array.Empty<Type>();
        protected virtual void OnInit() { }

        protected void Require<TContract>() where TContract : ICanInit
        {
            EnsureRegistering();
            mAdditionalRequired.Add(typeof(TContract));
        }

        protected void OnStartupRollback(Action undo)
        {
            if (State != ArchitectureState.Initializing || mRegistering)
                throw new InvalidOperationException("Startup rollback actions must be registered during initialization.");
            mStartupRollback.Push(undo ?? throw new ArgumentNullException(nameof(undo)));
        }

        protected virtual void OnInitialized()
        {
        }

        protected void RegisterCoreDefaults()
        {
            RegisterModel<IIDModel>(new IDModel());
            RegisterModel<ICarrierModel>(new BaseCarrierModel());
            RegisterModel<ITagModel>(new BaseTagModel());
            RegisterUtility<IMMCUtility>(new MMCUtility());
            RegisterService<IIDService>(new IDService());
            RegisterService<ICarrierService>(new BaseCarrierService());
            RegisterService<ITagService>(new BaseTagService());
        }

        private void BindIdDomains()
        {
            var ids = GetService<IIDService>();
            mIdDomainReservations = new IdDomainReservations(ids, mContainer.Components);
            ids.BindDomainReservations(mIdDomainReservations);
            mIdDomainReservations.BindConsumers();
        }

        private void RevokeDomainAccess()
        {
            mIdDomainReservations?.Revoke();
            mIdDomainReservations = null;
        }

        protected virtual void OnPause()
        {
        }

        protected virtual void OnResume()
        {
        }

        protected virtual void OnShutdown()
        {
        }

        #endregion

        #region 组件注册和获取（保持原有API）

        public void RegisterService<TService>(TService service) where TService : IService => Register(service);
        public void RegisterModel<TModel>(TModel model) where TModel : IModel => Register(model);
        public void RegisterUtility<TUtility>(TUtility utility) where TUtility : IUtility => Register(utility);

        private void Register<T>(T component) where T : ICanInit
        {
            EnsureRegistering();
            mContainer.Register(component);
        }

        private void EnsureRegistering()
        {
            if (!mRegistering)
                throw new InvalidOperationException("Components can only be registered in RegisterComponents.");
        }

        public TService GetService<TService>() where TService : class, IService
        {
            return mContainer.Get<TService>();
        }

        public TModel GetModel<TModel>() where TModel : class, IModel
        {
            return mContainer.Get<TModel>();
        }

        public TUtility GetUtility<TUtility>() where TUtility : class, IUtility
        {
            return mContainer.Get<TUtility>();
        }

        #endregion

        #region 命令和查询（保持原有API）

        public void SendCommand<T>(T command) where T : ICommand
        {
            using var execution = EnterCoreExecution();
            command.Architecture = this;
            ExecuteCommand(command);
        }

        public TResult SendCommand<TResult>(ICommand<TResult> command)
        {
            using var execution = EnterCoreExecution();
            command.Architecture = this;
            return ExecuteCommand(command);
        }

        public TResult SendQuery<TResult>(IQuery<TResult> query)
        {
            using var execution = EnterCoreExecution();
            query.Architecture = this;
            return query.Do();
        }

        #endregion

        #region 事件机制

        public void SendEvent<T>(T e) where T : struct
        {
            if (CanAcceptCoreWork) SendCoreNotification(e);
        }

        // 正常阶段保留宿主经 IArchitecture 实现的转发；排空时只派发已受理操作的本地通知。
        internal static void SendAcceptedCoreNotification<T>(IArchitecture architecture, T e) where T : struct
        {
            if (architecture is Architecture { mClosing: true } owner) owner.SendCoreNotification(e);
            else architecture.SendEvent(e);
        }

        private void SendCoreNotification<T>(T e) where T : struct
        {
            using (new LifecycleScope(this, notification: true)) mTypeEventService.Send(e);
        }

        public IUnRegister RegisterEvent<T>(Action<T> onEvent) where T : struct
        {
            return mTypeEventService.Register(onEvent);
        }

        public void UnregisterEvent<T>(Action<T> onEvent) where T : struct
        {
            mTypeEventService.UnRegister(onEvent);
        }

        #endregion

        #region 私有方法

        private void ExecuteCommand<T>(T command) where T : ICommand
        {
            try
            {
                command.Execute();
            }
            catch (Exception e)
            {
                Debug.LogError($"Command {typeof(T).Name} execution failed: {e.Message}");
                throw;
            }
        }

        private TResult ExecuteCommand<TResult>(ICommand<TResult> command)
        {
            try
            {
                return command.Execute();
            }
            catch (Exception e)
            {
                Debug.LogError($"Command {command.GetType().Name} execution failed: {e.Message}");
                throw;
            }
        }

        #endregion
    }

    #endregion

}