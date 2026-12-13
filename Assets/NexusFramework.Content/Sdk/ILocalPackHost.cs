using System;

namespace NexusFramework.ContentPacks.Sdk
{
    public enum ServicePolicy { Reserved, Replaceable, Extensible }
    public enum PackPhase { RegisterService, Mount, Resolve, Start }

    // 只传来源和逻辑键，不向 SDK 暴露容器、生成行或资源句柄类型。
    public sealed class PackStep
    {
        public PackPhase Phase { get; }
        public string BundleId { get; }
        public PackManifest Pack { get; }
        public string ServiceKey { get; }
        public ContentPart Part { get; }

        public PackStep(PackPhase phase, string bundleId, PackManifest pack,
            string serviceKey = null, ContentPart part = null)
        {
            Phase = phase;
            BundleId = bundleId;
            Pack = pack;
            ServiceKey = serviceKey;
            Part = part;
        }
    }

    public interface ILocalPackHost
    {
        // 创建必须无副作用；无须处理的阶段可返回空操作对象。
        IPackOperation Prepare(PackStep step);
    }

    public interface IPackOperation : IDisposable
    {
        // 失败抛异常；即使只完成部分操作，Dispose 也要能撤销。
        void Apply();
    }
}
