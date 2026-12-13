using Unity.Entities;
using NexusFramework;
using NexusFramework.GAS.ECS;

namespace NexusFramework.GAS.Demo
{
    // 表格示例与编程式四技能共用编号，注册类型而不覆盖任何角色配置。
    public static class DemoTableAbilities
    {
        public static void Register()
        {
            Register<ALMoveTo, XParamVector3>();
            Register<ALUnitMove, XParamNone>();
            Register<ALUnitRotateByDrag, XParamNone>();
            Register<ALDebugLog, XParamString>();
            Register<ALApplyEffect, XParamEffectIDs>();
            Register<ALTimeline, XParamALTimelineID>();
            AbilityLogicFactory.RegisterAbilityTask(nameof(TaskDebug), typeof(TaskDebug));
            AbilityLogicFactory.RegisterAbilityTaskParam(nameof(TaskDebug), typeof(XParamString));
            AbilityLogicFactory.RegisterAbilityTask(nameof(TaskApplyEffects), typeof(TaskApplyEffects));
            AbilityLogicFactory.RegisterAbilityTaskParam(nameof(TaskApplyEffects), typeof(XParamApplyEffects));
            TargetCatcherHelper.RegisterTargetCatcher(nameof(CatchSelf), typeof(CatchSelf), typeof(XParamNone));
        }

        private static void Register<TLogic, TParam>() where TLogic : AbilityLogicBase where TParam : XParam
        {
            AbilityLogicFactory.Register(typeof(TLogic).Name, typeof(TLogic));
            AbilityLogicFactory.RegisterAbilityLogicParam(typeof(TLogic).Name, typeof(TParam));
        }

        // 由输入端传入本次位移或偏航角；不在逻辑步中轮询设备。
        private abstract class TransformAbility : AbilityLogicBase
        {
            protected TransformAbility(Entity ability, EntityManager manager) : base(ability, manager) { }
            protected abstract void Apply(UnityEngine.Transform target);

            public override void ActivateAbility(GlobalTimer timer)
            {
                var owner = TargetResolver?.GetGameObject(OwnerEntity);
                if (owner != null) Apply(owner.transform);
                TryEndSelf();
            }

            public override void EndAbility(GlobalTimer timer) { }
            public override void CancelAbility(GlobalTimer timer) { }
            public override void AbilityTick(GlobalTimer timer) { }
        }

        private sealed class ALMoveTo : TransformAbility
        {
            public ALMoveTo(Entity ability, EntityManager manager) : base(ability, manager) { }
            protected override void Apply(UnityEngine.Transform target)
            {
                if (GetParam() is XParamVector3 destination) target.position = destination.Value;
            }
        }

        private sealed class ALUnitMove : TransformAbility
        {
            public ALUnitMove(Entity ability, EntityManager manager) : base(ability, manager) { }
            protected override void Apply(UnityEngine.Transform target)
            {
                if (GetParam() is XParamVector3 delta) target.position += delta.Value;
            }
            public override void EndAbility(GlobalTimer timer) => SetParam(null);
            public override void CancelAbility(GlobalTimer timer) => SetParam(null);
        }

        private sealed class ALUnitRotateByDrag : TransformAbility
        {
            public ALUnitRotateByDrag(Entity ability, EntityManager manager) : base(ability, manager) { }
            protected override void Apply(UnityEngine.Transform target)
            {
                if (GetParam() is XParamFloat yaw) target.Rotate(0f, yaw.Value, 0f, UnityEngine.Space.World);
            }
            public override void EndAbility(GlobalTimer timer) => SetParam(null);
            public override void CancelAbility(GlobalTimer timer) => SetParam(null);
        }
    }

    /// <summary>
    /// Fireball (1001) — 对自身施加火焰伤害
    /// </summary>
    public class DemoFireballLogic : AbilityLogicBase<XParamNone>
    {
        public DemoFireballLogic(Entity ability, IArchitecture architecture) : base(ability, architecture) { }

        public override void ActivateAbility(GlobalTimer timer)
        {
            new TaskDoCost(this).Begin(0);
            ApplyEffectToOwner(new GameplayEffectComponentConfig[] { new DemoFireDamageConfig() });
            new TaskDoCooldown(this).Begin(0);
            TryEndSelf();
        }

        public override void EndAbility(GlobalTimer timer) { }
        public override void CancelAbility(GlobalTimer timer) { EndAbility(timer); }
        public override void AbilityTick(GlobalTimer timer) { }
    }

    /// <summary>
    /// Heal (1002) — 自身治疗
    /// </summary>
    public class DemoHealLogic : AbilityLogicBase<XParamNone>
    {
        public DemoHealLogic(Entity ability, IArchitecture architecture) : base(ability, architecture) { }

        public override void ActivateAbility(GlobalTimer timer)
        {
            ApplyEffectToOwner(new GameplayEffectComponentConfig[] { new DemoInstantHealConfig() });
            new TaskDoCooldown(this).Begin(0);
            TryEndSelf();
        }

        public override void EndAbility(GlobalTimer timer) { }
        public override void CancelAbility(GlobalTimer timer) { EndAbility(timer); }
        public override void AbilityTick(GlobalTimer timer) { }
    }

    /// <summary>
    /// PoisonStrike (1003) — 施加 DOT 效果
    /// </summary>
    public class DemoPoisonStrikeLogic : AbilityLogicBase<XParamNone>
    {
        public DemoPoisonStrikeLogic(Entity ability, IArchitecture architecture) : base(ability, architecture) { }

