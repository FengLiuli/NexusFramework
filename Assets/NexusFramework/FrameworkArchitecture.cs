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
                instance.Init();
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
            var type = typeof(T);
            if (mEventListeners.TryGetValue(type, out var list))
                for (var i = list.Count - 1; i >= 0; i--)
                    try
                    {
                        ((Action<T>)list[i])(e);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"Error handling event {type.Name}: {ex.Message}");
                    }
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
    public abstract class Architecture : IArchitecture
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
            typeof(ICarrierService), typeof(ITagService), typeof(IIdService)
        });
        private readonly List<IdDomainAccess> mDomainAccess = new();
        private string mTagIdDomain = IDService.CoreTagDomain;
        private bool mRegistering;
        private bool mTransitioning;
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
                SendEvent(new ArchitectureBeforeInitEvent { ArchitectureId = ArchitectureId });

                mRegistering = true;
                try { RegisterComponents(); }
                finally { mRegistering = false; }

                foreach (var contract in GetAdditionalRequiredContracts()) mAdditionalRequired.Add(contract);
                mAdditionalRequired.UnionWith(CoreRequired);
                mContainer.FreezeAndValidate(mAdditionalRequired, this);
                BindCoreIdDomains();
                mContainer.InitAll();
                OnInit();
                OnInitialized();
                mStartupRollback.Clear();
                State = ArchitectureState.Initialized;
                SendEvent(new ArchitectureAfterInitEvent { ArchitectureId = ArchitectureId });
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
            if (mTransitioning || State != ArchitectureState.Initialized) return;
            mTransitioning = true;
            try
            {
                SendEvent(new ArchitectureBeforePauseEvent { ArchitectureId = ArchitectureId });
                State = ArchitectureState.Paused;
                OnPause();
            }
            finally { mTransitioning = false; }
        }

        public void Resume()
        {
            if (mTransitioning || State != ArchitectureState.Paused) return;
            mTransitioning = true;
            try
            {
                SendEvent(new ArchitectureBeforeResumeEvent { ArchitectureId = ArchitectureId });
                State = ArchitectureState.Initialized;
                OnResume();
            }
            finally { mTransitioning = false; }
        }

        public void Shutdown()
        {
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
            var errors = new List<Exception>();
            try
            {
                SendEvent(new ArchitectureBeforeShutdownEvent { ArchitectureId = ArchitectureId });
                State = ArchitectureState.Shutting;
                TryCleanup(OnShutdown, errors);
                TryCleanup(mContainer.DeInitAll, errors);
                FinishCleanup(errors);
                if (errors.Count != 0)
                {
                    State = ArchitectureState.ShutdownFailed;
                    CleanupError = new AggregateException("Architecture cleanup failed.", errors);
                    throw CleanupError;
                }
                State = ArchitectureState.Shutdown;
                SendEvent(new ArchitectureAfterShutdownEvent { ArchitectureId = ArchitectureId });
            }
            finally { mTransitioning = false; }
        }

        private void FinishCleanup(List<Exception> errors)
        {
            mContainer.Detach(this, errors);
            mTypeEventService.Clear();
            TryCleanup(RevokeDomainAccess, errors);
            mContainer.Clear();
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
            RegisterService<IIdService>(new IDService());
            RegisterService<ICarrierService>(new BaseCarrierService());
            RegisterService<ITagService>(new BaseTagService());
        }

        protected void UseTagIdDomain(string domain)
        {
            EnsureRegistering();
            if (domain != IDService.CoreTagDomain && domain != IDService.GasTagDomain)
                throw new ArgumentException("Expected a reserved tag domain.", nameof(domain));
            mTagIdDomain = domain;
        }

        private void BindCoreIdDomains()
        {
            var ids = GetService<IIdService>();
            var carrier = GetService<ICarrierService>() as IIdDomainConsumer;
            Grant(carrier, IDService.CarrierTypeDomain);
            Grant(carrier, IDService.CarrierInstanceDomain);
            Grant(GetService<ITagService>() as IIdDomainConsumer, mTagIdDomain);

            void Grant(IIdDomainConsumer consumer, string domain)
            {
                if (consumer == null) return;
                var access = new IdDomainAccess(ids, domain);
                mDomainAccess.Add(access);
                consumer.BindIdDomain(ids, access);
            }
        }

        private void RevokeDomainAccess()
        {
            foreach (var access in mDomainAccess) access.Revoke();
            mDomainAccess.Clear();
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
            command.Architecture = this;
            ExecuteCommand(command);
        }

        public TResult SendCommand<TResult>(ICommand<TResult> command)
        {
            command.Architecture = this;
            return ExecuteCommand(command);
        }

        public TResult SendQuery<TResult>(IQuery<TResult> query)
        {
            query.Architecture = this;
            return query.Do();
        }

        #endregion

        #region 事件机制

        public void SendEvent<T>(T e) where T : struct
        {
            mTypeEventService.Send(e);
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