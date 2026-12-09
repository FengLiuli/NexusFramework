using NexusFramework;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Models;
using Unity.Collections;
using Unity.Entities;
using GameplayCueConfig = NexusFramework.GAS.Config.GameplayCueConfig;
using MMCConfig = NexusFramework.GAS.Config.MMCConfig;

namespace NexusFramework.GAS.Tests
{
    /// <summary>
    /// 测试用配置加载器——LoadRaw 返回空，Parse 方法直接返回预置测试数据。
    /// 测试通过 ConfigModel.PopulateTestData 批量注册。
    /// </summary>
    public class MockConfigLoader : IConfigLoader
    {
        public bool Initialized { get; set; }

        void ICanInit.Init() => Initialized = true;
        void ICanInit.Deinit() => Initialized = false;

        public string LoadRaw(string fullPath) => null;

        public GameplayEffectComponentConfig[] ParseGameplayEffect(string json) => null;
        public AbilityComponentConfig[] ParseAbility(string json) => null;
        public GameplayCueConfig ParseGameplayCue(string json) => default;
        public MMCConfig ParseMmc(string json) => default;
        public TagHierarchyData ParseTagHierarchy(string json) => default;
        public AscConfigData? GetAscConfig(int ascId) => null;
        public AttrSetDef? GetAttrSetDef(int attrSetId) => null;
        public XParamTimeline GetTimelineAbilityParam(int id) => null;

        /// <summary>将测试数据注册到 ConfigModel</summary>
        public static void Populate(ConfigModel model)
        {
            // 瞬时 GE
            model.RegisterEffect(1, new GameplayEffectComponentConfig[]
            {
                new TestModConfig(attrSetCode: 1, attrCode: 1, magnitude: 10f)
            });

            // 持续 GE
            model.RegisterEffect(2, new GameplayEffectComponentConfig[]
            {
                new TestDurationConfig(duration: 50),
                new TestModConfig(attrSetCode: 1, attrCode: 1, magnitude: 10f)
            });

            // 可堆叠持续 GE
            model.RegisterEffect(3, new GameplayEffectComponentConfig[]
            {
                new TestDurationConfig(duration: 100),
                new TestStackingConfig(stackingCode: 100, limitCount: 3),
                new TestModConfig(attrSetCode: 1, attrCode: 1, magnitude: 5f)
            });

            // 需求标签 GE
            model.RegisterEffect(10, new GameplayEffectComponentConfig[]
            {
                new TestDurationConfig(duration: 50),
                new TestTagRequireConfig(allTags: new[] { 10 }, anyTags: null, noneTags: null)
            });

            // 免疫标签 GE
            model.RegisterEffect(11, new GameplayEffectComponentConfig[]
            {
                new TestDurationConfig(duration: 50),
                new TestTagImmuneConfig(allTags: new[] { 20 }, anyTags: null, noneTags: null)
            });

            // 授予标签 GE
            model.RegisterEffect(12, new GameplayEffectComponentConfig[]
            {
                new TestDurationConfig(duration: 50),
                new TestGrantedTagConfig(tags: new[] { 10 })
            });

            // Cue GE
            model.RegisterEffect(20, new GameplayEffectComponentConfig[]
            {
                new TestDurationConfig(duration: 50),
                new TestCueConfig()
            });

            // 空能力
            model.RegisterAbility(1, new AbilityComponentConfig[]
            {
                new TestAbilityLogicConfig()
            });

            // 标签层级：点分路径表达父子关系。
            // 每级都需独立一行，EcsTagService 按此推导父链并烘焙 SingletonGameplayTagMap。
            model.RegisterTagHierarchy(new TagHierarchyData
            {
                Tags = new[]
                {
                    new TagNode { Code = 1, Name = "Faction" },
                    new TagNode { Code = 11, Name = "Faction.Player" },
                    new TagNode { Code = 12, Name = "Faction.Enemy" },
                    new TagNode { Code = 2, Name = "State" },
                    new TagNode { Code = 21, Name = "State.Stunned" },
                    new TagNode { Code = 22, Name = "State.Burning" }
                }
            });
        }
    }

    // ── 测试用配置子类 ──