        public override void ActivateAbility(GlobalTimer timer)
        {
            ApplyEffectToOwner(new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 30, timeUnit = TimeUnit.Frame, ResetStartTimeWhenActivated = false, StopTickWhenDeactivated = false },
                new ConfPeriod { Period = 5, ResetTimeCountWhenDeactivated = false, GameplayEffectSettings = new[] { new GameplayEffectComponentConfig[] { new DemoPoisonTickConfig() } } },
                new ConfEffectBasicInfo { Name = "DOTPoison" }
            });
            new TaskDoCooldown(this).Begin(0);
            TryEndSelf();
        }

        public override void EndAbility(GlobalTimer timer) { }
        public override void CancelAbility(GlobalTimer timer) { EndAbility(timer); }
        public override void AbilityTick(GlobalTimer timer) { }
    }

    /// <summary>
    /// PowerBuff (1004) — 堆叠 Attack Buff
    /// </summary>
    public class DemoPowerBuffLogic : AbilityLogicBase<XParamNone>
    {
        public DemoPowerBuffLogic(Entity ability, IArchitecture architecture) : base(ability, architecture) { }

        public override void ActivateAbility(GlobalTimer timer)
        {
            ApplyEffectToOwner(new GameplayEffectComponentConfig[]
            {
                new ConfDuration { duration = 60, timeUnit = TimeUnit.Frame, ResetStartTimeWhenActivated = true, StopTickWhenDeactivated = false },
                new ConfEffectBasicInfo { Name = "StrengthBuff" },
                new MCConfModifiers
                {
                    modifierSettings = new[]
                    {
                        new ModifierSetting
                        {
                            AttrSetCode = 1, AttrCode = 3,
                            Operation = GEOperation.Add, Magnitude = 20f,
                            MMC = new NexusFramework.GAS.ECS.MMCConfig { MmcType = typeof(MMCScalableFloat), MmcParameter = new MmcParaFloatScale() }
                        }
                    }
                },
                new ConfStacking
                {
                    StackType = EffectStackType.AggregateByTarget, StackingCode = 100, LimitCount = 3,
                    EffectDurationRefreshPolicy = EffectDurationRefreshPolicy.RefreshOnSuccessfulApplication,
                    EffectPeriodResetPolicy = EffectPeriodResetPolicy.NeverRefresh,
                    EffectExpirationPolicy = EffectExpirationPolicy.RemoveSingleStackAndRefreshDuration,
                    denyOverflowApplication = true, clearStackOnOverflow = false,
                    overflowEffects = new GameplayEffectComponentConfig[0][]
                }
            });
            new TaskDoCooldown(this).Begin(0);
            TryEndSelf();
        }

        public override void EndAbility(GlobalTimer timer) { }
        public override void CancelAbility(GlobalTimer timer) { EndAbility(timer); }
        public override void AbilityTick(GlobalTimer timer) { }
    }

    // ============================================================
    // Ability 配置
    // ============================================================
    public static class DemoAbilityConfigs
    {
        public static AbilityComponentConfig[] CreateFireball()
        {
            return new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = 1001, Level = 1 },
                new MCConfAbilityLogic { AbilityLogicType = typeof(DemoFireballLogic).FullName, Param = new XParamNone() },
                new ConfAbilityCooldown
                {
                    Cooldown = 30,
                    CooldownComponentConfigs = new GameplayEffectComponentConfig[]
                    {
                        new ConfDuration { duration = 30, timeUnit = TimeUnit.Frame },
                        new ConfEffectGrantedTags { tags = new[] { 600 } }
                    }
                },
                new ConfAbilityCost
                {
                    CostComponentConfigs = new GameplayEffectComponentConfig[]
                    {
                        new DemoCostMPConfig()
                    }
                }
            };
        }

        public static AbilityComponentConfig[] CreateHeal()
        {
            return new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = 1002, Level = 1 },
                new MCConfAbilityLogic { AbilityLogicType = typeof(DemoHealLogic).FullName, Param = new XParamNone() },
                new ConfAbilityCooldown
                {
                    Cooldown = 20,
                    CooldownComponentConfigs = new GameplayEffectComponentConfig[]
                    {
                        new ConfDuration { duration = 20, timeUnit = TimeUnit.Frame },
                        new ConfEffectGrantedTags { tags = new[] { 601 } }
                    }
                }
            };
        }

        public static AbilityComponentConfig[] CreatePoisonStrike()
        {
            return new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = 1003, Level = 1 },
                new MCConfAbilityLogic { AbilityLogicType = typeof(DemoPoisonStrikeLogic).FullName, Param = new XParamNone() },
                new ConfAbilityCooldown
                {
                    Cooldown = 40,
                    CooldownComponentConfigs = new GameplayEffectComponentConfig[]
                    {
                        new ConfDuration { duration = 40, timeUnit = TimeUnit.Frame },
                        new ConfEffectGrantedTags { tags = new[] { 602 } }
                    }
                }
            };
        }

        public static AbilityComponentConfig[] CreatePowerBuff()
        {
            return new AbilityComponentConfig[]
            {
                new ConfAbilityBaseInfo { Code = 1004, Level = 1 },
                new MCConfAbilityLogic { AbilityLogicType = typeof(DemoPowerBuffLogic).FullName, Param = new XParamNone() },
                new ConfAbilityCooldown
                {
                    Cooldown = 60,
                    CooldownComponentConfigs = new GameplayEffectComponentConfig[]
                    {
                        new ConfDuration { duration = 60, timeUnit = TimeUnit.Frame },
                        new ConfEffectGrantedTags { tags = new[] { 603 } }
                    }
                }
            };
        }
    }
}
