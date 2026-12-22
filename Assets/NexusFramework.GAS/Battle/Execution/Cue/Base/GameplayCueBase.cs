using Unity.Entities;
using UnityEngine;

namespace NexusFramework.GAS.ECS
{
    public abstract class GameplayCueBase
    {
        private bool _playbackFailed;

        // 只隔离项目表现回调。启用位或实体访问错误仍按执行层错误处理。
        internal bool TryPlayFrame(bool activate, float time)
        {
            if (_playbackFailed) return false;
            try
            {
                if (activate) OnActivate(time);
                else OnTick(time);
                return true;
            }
            catch (System.Exception error)
            {
                _playbackFailed = true;
                ReportFailure(activate ? nameof(OnActivate) : nameof(OnTick), error);
                TryDeactivate(time);
                return false;
            }
        }

        internal void TryDeactivate(float time)
        {
            try { OnDeactivate(time); }
            catch (System.Exception error) { ReportFailure(nameof(OnDeactivate), error); }
        }

        private void ReportFailure(string callback, System.Exception error) =>
            Debug.LogWarning($"[NF.GAS] Cue {GetType().FullName}.{callback} failed: {error.GetBaseException().Message}");

        protected Entity _cueEntity;
        protected Entity _sourceEntity;
        protected CueSourceType _sourceType;
        protected Entity _targetAscEntity;
        protected EntityManager EntityManager;
        protected IGASEntityResolver _entityResolver;
        internal Entity TargetAsc => _targetAscEntity;

        protected GameplayCueBase(EntityManager entityManager)
        {
            EntityManager = entityManager;
        }

        protected GameplayCueBase()
        {
        }

        /// <summary>注入 Entity-GameObject 解析器，应在 InitParameters 之前调用</summary>
        public void SetEntityResolver(IGASEntityResolver resolver)
        {
            _entityResolver = resolver;
        }

        /// <summary>
        /// 获取 _targetAscEntity 对应的 GameObject。
        /// 封装了 null 检查 + 过期检测，子类直接调用此方法即可。
        /// </summary>
        protected GameObject GetTargetAscGameObject()
        {
            if (_entityResolver == null) return null;
            if (_targetAscEntity == Entity.Null) return null;
            return _entityResolver.GetGameObject(_targetAscEntity);
        }

        // 配置工厂通过无参构造创建 Cue，必须绑定当前 World，不能借用默认 World。
        internal void BindWorld(EntityManager manager) => EntityManager = manager;

        public abstract void InitParameters(XParam xParam);

        public virtual void Reset()
        {
        }

        public void SetCueEntity(Entity e)
        {
            _cueEntity = e;
        }

        public void SetSourceEntity(Entity e, CueSourceType sourceType)
        {
            _sourceEntity = e;
            _sourceType = sourceType;
        }

        /// <summary>
        /// 添加Cue到目标ASC
        /// </summary>
        /// <param name="e"></param>
        public void AddToTargetAsc(Entity e)
        {
            if (e != Entity.Null)
            {
                _targetAscEntity = e;
                try { OnAdd(Time.time); }
                catch (System.Exception error)
                {
                    _playbackFailed = true;
                    ReportFailure(nameof(OnAdd), error);
                }
            }
        }

        /// <summary>
        /// cue从目标ASC移除
        /// </summary>
        public void RemoveFromTargetAsc()
        {
            try { OnRemove(Time.time); }
            finally { _targetAscEntity = Entity.Null; }
        }

        /// <summary>
        /// 自定义能否播放cue逻辑
        /// </summary>
        /// <returns></returns>
        protected virtual bool CanPlay()
        {
            return true;
        }

        /// <summary>
        /// 播放Cue
        /// </summary>
        /// <param name="replay"> 是否从头播放 </param>
        public void Play(bool replay = false)
        {
            if (_playbackFailed) return;
            bool allowed;
            try { allowed = CanPlay(); }
            catch (System.Exception error)
            {
                _playbackFailed = true;
                ReportFailure(nameof(CanPlay), error);
                return;
            }
            if (allowed)
            {
                if (replay && !TryReset()) return;
                EntityManager.SetComponentEnabled<ECCuePlayable>(_cueEntity, true);
                if (replay)
                {
                    EntityManager.SetComponentEnabled<ECCuePlaying>(_cueEntity, false);
                }
            }
        }

        internal bool TryReset()
        {
            if (_playbackFailed) return false;
            try { Reset(); return true; }
            catch (System.Exception error)
            {
                _playbackFailed = true;
                ReportFailure(nameof(Reset), error);
                return false;
            }
        }

        /// <summary>
        /// 停止Cue
        /// </summary>
        /// <param name="immediate"> 是否立即停止 </param>
        public void Stop(bool immediate = false)
        {
            EntityManager.SetComponentEnabled<ECCuePlayable>(_cueEntity, false);
        }

        public void StopImmediate() => Stop(true);

        public void KillSelf()
        {
            EntityManager.SetComponentEnabled<ECKillCue>(_cueEntity, true);
        }

        public void RemoveSelf()
        {
            StopImmediate();
            RemoveFromTargetAsc();
        }

        public Entity GetEffectEntity()
        {
            if (_sourceType != CueSourceType.GameplayEffect) return Entity.Null;
            if (_sourceEntity == Entity.Null || !EntityManager.Exists(_sourceEntity)) return Entity.Null;
            return _sourceEntity;
        }

        #region system function

        public virtual void OnAdd(float time)
        {
        }

        public virtual void OnRemove(float time)
        {
        }

        public virtual void OnActivate(float time)
        {
        }

        public virtual void OnDeactivate(float time)
        {
        }

        public virtual void OnTick(float time)
        {
        }

        public virtual void OnDestroy(float time)
        {
        }
        
#if UNITY_EDITOR
        /// <summary>
        ///     编辑器预览Cue效果
        ///     注意：该方法只在编辑器下有效，运行时无效。
        ///     请使用 UNITY_EDITOR 宏来包裹该方法，否则在运行时会导致编译错误。
        /// </summary>
        /// <param name="target"></param>
        /// <param name="frame"></param>
        /// <param name="startFrame"></param>
        /// <param name="endFrame"></param>
        public virtual void OnPreview(GameObject target, int frame, int startFrame, int endFrame)
        {

        }
#endif

        #endregion
    }

    public abstract class GameplayCueBase<T> : GameplayCueBase where T : XParam
    {
        public T Parameter { get; private set; }
        
        public override void InitParameters(XParam xParam)
        {
            if (xParam is T t)
                Parameter = t;
#if UNITY_EDITOR
            else
                Debug.LogError($"Parameter type mismatch: expected {typeof(T)}, but got {xParam.GetType()}");
#endif
        }
    }
}
