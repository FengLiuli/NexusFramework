using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Luban.SimpleJSON;

[assembly: InternalsVisibleTo("NexusFramework.Config.Addressables")]

namespace NexusFramework.Config
{
    /// <summary>同步读取表数据，不负责注册或保存合并结果。</summary>
    public interface IDataPackDataSource
    {
        /// <summary>读取指定来源和数据名的行数组。缺表返回 CLR <see langword="null"/>，空表返回空数组节点。</summary>
        JSONNode Load(DataPackId packId, string dataName);
    }

    /// <summary>由调用方填充的内存来源。保存输入节点，不保存注册结果。</summary>
    public sealed class MemoryDataPackSource : IDataPackDataSource
    {
        private readonly Dictionary<(DataPackId, string), JSONNode> mTables = new();

        /// <summary>
        /// 设置输入节点；注册期间不得修改节点。使用 CLR <see langword="null"/> 删除输入，
        /// JSON null 节点则作为实际输入保留，由注册判断格式不符。
        /// </summary>
        public void SetTable(DataPackId packId, string dataName, JSONNode rows)
        {
            if (packId.Value == null) throw new ArgumentException("Invalid data pack ID.", nameof(packId));
            if (!DataPackConventions.IsValidTableName(dataName))
                throw new ArgumentException("Invalid data name.", nameof(dataName));

            if (ReferenceEquals(rows, null))
                mTables.Remove((packId, dataName));
            else
                mTables[(packId, dataName)] = rows;
        }

        /// <inheritdoc/>
        public JSONNode Load(DataPackId packId, string dataName) =>
            mTables.TryGetValue((packId, dataName), out var rows) ? rows : null;
    }

    /// <summary>从 Unity Resources 读取 Luban 行 JSON；须在 Unity 主线程调用，不缓存资源或表。</summary>
    public sealed class ResourcesDataPackSource : IDataPackDataSource
    {
        /// <summary>
        /// 读取 <c>Resources/DataPacks/{packId}/{dataName}.json</c>。
        /// 未找到文本资源时返回 CLR <see langword="null"/>；空数组和 JSON null 由注册入口判定。
        /// 标识错误抛出参数异常；不是单一完整 JSON 值时会由注册入口报告加载失败。
        /// </summary>
        public JSONNode Load(DataPackId packId, string dataName)
        {
            DataPackInput.ValidateLocator(packId, dataName);
            var path = $"DataPacks/{packId.Value}/{dataName}";
            var asset = UnityEngine.Resources.Load<UnityEngine.TextAsset>(path);
            return asset == null ? null : DataPackInput.Parse(asset.text, path);
        }
    }

    /// <summary>从宿主指定的本地数据根目录同步读取 Luban 行 JSON；不扫描目录或持有表缓存。</summary>
    public sealed class FileDataPackSource : IDataPackDataSource
    {
        private readonly string mRoot;

        /// <summary>使用指定目录作为数据根；不能为空。宿主负责选择可信目录及其链接指向。</summary>
        public FileDataPackSource(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException("An input directory is required.", nameof(rootDirectory));
            mRoot = Path.GetFullPath(rootDirectory);
        }

        /// <summary>
        /// 读取 <c>{rootDirectory}/{packId}/{dataName}.json</c>；仅缺文件或目录时返回 CLR null。
        /// 严格解码 UTF-8 或由 BOM 指定的 Unicode 编码；权限、其他 I/O 和格式错误由注册入口诊断为加载失败。
        /// </summary>
        public JSONNode Load(DataPackId packId, string dataName)
        {
            DataPackInput.ValidateLocator(packId, dataName);
            var path = Path.Combine(mRoot, packId.Value, dataName + ".json");
            string text;
            try
            {
                text = DataPackInput.ReadFileText(path);
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            return DataPackInput.Parse(text, path);
        }
    }
}
