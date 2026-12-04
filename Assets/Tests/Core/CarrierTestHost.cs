using NexusFramework.DataCarrier;

namespace NexusFramework.Core.Tests
{
    internal static class CarrierTestHost
    {
        internal static CoreTestArchitecture Start(out BaseCarrierService carrier)
        {
            var architecture = new CoreTestArchitecture();
            architecture.Initialize();
            carrier = (BaseCarrierService)architecture.GetService<ICarrierService>();
            return architecture;
        }

        // 只传入创建描述；测试持有的对象从未交给服务存储。
        internal static bool AddFixtureTrait<T>(this ICarrier carrier, int carrierId, T fixture)
            where T : class, IDataTrait => carrier.AddTrait(carrierId, typeof(T), fixture.ToJson());
    }
}
