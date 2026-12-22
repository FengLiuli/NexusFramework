using System;
using NexusFramework.GAS.Models;

namespace NexusFramework.GAS.Config
{
    /// <summary>Emberheart 用表创建角色时的启动检查。纯代码宿主可跳过这一入口。</summary>
    public static class RequiredBattleTables
    {
        /// <summary>在新会话中先核对指定角色的直接引用，通过后才批量登记。失败时丢弃本次启动。</summary>
        public static void RegisterRequiredActor(this LubanConfigLoader loader, ConfigModel model, int ascId)
        {
            if (loader == null) throw new ArgumentNullException(nameof(loader));
            if (model == null) throw new ArgumentNullException(nameof(model));
            var tables = loader.Tables ?? throw new InvalidOperationException($"ASC {ascId}: tables not loaded.");
            if (!tables.Tbasc.DataMap.TryGetValue(ascId, out var asc))
                throw new InvalidOperationException($"ASC {ascId}: missing row.");
            foreach (var set in asc.AttrSet ?? Array.Empty<int>())
                if (!tables.TbattributeSet.DataMap.ContainsKey(set))
                    throw new InvalidOperationException($"ASC {ascId}: missing attribute set {set}.");
            foreach (var id in asc.Ability ?? Array.Empty<int>())
            {
                if (!tables.Tbability.DataMap.TryGetValue(id, out var ability))
                    throw new InvalidOperationException($"ASC {ascId}: missing ability {id}.");
                if (ability.Cost > 0 && !tables.TbgameplayEffect.DataMap.ContainsKey(ability.Cost))
                    throw new InvalidOperationException($"ASC {ascId}: ability {id} missing cost effect {ability.Cost}.");
            }
            loader.RegisterAllConfigTo(model);
            if (!model.GetAscConfig(ascId).HasValue)
                throw new InvalidOperationException($"ASC {ascId}: registration failed.");
        }
    }
}
