using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusFramework.AI
{
    [Serializable]
    public struct FactState
    {
        public int Subject, Key;
        public long MemoryGeneration, Revision;
        public double Value;
    }

    [Serializable]
    public struct PreferenceState
    {
        public int Key;
        public long Revision;
        public double Value;
    }

    public sealed partial class AIService
    {
        /// <summary>为本人的对象记忆报告标量事实。即使数值未变，新报告也更新该键的修订。</summary>
        public bool ReportFact(AgentRef agent, int subject, int key, double value) =>
            subject > 0 && key > 0 && Finite(value) &&
            Enqueue(agent, state => state.ReportFact(subject, key, value));

        /// <summary>设置个体偏好。相同值的重复设置不增加版本。</summary>
        public bool SetPreference(AgentRef agent, int key, double value) =>
            key > 0 && Finite(value) && Enqueue(agent, state => state.SetPreference(key, value));
    }

    internal sealed partial class AgentState
    {
        private readonly SortedDictionary<(int Subject, int Key), FactState> mFacts = new();
        private readonly SortedDictionary<int, PreferenceState> mPreferences = new();

        internal void ReportFact(int subject, int key, double value)
        {
            Remember(subject);
            mFacts.TryGetValue((subject, key), out var old);
            mFacts[(subject, key)] = new FactState
            {
                Subject = subject, Key = key, MemoryGeneration = Memories[subject].Generation,
                Value = value, Revision = checked(old.Revision + 1)
            };
        }

        internal void Forget(int subject)
        {
            if (!Memories.Remove(subject)) return;
            foreach (var key in mFacts.Keys.Where(k => k.Subject == subject).ToArray()) mFacts.Remove(key);
        }

        internal void SetPreference(int key, double value)
        {
            if (mPreferences.TryGetValue(key, out var old) && old.Value == value) return;
            mPreferences[key] = new PreferenceState
            {
                Key = key, Value = value, Revision = checked(old.Revision + 1)
            };
        }

        // 原始输入在批首冻结。未报告的键保留身份，Revision 为零时不能开始计算。
        private bool TryBindRaw(ThoughtInput input, out Binding binding)
        {
            var value = new ThoughtValue { Kind = input.Kind };
            switch (input.Kind)
            {
                case ThoughtInputKind.Position when Memories.TryGetValue(input.Key, out var position):
                    value.Subject = position.Subject;
                    value.MemoryGeneration = position.Generation;
                    value.Revision = position.Revision;
                    value.X = position.X;
                    value.Y = position.Y;
                    break;
                case ThoughtInputKind.Fact when Memories.TryGetValue(input.Subject, out var subject):
                    mFacts.TryGetValue((input.Subject, input.Key), out var fact);
                    value.Subject = subject.Subject;
                    value.MemoryGeneration = subject.Generation;
                    value.Key = input.Key;
                    value.Revision = fact.Revision;
                    value.X = fact.Value;
                    break;
                case ThoughtInputKind.Preference:
                    mPreferences.TryGetValue(input.Key, out var preference);
                    value.Key = input.Key;
                    value.Revision = preference.Revision;
                    value.X = preference.Value;
                    break;
                default:
                    binding = default;
                    return false;
            }
            binding = new Binding(value);
            return true;
        }
    }
}
