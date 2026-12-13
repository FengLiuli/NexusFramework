using System;
using NUnit.Framework;
using Unity.Collections;

namespace NexusFramework.GasConfigOfficial.Tests
{
    [Category("PersistentAllocation")]
    public sealed class PersistentAllocationGasTests
    {
        [TestCase(1), TestCase(10)]
        public void ConfigOnly(int rounds) => Sample(rounds, false, tests =>
            tests.MissingReferenceFromExcelReportsMergedRow());

        [TestCase(1, false), TestCase(10, false), TestCase(1, true), TestCase(10, true)]
        public void Attributes(int rounds, bool overlay) => Sample(rounds, true, tests =>
            tests.ExcelPacksDrivePublishedAttributes(overlay, overlay ? 7 : 3, overlay ? 240.5f : 125.5f));

        [TestCase(1, false), TestCase(10, false), TestCase(1, true), TestCase(10, true)]
        public void Timeline(int rounds, bool overlay) => Sample(rounds, true, tests =>
            tests.MergedGrantRunsTimelineEffectAndCue(overlay, overlay ? 48f : 53f));

        private static void Sample(int rounds, bool createsWorld, Action<GasConfigOfficialTests> run)
        {
            // 官方表夹具不直接引用 Entities；World.All 的接口枚举器会抛异常，按索引取快照。
            var world = Type.GetType("Unity.Entities.World, Unity.Entities", throwOnError: true);
            var next = world.GetProperty("NextSequenceNumber");
            var all = world.GetProperty("All").GetValue(null);
            var count = all.GetType().GetProperty("Count");
            var item = all.GetType().GetProperty("Item");
            object[] Snapshot()
            {
                var worlds = new object[(int)count.GetValue(all)];
                for (var i = 0; i < worlds.Length; i++) worlds[i] = item.GetValue(all, new object[] { i });
                return worlds;
            }

            var previous = NativeLeakDetection.Mode;
            try
            {
                NativeLeakDetection.Mode = NativeLeakDetectionMode.EnabledWithStackTrace;
                Assert.That(NativeLeakDetection.Mode, Is.EqualTo(NativeLeakDetectionMode.EnabledWithStackTrace));
                for (var round = 1; round <= rounds; round++)
                {
                    var before = Snapshot();
                    var sequence = (ulong)next.GetValue(null);
                    run(new GasConfigOfficialTests());
                    Assert.That((ulong)next.GetValue(null) > sequence, Is.EqualTo(createsWorld), $"Unexpected World creation in round {round}.");
                    CollectionAssert.AreEquivalent(before, Snapshot(), $"World membership changed in round {round}.");
                }
            }
            finally
            {
                NativeLeakDetection.Mode = previous;
                Assert.That(NativeLeakDetection.Mode, Is.EqualTo(previous));
            }
        }
    }
}
