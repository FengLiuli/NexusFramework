# P004 属性绑定与技能参数桥接

`GASAttributeBindable.Bind` 先释放先前的订阅，再从当前宿主 BattleRuntime 读取已发布值。宿主尚无该属性时使用构造默认值；订阅先于初值通知安装，`Unbind` 清空订阅句柄。解绑保留最后读值，不再响应后续事件。

`LubanConfigLoaderGenerator` 生成的技能映射按实际逻辑 bean 解包公开 `Param` 字段；无此字段才兼容平铺形态。填充失败不继续挂空参数，`ValidateConfigs` 报告行 ID、逻辑名和字段。使用 Unity 的 `LubanConfigLoaderGenerator.Generate` 重新生成 Demo 入口，未手改生成文件。测试通过实际 `cfg.ALApplyEffect` 构造及生成桥接方法验证 `Param.IDs`。不改变其他领域的生成规则。
