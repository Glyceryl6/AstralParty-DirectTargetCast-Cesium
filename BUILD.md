# 构建与维护 / DirectTargetCast 1.2.1

## 构建

使用 .NET SDK（支持 RoslynCodeTaskFactory）以及与你当前游戏热更新匹配的 CesiumLoader SDK 4.1.14、游戏引用 DLL。将 `DirectTargetCast.csproj` 中声明的程序集放入 `refs/`。FairyGUI 若已在 AstralParty.Runtime 内则不需要单独 DLL；其余传递引用视实际 refs 包补齐。

```powershell
dotnet build .\DirectTargetCast.csproj -c Release
```

将 `bin/Release/netstandard2.0/DirectTargetCast.dll` 与 `DirectTargetCast.json` 放入 `AstralParty_ModLoader/mods/DirectTargetCast/`。本包不分发游戏代码、游戏引用 DLL、加载器或第三方资源。

## 依据与边界

- CesiumLoader 官方： https://github.com/higashitaniyume/CesiumLoader ，CHANGELOG 4.1.14 (2026-12-02)，`docs/SDK-Overview.md`、`docs/SDK-InputAndCursor.md`、`docs/SDK-ConfigAndMetadata.md`。
- 游戏依据：用户提供的 `AstralParty.Runtime(6).zip` 中 `UI/HandCardPanel.cs`、`UI/UIHandCard_Button_Card.cs`、`UI/UIBattleInfo_Com_Player.cs`、`UI/BattleSelectMonsterWindow.cs`、`GameLogic/Card.cs`、`GameLogic/CardLogic.cs`、`GameLogic/Skill.cs` 及各具体 Card_/Skill_ 实现；`Core.Mark/MarkDetectionSystem.cs`、`UI/ExpressionWindow.cs`、`UI/UIExpression_Com_Preview.cs`、`UI/GameObjectManager.cs`、`Core.Unit/CharacterAnimator.cs`、`FairyGUI/EventBridge.cs`、`FairyGUI/Stage.cs`。
- `Features/NativeContext.cs` 只接入已存在的手牌面板、卡牌数据、原版候选目标方法、操作锁和卡牌移除列表。使用正常 CardLogic/Skill 请求，不自己构造网络协议、不清除已完成流水号、不绕过服务器规则。私有成员访问可能因 HybridCLR 或游戏更新失效。
- `HandCardPanel.DragStartEvent` 将 `launchHotZone` 切到 1。捕获阶段记录卡牌、面板、流水号及实际手牌范围，普通回调追加在原版回调后，立即切回 0；同时暂时隐藏释放区的显示与命中，不改其原始尺寸。`CardAimVisual` 将卡图透明度临时设为原值的 82%，保留 `effectGuide`（游戏加载 22 号特效的 GGraph），不额外绘制瞄准标志。以 `com_Card.LocalToGlobal` 转换后的四个实际角为命中点，旋转和缩放后的卡图仍按实际角检测；多个合法目标同时被命中时，最靠近鼠标的命中角优先，等距时按左上、右上、左下、右下的固定顺序。
- 命中时短暂将手牌面板从 FairyGUI 命中检测中排除，再恢复其输入属性；行动列表使用实际四个玩家组件，世界射线将每个角转换为 Unity 的左下角屏幕坐标，高亮与松手使用相同的四角命中规则。技能使用原版标记系统的 `GRoot.inst.touchTarget` 和 `Input.mousePosition`，不再将原版标记所属的全屏窗口误当作遮挡；仍排除操作按钮及其他交互窗口。地图优先查找原版 `IMarkTarget`，对嵌套碰撞体尝试查找父级角色组件，再验证目标仍属于原版合法名单。鼠标返回手牌区域仍优先取消。原版 `battlePreMonster` 是只读预览弹窗，若 popup stack 中只有它才关闭/忽略；其他弹窗仍阻止快捷施放。该识别依赖 `_popupStack`，无法读取时保守退回。
- 仅在真正松开鼠标左键后处理；原版 `DragEnd` 根据卡牌原点及释放区矩形（不是鼠标位置）判断是否使用。合法目标时 retain 原版 onDragEnd 并走原版请求；无目标则将卡牌原点移入原版释放区后交回原版回调，返回手牌栏则移至释放区外取消。原操作失效时不允许拖动触发新操作。临时的透明度、显示和命中状态在结束、取消、故障或离开场景时还原。
- 复用地图 `CharacterAnimator.OnMarkHoverEnter/Exit` 和行动列表 `UIBattleInfo_Button_PlayerInfo.OnMarkHoverEnter/Exit`，命中未变化时仍检查高亮是否被原版滚出或刷新清除。`SkillAimLine` 以独立 GGraph 在 `UIExpressionWindow.graph_Line` 相同坐标空间加载原版 1013 号特效，按 `ExpressionWindow.TryShowUILine` / `UpdateCrossHair` 的方式更新 LineRenderer 端点和主纹理缩放。只加载资源，不进入原版标记模式；取消后隐藏，场景切换时清理对象和材质，异步加载完成前取消也不会重新显示。资源不可用时记录警告并仅停用连线。按钮使用独立无文字的圆形底座，不再复制移动按钮贴图，直径不超过移动按钮的 72%（同时受技能按钮高度和可用空间限制），标记 HUD 图标保留宽高比并用深色双层处理；悬停放大至 106%，按下缩小至 90%，动画仅改变内部视觉层，不改变按钮命中尺寸。底座为根据原版风格绘制的圆形资源，不是原版移动贴图的无字版本。
- 快捷键设置参考用户上传的 `SmartScreenshots.zip`（`Framework/Settings/NativeHotkeyGroup.cs`、`NativeHotkeyRegistry.cs`、`Input/HotkeyChord.cs`、`SmartScreenshotsMod.cs`）。本项目自行实例化 `UISetting_Com_BindingList`，不依赖 SmartScreenshots DLL，也不修改游戏的 KeyboardType 枚举和原版键位字典。分组命名 `Cesium.NativeHotkeys.direct-target-cast`，和 SmartScreenshots 共用按名称整理分组的规则。快捷键仍经 SDK InputService 读取并保存至独立 ModConfig。已检查原版主键冲突；未实现跨 Mod 快捷键冲突仲裁，避免同时编辑多个 Mod 的快捷键。
- `skills.shortcut` 是字符串，旧 `skills.shortcutKey` 仅在新键缺失时作为默认值来源。项目 ID 变更后配置目录不会自动迁移；手动复制旧 `config.json`，移除旧 DLL/元数据。Unity 焦点查询失败时快捷键不工作，按钮仍可尝试使用。
- `Features/TargetPreview.cs` 通过 `UIExpression_Com_Preview.CreateInstance()` 创建独立的原版提示组件，保留其圆角背景、文字对象、布局和字体，显式开启 `txt_Tip.UBBEnabled`。使用游戏原版 GetNick/CharacterHandle/GetLocal 获取目标与当前技能或卡牌名称，沿用原版 `BattlePlayerMarkMessage.GetMsg` 的 `[color=#…]` 标签。根据实际文本对象是 GTextField 或 GRichTextField 进行一次 XML 转义，防止昵称中的标签被解释。组件不可点击，不修改原版标记 HUD 的状态。沿用原版怪物编号；不发送聊天消息，也不进入原版标记模式。UI/文本失败时仅停用提示，继续快捷施放。
- 仅初始支持合作 PvE 与战役（不含 MapType 2、10），不更改其他模式。未进行 DLL 编译、图形布局或实机测试。

