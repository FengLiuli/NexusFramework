using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusFramework.AI
{
    /// <summary>由外部来源成对提供的一条考虑因素需求与一个开始操作。Key 为项目行为键。</summary>
    public class BehaviorDefinition
    {
        public int Key { get; }
        public int Consideration { get; }
        public int Utility { get; }
        public IReadOnlyList<ThoughtInput> Inputs { get; }
        public int Target { get; }
        public int Parameter { get; }
        public double Attention { get; }

        public BehaviorDefinition(int key, int consideration, int utility, ThoughtInput[] inputs,
            int target = 0, int parameter = 0, double attention = 1)
        {
            if (key <= 0) throw new ArgumentOutOfRangeException(nameof(key));
            if (consideration <= 0) throw new ArgumentOutOfRangeException(nameof(consideration));
            if (utility <= 0) throw new ArgumentOutOfRangeException(nameof(utility));
            if (target < 0) throw new ArgumentOutOfRangeException(nameof(target));
            if (!AIService.Finite(attention) || attention < 0) throw new ArgumentOutOfRangeException(nameof(attention));
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            var copy = (ThoughtInput[])inputs.Clone();
            foreach (var input in copy)
                if (!input.ValidFor(ThoughtStage.Consideration, 0)) throw new ArgumentException(nameof(inputs));
            Inputs = Array.AsReadOnly(copy);
            (Key, Consideration, Utility, Target, Parameter, Attention) =
                (key, consideration, utility, target, parameter, attention);
        }
    }

    /// <summary>专属声明的撤下凭据。来源和操作使用独立于手工正键的负键空间。</summary>
    public sealed class BehaviorLease
    {
        private readonly AIService mOwner;
        public AgentRef Agent { get; }
        public int Operation { get; }
        public int Source => Operation;
        public bool IsPublished => mOwner.HasProvidedOperation(Agent, Operation);

        internal BehaviorLease(AIService owner, AgentRef agent, int operation) =>
            (mOwner, Agent, Operation) = (owner, agent, operation);

        public bool Withdraw() => mOwner.WithdrawProvided(Agent, Operation);
    }

    public sealed partial class AIService
    {
        // 服务与 World 同寿命。跨挂载也不重复分配，以免旧组配置命中新声明。
        private int mNextProvided = int.MinValue;

        public bool IsHostedBy(IArchitecture host) =>
            host != null && ReferenceEquals(mStore.Architecture, host) && Active;

        public bool IsAttached(AgentRef agent) => PublishedAgent(agent) != null;

        internal bool HasProvidedOperation(AgentRef agent, int operation) =>
            operation < 0 && PublishedAgent(agent)?.Demands.Any(item => item.Spec.Operation == operation) == true;

        private bool CanReferenceOperation(AgentRef agent, int operation) =>
            operation > 0 || HasProvidedOperation(agent, operation);

        /// <summary>同一命令建立专属来源与操作。由提供者保存返回的凭据，负责在来源消失时撤下。</summary>
        public bool TryProvideBehavior(AgentRef agent, BehaviorDefinition definition, out BehaviorLease lease)
        {
            lease = null;
            if (definition == null || mNextProvided == 0) return false;
            var key = mNextProvided;
            if (!Enqueue(agent, state =>
            {
                state.Demands.Add(key, new Demand(key, ThoughtStage.Consideration, definition.Consideration,
                    0, 0, definition.Attention, definition.Inputs.ToArray()));
                state.DeclareCandidate(new Demand(new SourceSpec
                {
                    Operation = key, Stage = ThoughtStage.Utility, Definition = definition.Utility,
                    Target = definition.Target, Parameter = definition.Parameter, Attention = definition.Attention,
                    Allowed = true, Change = ActionChange.Start(definition.Key).Spec
                }, new[] { ThoughtInput.Result(key) }));
            })) return false;
            mNextProvided++;
            lease = new BehaviorLease(this, agent, key);
            return true;
        }

        internal bool WithdrawProvided(AgentRef agent, int key) =>
            key < 0 && Enqueue(agent, state => state.WithdrawProvided(key));
    }

    internal sealed partial class AgentState
    {
        internal bool HasOperationKey(int key) => key > 0 || CandidateDemands.ContainsKey(key);

        internal void WithdrawProvided(int key)
        {
            if (!CandidateDemands.Remove(key)) return;
            Demands.Remove(key);
            foreach (var group in mGroups.Values)
                if (group.Includes(key) && group.Scope.Group != 0)
                    group.Operations = group.Operations.Where(k => k != key).ToArray();
            mConflicts.RemoveWhere(pair => pair.First == key || pair.Second == key);
            foreach (var rule in mActivityRules.Keys.Where(rule => rule.Operation == key).ToArray())
                mActivityRules.Remove(rule);
        }
    }
}
