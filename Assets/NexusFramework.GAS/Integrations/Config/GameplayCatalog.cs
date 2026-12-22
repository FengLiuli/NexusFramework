#if NF_CONFIG_PRESETS
using System;
using System.Collections.Generic;
using NexusFramework.Config;
using NexusFramework.DataCarrier;

namespace NexusFramework.GAS.ConfigOnboarding
{
    /// <summary>每种对象选择自己的配置表和转换函数，同名行不会跨表回退。</summary>
    public sealed class GameplayCatalog : IGameplayPresetCatalog
    {
        private readonly PresetCatalog _source;
        private readonly Dictionary<string, Func<string, GameplayPreset>> _readers = new(StringComparer.Ordinal);

        public GameplayCatalog(PresetCatalog source) =>
            _source = source ?? throw new ArgumentNullException(nameof(source));

        public void Map<T>(string typeName, string table, Func<T, GameplayPreset> convert) where T : class, IDataTrait
        {
            if (string.IsNullOrWhiteSpace(typeName)) throw new ArgumentException(nameof(typeName));
            if (string.IsNullOrWhiteSpace(table)) throw new ArgumentException(nameof(table));
            if (convert == null) throw new ArgumentNullException(nameof(convert));
            _readers.Add(typeName, row =>
            {
                if (!PresetKey.TryCreate(table, row, out var key)) return null;
                var definition = _source.Read<T>(key);
                return definition == null ? null : convert(definition);
            });
        }

        public bool TryGet(string typeName, string row, out GameplayPreset preset)
        {
            preset = null;
            if (typeName == null || string.IsNullOrWhiteSpace(row) || !_readers.TryGetValue(typeName, out var read))
                return false;
            preset = read(row);
            return preset != null;
        }
    }
}
#endif
