using System;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.Identity;

namespace NexusFramework.AI.Samples
{
    /// <summary>在 Unity 主线程调用 Run。仅用公开接口，返回独立宿主关闭前保存的快照。</summary>
    public static class QuickStart
    {
        private const string UnitType = "sample:scout";
        private const int Self = 1, Cover = 2, Weight = 3;
        private const int DistanceSource = 11, CostSource = 12, MoveToCover = 42;
        private const int DistanceRule = 100, CostRule = 200, UtilityRule = 300;

        public static AgentSnapshot Run()
        {
            using var host = new SampleHost();
            host.Initialize();
            Require(host.Store.RegisterType(UnitType) > 0, "Could not register the scout type.");
            var ai = new AIService(host.Store, Compute, capacity: 4);
            Require(host.Runtime.TryBeginFrame(), "Could not open the first ECS frame.");

            // 创建和挂载可以共用同一批次的待定引用。发布后才能取得本次挂载的身份。
            var pending = new CarrierPendingReference();
            var created = host.Apply(CarrierOperation.CreateCarrier(UnitType, pending), AIService.Attach(pending));
            int id = created.Results[0].CarrierId;
            Require(ai.TryRead(id, out var attached), "The scout was not published.");
            var agent = attached.Agent;

            // Self 和 Cover 是本人记忆中的对象键。项目提供位置、偏好及三条计算规则。
            Require(ai.Report(agent, Self, 0, 0) && ai.Report(agent, Cover, 6, 8) &&
                    ai.SetPreference(agent, Weight, 2), "Could not report the inputs.");
            Require(ai.Declare(agent, DistanceSource, ThoughtStage.Consideration, DistanceRule,
                new[] { ThoughtInput.Position(Self), ThoughtInput.Position(Cover) }), "Distance was rejected.");
            Require(ai.Declare(agent, CostSource, ThoughtStage.Valuation, CostRule,
                new[] { ThoughtInput.Result(DistanceSource), ThoughtInput.Preference(Weight) }), "Cost was rejected.");
            Require(ai.DeclareCandidate(agent, MoveToCover, UtilityRule,
                new[] { ThoughtInput.Result(CostSource) }, target: Cover), "The move was rejected.");
            Require(ai.Grant(agent, 4), "Could not grant the budget.");

            // 下游还没有自己的首答，各阶段需要依次在下一个批首竞争算力。
            host.Advance(); // 距离 10
            host.Advance(); // 代价 20
            host.Advance(); // 净效用 80
            host.Advance(); // Global 选中操作 42

            var cursor = default(IntentCursor);
            Require(ai.TryPullIntent(agent, ref cursor, out var intent), "No move was published.");

            // 示例模拟游戏已完成移动。真实项目应等执行方给出结果，再按原意图回报。
            Require(ai.ReportFeedback(agent, intent, succeeded: true), "The report was rejected.");
            host.Advance();
            Require(ai.TryRead(id, out var final), "The final snapshot was not published.");
            Require(final.TryGetFeedback(intent.Sequence, out var report) &&
                    report.Status == FeedbackStatus.Succeeded, "The result is still unknown.");

            host.Apply(CarrierOperation.DestroyCarrier(id));
            return final;
        }

        private static void Compute(ThoughtBatch batch)
        {
            foreach (var offer in batch.Offers)
            {
                Require(batch.TryStart(offer, out var work), "Could not start the offered work.");
                var inputs = work.Inputs;
                double value;
                switch (work.Definition)
                {
                    case DistanceRule:
                        double dx = inputs[1].X - inputs[0].X;
                        double dy = inputs[1].Y - inputs[0].Y;
                        value = Math.Sqrt(dx * dx + dy * dy);
                        break;
                    case CostRule:
                        value = inputs[0].Value * inputs[1].Value;
                        break;
                    case UtilityRule:
                        value = 100 - inputs[0].Value;
                        break;
                    default:
                        throw new InvalidOperationException("Unknown sample rule.");
                }
                Require(batch.Complete(work.Ticket, value) == ThoughtReceipt.Accepted, "The result was rejected.");
            }
        }

        private sealed class SampleHost : Architecture
        {
            public override string ArchitectureType => "ai-quick-start";
            internal readonly ECSRuntimeService Runtime = new();
            internal readonly ECSCarrierService Store;

            internal SampleHost() => Store = new ECSCarrierService(Runtime);

            protected override void RegisterComponents()
            {
                RegisterService(Runtime);
                RegisterService<ICarrierService>(Store);
                RegisterService<ITagService>(new ECSTagService(Runtime));
                RegisterService<IIDService>(new IDService());
                RegisterModel<IIDModel>(new IDModel());
                RegisterUtility<IMMCUtility>(new MMCUtility());
            }

            internal void Advance()
            {
                Runtime.EndFrame();
                QuickStart.Require(Runtime.TryBeginFrame(), "Could not open the next ECS frame.");
            }

            internal CarrierBatchReceipt Apply(params CarrierOperation[] operations)
            {
                var request = Store.Submit(operations);
                QuickStart.Require(request.State == CarrierBatchState.Queued, "The carrier batch was rejected.");
                Advance();
                var receipt = request.Receipt;
                if (!receipt.IsCompleted || receipt.Error != null)
                    throw new InvalidOperationException("The carrier batch did not publish.", receipt.Error);
                foreach (var result in receipt.Results)
                    QuickStart.Require(result.Success, $"Carrier operation failed with {result.Status}.");
                return receipt;
            }
        }

        private static void Require(bool accepted, string message)
        {
            if (!accepted) throw new InvalidOperationException(message);
        }
    }
}
