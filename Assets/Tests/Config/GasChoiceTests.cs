using System;
using System.Linq;
using NexusFramework.GAS.Services;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using static NexusFramework.GAS.Config.GeneralGasChoiceHelper;

namespace NexusFramework.GAS.Tests.Config
{
    public class GasChoiceTests
    {
        private static AttrSetDef Set(int code, params int[] attrs) => new()
        {
            AttrSetCode = code,
            Attributes = attrs.Select(id => new AttrInitDef { Code = id }).ToArray()
        };

        [Test]
        public void ChoicesUseRuntimeCodesAndFollowHostLifetime()
        {
            var first = new ConfigModel();
            var second = new ConfigModel();
            first.RegisterAttrSetDef(91, Set(7, 8, 2));
            first.RegisterAttrSetDef(92, Set(1, 3));
            second.RegisterAttrSetDef(91, Set(7, 4));
            Assert.That(AttrSets(first).Select(item => item.Value), Is.EqualTo(new[] { 1, 7 }));
            Assert.That(Attrs(first, 7).Select(item => item.Value), Is.EqualTo(new[] { 2, 8 }));
            Assert.That(Attrs(first, 91), Is.Empty);
            Assert.That(Attrs(7), Is.Empty);
            Assert.That(AttrSets(), Is.Empty);
            first.RegisterAttrSetDef(91, Set(7, 6));
            Assert.That(Attrs(first, 7).Single().Text, Is.EqualTo("6"));
            first.Deinit();
            Assert.That(AttrSets(first), Is.Empty);
            Assert.That(Attrs(first, 7), Is.Empty);
            Assert.That(Attrs(second, 7).Single().Value, Is.EqualTo(4));
        }

        [Test]
        public void AmbiguousSetDoesNotMergeAttributes()
        {
            var model = new ConfigModel();
            model.RegisterAttrSetDef(1, Set(7, 2));
            model.RegisterAttrSetDef(2, Set(7, 3));
            Assert.That(Attrs(model, 7), Is.Empty);
        }

        private abstract class AliasCue : CueLog { }
        private abstract class OtherCue : CueLog { }
        private class Left { public class Param : XParamString { } }
        private class Right { public class Param : XParamString { } }

        [Test]
        public void CueAliasesKeepExactParameterTypesAndRejectAmbiguousLookup()
        {
            const string left = "tests.gas.choice.left";
            const string right = "tests.gas.choice.right";
            using var registry = new CueHelper.Registry();
            registry.Register(left, typeof(AliasCue), typeof(Left.Param));
            registry.Register(right, typeof(AliasCue), typeof(Right.Param));
            Assert.That(CueHelper.GetCueLogicParamType(left), Is.EqualTo(typeof(Left.Param)));
            Assert.That(CueHelper.GetCueLogicParamType(right), Is.EqualTo(typeof(Right.Param)));
            Assert.That(CueHelper.GetCueLogicParamType(typeof(AliasCue)), Is.Null);
            Assert.That(registry.GetCueLogicParamType(typeof(AliasCue)), Is.Null);
            Assert.Throws<InvalidOperationException>(() => registry.Register(left, typeof(OtherCue), typeof(Left.Param)));
            Assert.That(registry.GetCueType(left), Is.EqualTo(typeof(AliasCue)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CueServicesReleaseOnlyTheirOwnNames(bool closeFirst)
        {
            const string name = "tests.gas.choice.shared";
            const string alias = "tests.gas.choice.alias";
            var first = new CueService();
            var second = new CueService();
            try
            {
                first.RegisterCueType<AliasCue>(name, typeof(Left.Param));
                first.RegisterCueType<AliasCue>(alias, typeof(Left.Param));
                second.RegisterCueType(name, typeof(OtherCue), typeof(Right.Param));
                Assert.That(first.CueTypes.GetCueType(name), Is.EqualTo(typeof(AliasCue)));
                Assert.That(second.CueTypes.GetCueType(name), Is.EqualTo(typeof(OtherCue)));
                Assert.That(second.CueTypes.GetCueType(alias), Is.Null);
                Assert.That(CueHelper.GetCueType(alias), Is.EqualTo(typeof(AliasCue)));
                Assert.That(CueHelper.GetCueType(name), Is.Null);
                Assert.That(CueHelper.GetCueLogicParamType(name), Is.Null);
                Assert.That(CueHelper.GetCueTypeNames(), Does.Not.Contain(name));
                Assert.That(CueHelper.TryCreateCue(name, null), Is.Null);
                var closed = closeFirst ? first : second;
                var live = closeFirst ? second : first;
                ((ICanInit)closed).Deinit();
                Assert.That(closed.CueTypes.GetCueTypeNames(), Is.Empty);
                Assert.Throws<ObjectDisposedException>(() => closed.RegisterCueType<AliasCue>(name, typeof(Left.Param)));
                Assert.That(CueHelper.GetCueType(name), Is.EqualTo(closeFirst ? typeof(OtherCue) : typeof(AliasCue)));
                Assert.That(CueHelper.GetCueLogicParamType(name), Is.EqualTo(closeFirst ? typeof(Right.Param) : typeof(Left.Param)));
                Assert.That(CueHelper.GetCueType(alias), Is.EqualTo(live.CueTypes.GetCueType(alias)));
            }
            finally
            {
                ((ICanInit)first).Deinit();
                ((ICanInit)second).Deinit();
            }
            Assert.That(CueHelper.GetCueType(name), Is.Null);
            Assert.That(CueHelper.GetCueType(alias), Is.Null);
            Assert.That(CueHelper.GetCueLogicParamType(typeof(AliasCue)), Is.Null);
        }

        [Test]
        public void SameLogicRequiresMatchingParametersAcrossHosts()
        {
            const string key = "tests.gas.choice.same";
            using var first = new CueHelper.Registry();
            first.Register(key, typeof(AliasCue), typeof(Left.Param));
            using (var second = new CueHelper.Registry())
            {
                second.Register(key, typeof(AliasCue), typeof(Left.Param));
                Assert.That(CueHelper.GetCueTypeNames().Count(name => name == key), Is.EqualTo(1));
            }
            using var third = new CueHelper.Registry();
            third.Register(key, typeof(AliasCue), typeof(Right.Param));
            Assert.That(first.GetCueLogicParamType(typeof(AliasCue)), Is.EqualTo(typeof(Left.Param)));
            Assert.That(third.GetCueLogicParamType(key), Is.EqualTo(typeof(Right.Param)));
            Assert.That(CueHelper.GetCueType(key), Is.Null);
            Assert.That(CueHelper.CreateCueParameter(key), Is.Null);
            Assert.That(CueHelper.GetCueLogicParamType(typeof(AliasCue)), Is.Null);
        }
    }
}
