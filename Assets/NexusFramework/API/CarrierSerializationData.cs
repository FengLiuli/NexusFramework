using System;

namespace NexusFramework.DataCarrier
{
    [Serializable]
    public class TraitSerializationData
    {
        /// <summary>短名，兼容旧存档。</summary>
        public string typeName;

        /// <summary>程序集限定名，新存档优先使用；旧存档缺此字段时为 null。</summary>
        public string assemblyQualifiedName;

        public string data;

        /// <summary>
        ///     Trait 内运行时 id 引用对应的稳定 key。旧存档缺此字段时为 null。
        /// </summary>
        public IdRefSerializationData[] idRefs;
    }

    /// <summary>Trait 内一处 id 引用的存档形态：只写域名与稳定 key。</summary>
    [Serializable]
    public class IdRefSerializationData
    {
        public string domain;
        public string key;
    }

    [Serializable]
    public class CarrierSerializationData
    {
        /// <summary>稳定的类型键；读档时据此重建类型 id。</summary>
        public string typeKey;

        public TraitSerializationData[] traits;

        /// <summary>归一化后的 Tag 键，按序写入以保证确定性。</summary>
        public string[] tags;
    }

    [Serializable]
    public class CarrierManagerSaveData
    {
        public string[] carriers;
    }
}
