using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NexusFramework.Config;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.Models;

namespace NexusFramework.GAS.ConfigOnboarding
{
    /// <summary>已校验的启动定义；不持有 Config 宿主或生成行。</summary>
    public sealed class GasTableConfiguration
    {
        public const string SetTable = "tbgasconfigattributesets";
        public const string AttributeTable = "tbgasconfigattributes";
        public const string AscTable = "tbgasconfigascs";
        public const string SetColumn = "attribute_set_id";

        private readonly AttrSetDef[] mSets;
        private readonly AscConfigData[] mActors;
        private readonly Dictionary<string, int> mActorIds;

        private GasTableConfiguration(AttrSetDef[] sets, AscConfigData[] actors, Dictionary<string, int> actorIds)
        {
            mSets = sets;
            mActors = actors;
            mActorIds = actorIds;
        }

        /// <summary>在登记完所有必需包之后读取；投影只连接项目生成的行类型。</summary>
        public static GasTableConfiguration Read<TSet, TAttribute, TAsc>(TableModel tables,
            Func<TSet, (string Id, int Code)> readSet,
            Func<TAttribute, (string Id, string SetId, int Code, string InitialValue)> readAttribute,
            Func<TAsc, (string Id, string SetId, int Level)> readAsc)
        {
            if (tables == null) throw new ArgumentNullException(nameof(tables));
            if (readSet == null) throw new ArgumentNullException(nameof(readSet));
            if (readAttribute == null) throw new ArgumentNullException(nameof(readAttribute));
            if (readAsc == null) throw new ArgumentNullException(nameof(readAsc));

            var sets = ReadRows<TSet>(tables, SetTable).Select(readSet).OrderBy(row => row.Id, StringComparer.Ordinal).ToArray();
            var attributes = ReadRows<TAttribute>(tables, AttributeTable).Select(readAttribute).OrderBy(row => row.Id, StringComparer.Ordinal);
            var actors = ReadRows<TAsc>(tables, AscTable).Select(readAsc).OrderBy(row => row.Id, StringComparer.Ordinal).ToArray();
            var setIds = new Dictionary<string, int>(StringComparer.Ordinal);
            var setCodes = new HashSet<int>();
            var fields = new Dictionary<int, AttrInitDef>[sets.Length];
            for (var i = 0; i < sets.Length; i++)
            {
                var set = sets[i];
                if (set.Code <= 0 || !setCodes.Add(set.Code))
                    throw InvalidRow(SetTable, set.Id, $"invalid or duplicate set_code {set.Code}");
                setIds.Add(set.Id, i + 1);
                fields[i] = new Dictionary<int, AttrInitDef>();
            }

            foreach (var row in attributes)
            {
                var setId = ResolveSet<TSet>(tables, setIds, AttributeTable, row.Id, row.SetId);
                if (!float.TryParse(row.InitialValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    || float.IsNaN(value) || float.IsInfinity(value))
                    throw InvalidRow(AttributeTable, row.Id, $"invalid initial_value '{row.InitialValue}'");
                if (row.Code <= 0 || !fields[setId - 1].TryAdd(row.Code, new AttrInitDef { Code = row.Code, InitValue = value }))
                    throw InvalidRow(AttributeTable, row.Id, $"invalid or duplicate attribute_code {row.Code} in '{row.SetId}'");
            }

            var ascDefinitions = new AscConfigData[actors.Length];
            var actorIds = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < actors.Length; i++)
            {
                var actor = actors[i];
                var setId = ResolveSet<TSet>(tables, setIds, AscTable, actor.Id, actor.SetId);
                if (actor.Level <= 0) throw InvalidRow(AscTable, actor.Id, $"invalid level {actor.Level}");
                actorIds.Add(actor.Id, i + 1);
                ascDefinitions[i] = new AscConfigData { Level = actor.Level, AttrSetIds = new[] { setId } };
            }

            var setDefinitions = new AttrSetDef[sets.Length];
            for (var i = 0; i < sets.Length; i++)
            {
                if (fields[i].Count == 0)
                    throw InvalidRow(SetTable, sets[i].Id, "no active attribute rows");
                setDefinitions[i] = new AttrSetDef
                {
                    AttrSetCode = sets[i].Code,
                    Attributes = fields[i].Values.OrderBy(field => field.Code).ToArray()
                };
            }
            return new GasTableConfiguration(setDefinitions, ascDefinitions, actorIds);
        }

        /// <summary>返回当前快照的内部编号；不要持久化该编号。</summary>
        public bool TryGetAscId(string rowKey, out int id) => mActorIds.TryGetValue(rowKey, out id);

        /// <summary>从 GAS 宿主的 OnInit 调用，在生产属性集安装之前。禁止事后补装。</summary>
        public void InstallDuringInitialization(GASArchitecture host)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (host.State != ArchitectureState.Initializing)
                throw new InvalidOperationException("Install GAS table definitions from the GAS host's OnInit.");
            var config = host.GetModel<ConfigModel>()
                ?? throw new InvalidOperationException("The GAS configuration model is not available.");

            // 先检查所有内部编号，避免覆盖既有纯 C# 定义或部分安装。
            for (var i = 0; i < mSets.Length; i++)
                if (config.GetAttrSetDef(i + 1).HasValue)
                    throw new InvalidOperationException($"A GAS attribute set already uses config ID {i + 1}.");
            for (var i = 0; i < mActors.Length; i++)
                if (config.GetAscConfig(i + 1).HasValue)
                    throw new InvalidOperationException($"A GAS ASC already uses config ID {i + 1}.");
            for (var i = 0; i < mSets.Length; i++)
            {
                var set = mSets[i];
                set.Attributes = (AttrInitDef[])set.Attributes.Clone();
                config.RegisterAttrSetDef(i + 1, set);
            }
            for (var i = 0; i < mActors.Length; i++)
            {
                var actor = mActors[i];
                actor.AttrSetIds = (int[])actor.AttrSetIds.Clone();
                config.RegisterAscConfig(i + 1, actor);
            }
        }

        private static List<TRow> ReadRows<TRow>(TableModel tables, string table)
        {
            if (!tables.TryGetTable<TRow>(table, out var reader))
                throw new InvalidOperationException($"Missing or incompatible GAS table '{table}'.");
            var rows = new List<TRow>(reader.Count);
            reader.CopyRowsTo(rows);
            return rows;
        }

        private static int ResolveSet<TSet>(TableModel tables, Dictionary<string, int> setIds,
            string sourceTable, string sourceKey, string targetKey)
        {
            if (tables.TryResolveReference<TSet>(sourceTable, sourceKey, SetColumn, SetTable, targetKey, out _)
                && setIds.TryGetValue(targetKey, out var setId)) return setId;
            throw InvalidRow(sourceTable, sourceKey, $"{SetColumn} could not resolve '{SetTable}[{targetKey}]'");
        }

        private static InvalidOperationException InvalidRow(string table, string key, string reason) =>
            new($"Invalid GAS row '{table}[{key}]': {reason}.");
    }
}