## 扩展规则表

`Resources/target_rules.json` 被作为内嵌资源，并在构建时转成编译字符串，避免运行时读取清单流的兼容风险。

- `cards` 键为实际效果牌 ID；`skills` 键为实际主动技能 ID（不是角色 ID，因普通、潜能以及特殊版本可能不同）。
- `target` 为 `player`、`monster`，技能还支持 `enemy`（原版候选中的敌方玩家或怪物，采用攻击图标及怪物窗口的请求后状态处理）。`countParam: -1` 表示原版固定选择 1 个目标；非负整数表示目标数量取自 `config.Params` / `skillConfig.Params` 的指定索引。只有实际数量为 1 时才启用。
- 目前规则表 31 个效果牌 ID、28 个技能 ID，均从原版目标选择调用整理。保留原版数量参数的防御性校验；20007 在需要两个玩家时不进行直接施放。PvP 不在本版本适用范围。
- 新增 ID 前核对实际 `CardAction` / `SkillReleaseAction`、`GetTargetPlayers` 及选择后的确认逻辑；只有简单目标选择才能直接走现有请求。禁止加入多目标、多阶段、选卡、额外选择的实现；规则表不能用来放宽距离或目标条件。
- 例：角色 120 的 `12001` 原版选择玩家，`12002` 原版选择怪物；分别列入两类。`21018`、`21019` 只有自身 ID 作为实际可使用手牌时才走直接选择；外层抉择卡仍走原版流程。`12701`、`30701`、`30702` 使用原版敌方候选，后两者的目标选择方法在父类 `Skill_307`。`11801`、`11802`、`30302` 有额外选牌流程，`11102` 选择召唤物而非玩家/怪物，均不直接施放。

## 实机验收清单（待完成）

| 场景 | 期望 |
| --- | --- |
| 合法玩家：行动列表、地图 | 释放区隐藏，卡图任一角命中合法玩家，高亮，松开一次请求 |
| 合法怪物、超距怪物 | 卡图轻微透明；任一角命中合法怪物即高亮，超距不高亮；怪物预览不拦截，超距松手回退原版 |
| 放回手牌栏 / 无目标放开 | 前者不发请求；后者显示原版流程 |
| 20007 双目标、二段选择、选效果牌 | 原版流程不受影响；21018/21019 仅独立手牌可直接使用 |
| 普通/潜能技能切换 | 目标类型及 HUD 图标随实际技能 ID 变化 |
| 拖动/点击瞄准按钮、G 键、Esc/右键 | 无字小圆按钮、悬停/按下动画、原版 1013 连线、瞄准与取消正常 |
| 原版技能与快捷技能互斥 | 一次请求、两者遵守可用状态，下一次有效操作后恢复 |
| 原版按键设置、SmartScreenshots 同时安装 | 检查原版设置分组不重叠，单键/组合键、冲突提示、即时保存、关闭/重新打开后恢复 |
| 彩色目标提示 | 红色目标名，绿色卡牌/技能名，怪物编号正确，边缘不越界，取消/无目标/松手立即隐藏，不发送快捷短语 |
| 标记、移动、点击玩家、其他窗口 | 不发标记请求，不影响正常操作 |
| 分辨率、UI 缩放、左栏折叠 | 检查四角命中位置、多个角命中时的优先级、实际手牌边界、左栏命中、按钮位置/尺寸、连线与高亮 |
| 断线重连、场景切换、禁用/卸载 | 清理捕获监听、按钮、瞄准线及高亮；无自动补发请求 |
| HybridCLR 缺失成员、服务器拒绝 | 记录警告，停止对应快捷功能，不自动重试；如已进入请求阶段原版状态需等待游戏恢复 |
