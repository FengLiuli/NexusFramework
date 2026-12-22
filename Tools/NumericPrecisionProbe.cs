using System;
using NexusFramework.DataCarrier;
using UnityEngine;
using Op = NexusFramework.DataCarrier.CarrierModifierOperation;

public static class NumericPrecisionProbe
{
    [Serializable]
    public struct Sample
    {
        public float Single;
        public double Double;
    }

    public static string Run()
    {
        // 每步写入字段再读取，避免 Mono 用较高精度的中间表达式代替实际存储。
        var slots = new[] { new Sample { Single = 100f, Double = 100d } };
        decimal reference = 100m;
        for (var i = 0; i < 1000; i++)
        {
            slots[0].Single *= 1.001f;
            slots[0].Double *= 1.001d;
            reference *= 1.001m;
        }
        var sample = slots[0];
        var json = JsonUtility.ToJson(sample);
        var copy = JsonUtility.FromJson<Sample>(json);
        for (var i = 0; i < 1000; i++)
        {
            slots[0].Single /= 1.001f;
            slots[0].Double /= 1.001d;
        }
        var restored = slots[0];
        var large = 16777216;
        slots[0].Single = large + 1f;
        slots[0].Double = large + 1d;
        var edge = 99.999999d;
        var start = 90d;
        var each = Math.Min(100, Math.Min(100, start + 20) - 10);
        var last = Math.Min(100, start + 20 - 10);
        var core = new MMCUtility();
        double Evaluate(Op addition)
        {
            var items = new[] { new CarrierModifier(Op.Multiply, 2), new CarrierModifier(addition, 20) };
            if (!core.TryEvaluate(100, items, out var value))
                throw new InvalidOperationException("Core rejected valid modifiers.");
            return value;
        }

        return string.Join("\n",
            $"Unity {Application.unityVersion}; float / double",
            $"Pair bytes: {2 * sizeof(float)} / {2 * sizeof(double)}",
            $"Large increment: {slots[0].Single - large:R} / {slots[0].Double - large:R}",
            $"Multiplication error: {sample.Single - (double)reference:R} / {sample.Double - (double)reference:R}",
            $"Round-trip arithmetic error: {restored.Single - 100d:R} / {restored.Double - 100d:R}",
            $"Upper bound reached: {Math.Min(100f, (float)edge) == 100f} / {Math.Min(100d, edge) == 100d}",
            $"JSON: {json}; additional error: {copy.Single - sample.Single:R} / {copy.Double - sample.Double:R}",
            $"Core FinalAdd / BaseAdd: {Evaluate(Op.FinalAdd)} / {Evaluate(Op.BaseAdd)}",
            $"Per-item / final clamp: {each} / {last}");
    }
}