    internal class TestDurationConfig : GameplayEffectComponentConfig
    {
        private readonly int _duration;
        public TestDurationConfig(int duration) { _duration = duration; }
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            entityManager.AddComponent<CDuration>(ge);
            entityManager.SetComponentData(ge, new CDuration { duration = _duration, timeUnit = TimeUnit.Frame, active = false });
        }
    }

    internal class TestModConfig : GameplayEffectComponentConfig
    {
        private readonly int _attrSetCode, _attrCode;
        private readonly float _magnitude;
        public TestModConfig(int attrSetCode, int attrCode, float magnitude) { _attrSetCode = attrSetCode; _attrCode = attrCode; _magnitude = magnitude; }
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            entityManager.AddComponent<MCModifiers>(ge);
            entityManager.SetComponentData(ge, new MCModifiers(new EffectModifier[] { new EffectModifier { AttrSetCode = _attrSetCode, AttrCode = _attrCode, Operation = GEOperation.Add, Magnitude = _magnitude } }));
        }
    }

    internal class TestStackingConfig : GameplayEffectComponentConfig
    {
        private readonly int _stackingCode, _limitCount;
        public TestStackingConfig(int stackingCode, int limitCount) { _stackingCode = stackingCode; _limitCount = limitCount; }
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            entityManager.AddComponent<CStacking>(ge);
            entityManager.SetComponentData(ge, new CStacking { StackType = EffectStackType.AggregateByTarget, StackingCode = _stackingCode, LimitCount = _limitCount, overflowEffects = new NativeArray<Entity>(0, Allocator.Persistent) });
        }
    }

    internal class TestTagRequireConfig : GameplayEffectComponentConfig
    {
        private readonly int[] _all, _any, _none;
        public TestTagRequireConfig(int[] allTags, int[] anyTags, int[] noneTags) { _all = allTags ?? new int[0]; _any = anyTags ?? new int[0]; _none = noneTags ?? new int[0]; }
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            entityManager.AddComponent<CApplicationRequiredTags>(ge);
            entityManager.SetComponentData(ge, new CApplicationRequiredTags { requirement = new TagRequirementData { all = new NativeArray<int>(_all, Allocator.Persistent), any = new NativeArray<int>(_any, Allocator.Persistent), none = new NativeArray<int>(_none, Allocator.Persistent) } });
        }
    }

    internal class TestTagImmuneConfig : GameplayEffectComponentConfig
    {
        private readonly int[] _all, _any, _none;
        public TestTagImmuneConfig(int[] allTags, int[] anyTags, int[] noneTags) { _all = allTags ?? new int[0]; _any = anyTags ?? new int[0]; _none = noneTags ?? new int[0]; }
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            entityManager.AddComponent<CEffectImmunityTags>(ge);
            entityManager.SetComponentData(ge, new CEffectImmunityTags { requirement = new TagRequirementData { all = new NativeArray<int>(_all, Allocator.Persistent), any = new NativeArray<int>(_any, Allocator.Persistent), none = new NativeArray<int>(_none, Allocator.Persistent) } });
        }
    }

    internal class TestGrantedTagConfig : GameplayEffectComponentConfig
    {
        private readonly int[] _tags;
        public TestGrantedTagConfig(int[] tags) { _tags = tags ?? new int[0]; }
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            entityManager.AddComponent<CEffectGrantedTags>(ge);
            entityManager.SetComponentData(ge, new CEffectGrantedTags { tags = new NativeArray<int>(_tags, Allocator.Persistent) });
        }
    }

    internal class TestCueConfig : GameplayEffectComponentConfig
    {
        public override void LoadToGameplayEffectEntity(EntityManager entityManager, Entity ge)
        {
            var cueEntity = entityManager.CreateEntity();
            entityManager.AddComponent<ECCuePlayable>(cueEntity); entityManager.SetComponentEnabled<ECCuePlayable>(cueEntity, false);
            entityManager.AddComponent<ECCuePlaying>(cueEntity);  entityManager.SetComponentEnabled<ECCuePlaying>(cueEntity, false);
            entityManager.AddComponent<ECKillCue>(cueEntity);    entityManager.SetComponentEnabled<ECKillCue>(cueEntity, false);
            entityManager.AddComponent<MCCue>(cueEntity);
            entityManager.SetComponentData(cueEntity, new MCCue(new NullCueForTest(entityManager)));
            entityManager.AddComponent<CCueOnActivate>(ge);
            entityManager.SetComponentData(ge, new CCueOnActivate { cues = new NativeArray<Entity>(new[] { cueEntity }, Allocator.Persistent) });
        }
    }

    internal class TestAbilityLogicConfig : AbilityComponentConfig
    {
        /// <summary>为空时挂 NullAbilityLogic，否则按类型名经工厂创建。</summary>
        public string AbilityLogicType;

        public XParam Param;

        public override void LoadToGameplayAbilityEntity(EntityManager entityManager, Entity ability)
        {
            AbilityLogicBase logic;

            if (string.IsNullOrEmpty(AbilityLogicType))
            {
                logic = new NullAbilityLogic(ability, entityManager);
            }
            else
            {
                logic = AbilityLogicFactory.TryCreateAbilityLogic(AbilityLogicType, ability, entityManager);
                if (logic == null)
                {
                    UnityEngine.Debug.LogError(
                        $"[Test] AbilityLogic '{AbilityLogicType}' 未注册");
                    return;
                }

                logic.SetParam(Param);
            }

            entityManager.AddComponent<MCAbilityLogic>(ability);
            entityManager.SetComponentData(ability, new MCAbilityLogic(logic));
        }
    }

    public class NullCueForTest : GameplayCueBase
    {
        public NullCueForTest(EntityManager em) : base(em) { }
        public override void InitParameters(XParam xParam) { }
    }
}
