using System;

namespace NexusFramework
{
    /// <summary>只接收表现输入。持续效果按当前值更新，解绑时释放本处理器持有的资源。</summary>
    public interface ICueHandler<T> where T : struct
    {
        void Present(T cue);
        void Clear();
    }

    /// <summary>
    /// 单线程下一个对象的一条表现通道。一次性输入不缓存。
    /// 持续表现由调用方提供当前状态，在绑定和 Refresh 时读取。
    /// </summary>
    public sealed class CueBinding<T> : IDisposable where T : struct
    {
        private Func<T> readCurrent;
        private ICueHandler<T> handler;
        private bool disposed;

        public CueBinding(Func<T> readCurrent = null) => this.readCurrent = readCurrent;

        /// <summary>同一实例重复绑定无操作，替换时先清理原处理器。</summary>
        public void Bind(ICueHandler<T> next)
        {
            if (disposed) throw new ObjectDisposedException(nameof(CueBinding<T>));
            if (next == null) throw new ArgumentNullException(nameof(next));
            if (ReferenceEquals(handler, next)) return;
            Detach();
            // 旧处理器的清理回调可能已关闭或重新绑定通道。
            if (disposed || handler != null) return;
            handler = next;
            Refresh();
        }

        /// <summary>旧视图延迟退出不会解绑它的替代者。</summary>
        public void Unbind(ICueHandler<T> owner)
        {
            if (ReferenceEquals(handler, owner)) Detach();
        }

        /// <summary>可直接登记为结构体事件的监听者。无接收者时丢弃。</summary>
        public void Present(T cue)
        {
            var target = handler;
            if (target == null) return;
            try { target.Present(cue); }
            catch (Exception error) { Report(target, nameof(Present), error); }
        }

        /// <summary>重读当前表现，不重放事件，不结算玩法。</summary>
        public void Refresh()
        {
            var target = handler;
            if (target == null || readCurrent == null) return;
            T current;
            try { current = readCurrent(); }
            catch (Exception error) { Report(target, nameof(Refresh), error); return; }
            if (ReferenceEquals(handler, target)) Present(current);
        }

        private void Detach()
        {
            var previous = handler;
            handler = null;
            if (previous == null) return;
            try { previous.Clear(); }
            catch (Exception error) { Report(previous, nameof(ICueHandler<T>.Clear), error); }
        }

        private static void Report(ICueHandler<T> target, string action, Exception error) =>
            TypeEventService.ReportCallbackError($"cue {typeof(T).Name} on {target.GetType().Name}.{action}", error);

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            readCurrent = null;
            Detach();
        }
    }
}
