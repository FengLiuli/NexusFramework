using System;
using UnityEngine;

namespace NexusFramework.DataCarrier
{
    /// <summary>由无状态结构体声明稳定域名。标记类型本身不参与发号或域授权。</summary>
    public interface IIdRefDomain
    {
        string Name { get; }
    }

    // 只供载体存档读写直接字段的装箱副本。业务代码不能隐式混用不同域的编号。
    internal interface IIdRefField
    {
        string Domain { get; }
        int Id { get; set; }
    }

    /// <summary>
    /// 当前会话的定义引用。值 0 表示无引用。托管载体按字段名、域和键保存直接字段。
    /// 不验证外部传入的裸编号属于哪个会话。手工 IIdRefTrait 仍接管整个 Trait。
    /// </summary>
    [Serializable]
    public struct IdRef<TDomain> : IIdRefField where TDomain : struct, IIdRefDomain
    {
        [SerializeField] private int id;

        public IdRef(int id) => this.id = id;
        public int Id => id;
        public static string Domain => default(TDomain).Name;

        string IIdRefField.Domain => Domain;
        int IIdRefField.Id { get => id; set => id = value; }
    }
}
