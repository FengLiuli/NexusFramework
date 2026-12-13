using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NexusFramework.GAS.Models;

namespace NexusFramework.GAS.Config
{
    public class DropdownItem
    {
        public string Text { get; }
        public object Value { get; }

        public DropdownItem(string text, object value)
        {
            Text = text;
            Value = value;
        }
    }

    /// <summary>属性选项按传入的宿主配置实时读取，不缓存架构实例。</summary>
    public static class GeneralGasChoiceHelper
    {
        private static List<DropdownItem> _tags = new();
        private static List<DropdownItem> _effects = new();
        private static List<DropdownItem> _cues = new();
        private static List<DropdownItem> _mmcs = new();

        public static List<DropdownItem> Tags() => _tags;
        public static List<DropdownItem> GameplayEffects() => _effects;
        public static List<DropdownItem> GameplayCues() => _cues;
        public static List<DropdownItem> MmcTypes() => _mmcs;

        // 无宿主时不能猜测当前架构。
        public static List<DropdownItem> AttrSets() => new();
        public static List<DropdownItem> Attrs(int attrSetCode) => new();

        public static List<DropdownItem> AttrSets(ConfigModel model) =>
            Choices(AttributeSets(model).Select(set => set.AttrSetCode));

        public static List<DropdownItem> Attrs(ConfigModel model, int attrSetCode)
        {
            var sets = AttributeSets(model).Where(set => set.AttrSetCode == attrSetCode).Take(2).ToArray();
            return sets.Length == 1 ? Choices(sets[0].Attributes.Select(attr => attr.Code)) : new();
        }

        private static IEnumerable<AttrSetDef> AttributeSets(ConfigModel model) =>
            model == null ? Enumerable.Empty<AttrSetDef>() : model.GetAttributeSetDefinitions()
                .Select(entry => entry.Value).Where(set => set.Attributes != null);

        private static List<DropdownItem> Choices(IEnumerable<int> codes) =>
            codes.Distinct().OrderBy(code => code)
                .Select(code => new DropdownItem(code.ToString(CultureInfo.InvariantCulture), code)).ToList();

        internal static void SetTags(List<DropdownItem> tags) => _tags = tags;
        internal static void SetEffects(List<DropdownItem> effects) => _effects = effects;
        internal static void SetCues(List<DropdownItem> cues) => _cues = cues;
        internal static void SetMmcs(List<DropdownItem> mmcs) => _mmcs = mmcs;

        private static readonly List<Type> _mmcTypes = new();
        internal static void RegisterMmcType(Type mmcType)
        {
            if (!_mmcTypes.Contains(mmcType))
            {
                _mmcTypes.Add(mmcType);
                _mmcs.Add(new DropdownItem(mmcType.Name, mmcType.Name));
            }
        }
    }
}
