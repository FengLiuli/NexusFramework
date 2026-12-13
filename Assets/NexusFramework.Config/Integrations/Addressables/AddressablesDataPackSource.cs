using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Luban.SimpleJSON;
using UnityEngine;
using UnityEngine.ResourceManagement;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using IResourceLocator = UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator;

namespace NexusFramework.Config
{
    /// <summary>
    /// 从宿主选定的 Addressables Catalog 预取 Luban 表。构造、预取、读表和释放都在 Unity 主线程调用。
    /// 预取结束后不持有资产句柄；只暂存 Config 注册所需输入，不持有合并状态。
    /// </summary>
    public sealed class AddressablesDataPackSource : IDataPackDataSource, IDisposable
    {
        private readonly int mOwnerThread = Environment.CurrentManagedThreadId;
        private readonly IResourceLocator mLocator;
        private readonly ResourceManager mResources;
        private readonly Func<DataPackId, string, string> mGetAddress;
        private readonly Dictionary<(DataPackId, string), Input> mInputs = new();
        private bool mDisposed;

        /// <summary>
        /// 使用宿主已加载的定位器。默认由 Addressables 的 ResourceManager 读取，
        /// 地址为 <c>DataPacks/{packId}/{dataName}</c>；自定义映射只改变寻址，不改变表名。
        /// </summary>
        public AddressablesDataPackSource(IResourceLocator locator, ResourceManager resourceManager = null,
            Func<DataPackId, string, string> getAddress = null)
        {
            mLocator = locator ?? throw new ArgumentNullException(nameof(locator));
            mResources = resourceManager ?? UnityEngine.AddressableAssets.Addressables.ResourceManager;
            mGetAddress = getAddress ?? DefaultAddress;
        }

        /// <summary>
        /// 预取一个表。相同表合用任务。任务完成表示输入已判定，不代表加载成功；缺表和加载错误由 <see cref="Load"/>
        /// 在注册时分别交给 TableModel 诊断。参数非法、跨线程或已释放时同步抛出异常。
        /// </summary>
        public Task PreloadAsync(DataPackId packId, string dataName)
        {
            EnsureUsable();
            DataPackInput.ValidateLocator(packId, dataName);
            var key = (packId, dataName);
            if (mInputs.TryGetValue(key, out var pending)) return pending.Completion.Task;

            var input = new Input();
            mInputs.Add(key, input);
            try
            {
                BeginPreload(input, packId, dataName);
            }
            catch (Exception error)
            {
                input.Complete(null, error);
            }
            return input.Completion.Task;
        }

        /// <summary>
        /// 读取已就绪输入，不触发 I/O 或同步等待。只有 Catalog 未找到地址才返回 CLR null。
        /// 未预取、未就绪、加载失败或错误格式抛出异常，由注册入口诊断。
        /// </summary>
        public JSONNode Load(DataPackId packId, string dataName)
        {
            EnsureUsable();
            DataPackInput.ValidateLocator(packId, dataName);
            if (!mInputs.TryGetValue((packId, dataName), out var input) || !input.Completion.Task.IsCompleted)
                throw new InvalidOperationException($"Addressables input is not ready for '{packId}:{dataName}'. Await PreloadAsync first.");
            if (input.Error != null)
                throw new InvalidOperationException($"Addressables input '{packId}:{dataName}' failed: {input.Error.Message}", input.Error);
            return input.Rows;
        }

        /// <summary>丢弃暂存行；不会取消资源操作，尚未完成的句柄仍由完成回调释放。</summary>
        public void Dispose()
        {
            if (mDisposed) return;
            EnsureOwnerThread();
            mDisposed = true;
            mInputs.Clear();
        }

        private void BeginPreload(Input input, DataPackId packId, string dataName)
        {
            var address = mGetAddress(packId, dataName);
            // 寻址回调可重入释放；尚未持有句柄时不再启动新的请求。
            if (mDisposed)
            {
                input.Complete(null, null);
                return;
            }
            if (string.IsNullOrWhiteSpace(address)) throw new InvalidOperationException("The address mapping returned no address.");
            var location = Locate(address);
            if (mDisposed || location == null)
            {
                input.Complete(null, null);
                return;
            }

            // Addressables 1.22.3 在 Provider 缺失且依赖失败时可能无法完成父操作。
            var provider = mResources.GetResourceProvider(typeof(TextAsset), location);
            if (mDisposed)
            {
                input.Complete(null, null);
                return;
            }
            if (provider == null) throw new InvalidOperationException($"No TextAsset provider is registered for '{address}'.");

            var handle = mResources.ProvideResource<TextAsset>(location);
            if (handle.IsDone) CompleteAsset(input, address, handle);
            else handle.Completed += completed => CompleteAsset(input, address, completed);
        }

        private IResourceLocation Locate(string address)
        {
            // 先查询所有类型，避免把存在但类型错误的条目当成缺表。
            if (!mLocator.Locate(address, null, out var locations) || locations == null || locations.Count == 0) return null;
            if (locations.Count != 1)
                throw new InvalidOperationException($"Address '{address}' resolves to {locations.Count} locations; a single TextAsset is required.");
            var location = locations[0];
            if (location == null || location.ResourceType == null || !typeof(TextAsset).IsAssignableFrom(location.ResourceType))
                throw new InvalidOperationException($"Address '{address}' is not a TextAsset.");
            return location;
        }

        private void CompleteAsset(Input input, string address, AsyncOperationHandle<TextAsset> handle)
        {
            string text = null;
            Exception failure = null;
            try
            {
                if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                    failure = new InvalidOperationException($"Could not load TextAsset at '{address}'.", handle.OperationException);
                else if (!mDisposed)
                    text = handle.Result.text;
            }
            catch (Exception error) { failure = error; }
            finally
            {
                try { if (handle.IsValid()) mResources.Release(handle); }
                catch (Exception error) { failure ??= error; }
            }

            // 先复制文本再释放句柄；即使文本不是 JSON，也不会遗留资产引用。
            JSONNode rows = null;
            if (!mDisposed && failure == null)
            {
                try { rows = DataPackInput.Parse(text, address); }
                catch (Exception error) { failure = error; }
            }
            input.Complete(mDisposed ? null : rows, mDisposed ? null : failure);
        }

        private void EnsureUsable()
        {
            EnsureOwnerThread();
            if (mDisposed) throw new ObjectDisposedException(nameof(AddressablesDataPackSource));
        }

        private void EnsureOwnerThread()
        {
            if (Environment.CurrentManagedThreadId != mOwnerThread)
                throw new InvalidOperationException("Addressables data sources must be used on their Unity owner thread.");
        }

        private static string DefaultAddress(DataPackId packId, string dataName) => $"DataPacks/{packId.Value}/{dataName}";

        private sealed class Input
        {
            internal readonly TaskCompletionSource<bool> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal JSONNode Rows;
            internal Exception Error;

            internal void Complete(JSONNode rows, Exception error)
            {
                Rows = rows;
                Error = error;
                Completion.SetResult(true);
            }
        }
    }
}
