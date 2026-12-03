# 构建与维护 / DirectTargetCast 1.0.0

## 构建

使用 .NET SDK（支持 RoslynCodeTaskFactory）以及与你当前游戏热更新匹配的 CesiumLoader SDK 4.1.14、游戏引用 DLL。将 `DirectTargetCast.csproj` 中声明的程序集放入 `refs/`。FairyGUI 若已在 AstralParty.Runtime 内则不需要单独 DLL；其余传递引用视实际 refs 包补齐。

```powershell
dotnet build .\DirectTargetCast.csproj -c Release
```

将 `bin/Release/netstandard2.0/DirectTargetCast.dll` 与 `DirectTargetCast.json` 放入 `AstralParty_ModLoader/mods/DirectTargetCast/`。本包不分发游戏代码、游戏引用 DLL、加载器或第三方资源。

## 依据与边界

- CesiumLoader 官方： https://github.com/higashitaniyume/CesiumLoader ，CHANGELOG 4.1.14 (2026-12-02)，`docs/SDK-Overview.md`、`docs/SDK-InputAndCursor.md`、`docs/SDK-ConfigAndMetadata.md`。
- 游戏依据：用户提供的 `AstralParty.Runtime(6).zip` 中 `UI/HandCardPanel.cs`、`UI/UIHandCard_Button_Card.cs`、`UI/UIBattleInfo_Com_Player.cs`、`UI/BattleSelectMonsterWindow.cs`、`GameLogic/Card.cs`、`GameLogic/CardLogic.cs`、`GameLogic/Skill.cs` 及各具体 Card_/Skill_ 实现；`Core.Mark/MarkDetectionSystem.cs`、`Core.Unit/CharacterAnimator.cs`、`FairyGUI/EventBridge.cs`、`FairyGUI/Stage.cs`。
- `Features/NativeContext.cs` 只接入已存在的手牌面板、卡牌数据、原版候选目标方法、操作锁和卡牌移除列表。使用正常 CardLogic/Skill 请求，不自己构造网络协议、不清除已完成流水号、不绕过服务器规则。私有成员访问可能因 HybridCLR 或游戏更新失效。
- 通过 FairyGUI capture 在原版拖放回调前判定。只有合法的单目标直接施放时暂时 retain 原版 onDragEnd；松手无目标时保留原版回调，手牌返回时将卡牌定位到原版释放区之外。会跳过原版拖放特效，后续服务端演出仍由原版处理。
- 复用地图 CharacterAnimator.Marked 和行动列表 image_Hover；不进入原版标记模式或发送标记。直线采用独立、不接收输入的 FairyGUI GGraph，而非原版 1013 动画效果。按钮从移动按钮资源创建，资源不足时使用圆形图形；图标借用已经加载的标记 HUD，不分发图标素材。
- 快捷键设置参考用户上传的 `SmartScreenshots.zip`（`Framework/Settings/NativeHotkeyGroup.cs`、`NativeHotkeyRegistry.cs`、`Input/HotkeyChord.cs`、`SmartScreenshotsMod.cs`）。本项目自行实例化 `UISetting_Com_BindingList`，不依赖 SmartScreenshots DLL，也不修改游戏的 KeyboardType 枚举和原版键位字典。分组命名 `Cesium.NativeHotkeys.direct-target-cast`，和 SmartScreenshots 共用按名称整理分组的规则。快捷键仍经 SDK InputService 读取并保存至独立 ModConfig。已检查原版主键冲突；未实现跨 Mod 快捷键冲突仲裁，避免同时编辑多个 Mod 的快捷键。
- `skills.shortcut` 是字符串，旧 `skills.shortcutKey` 仅在新键缺失时作为默认值来源。项目 ID 变更后配置目录不会自动迁移；手动复制旧 `config.json`，移除旧 DLL/元数据。Unity 焦点查询失败时快捷键不工作，按钮仍可尝试使用。
- `Features/TargetPreview.cs` 参考原版 `UIExpression_Com_ChatMenu.com_Preview.txt_Tip` 的文本样式，独立创建不可点击的本地 GTextField 和背景。使用游戏原版 GetNick/CharacterHandle/GetLocal 获取目标与当前技能或卡牌名称，GTextField 的 UBB 颜色标签显示红绿文字，并防止昵称中的方括号作为标签解释。沿用原版怪物编号；不发送聊天消息，也不进入原版标记模式。UI/文本失败时仅停用提示，继续快捷施放。
- 仅初始支持合作 PvE 与战役（不含 MapType 2、10），不更改其他模式。未进行 DLL 编译、图形布局或实机测试。

## 扩展规则表

`Resources/target_rules.json` 被作为内嵌资源，并在构建时转成编译字符串，避免运行时读取清单流的兼容风险。

- `cards` 键为实际效果牌 ID；`skills` 键为实际主动技能 ID（不是角色 ID，因普通、潜能以及特殊版本可能不同）。
- `target` 为 `player` 或 `monster`。`countParam: -1` 表示原版固定选择 1 个目标；非负整数表示目标数量取自 `config.Params` / `skillConfig.Params` 的指定索引。只有实际数量为 1 时才启用。
- 目前规则表 29 个效果牌 ID、25 个技能 ID，均从原版目标选择调用整理。它们不是 54 个必然可直接施放的技能/卡牌；参数或本局状态不满足单目标/可用条件时回退。
- 新增 ID 前核对实际 `CardAction` / `SkillReleaseAction`、`GetTargetPlayers` 及选择后的确认逻辑；只有简单目标选择才能直接走现有请求。禁止加入多目标、多阶段、选卡、额外选择的实现；规则表不能用来放宽距离或目标条件。
- 例：角色 120 的 `12001` 原版选择玩家，`12002` 原版选择怪物；分别列入两类。`11801`、`11802`、`30302` 有额外选择流程，`21018`、`21019` 实现 IChoiceEffectCard，暂未列入。`12701` 选择敌方玩家但经过怪物窗口，初版也不支持。

## 实机验收清单（待完成）

| 场景 | 期望 |
| --- | --- |
| 合法玩家：行动列表、地图 | 高亮，松开一次请求 |
| 合法怪物、超距怪物 | 前者高亮并直接施放；后者无高亮，卡牌回退原版选人 |
| 放回手牌栏 / 无目标放开 | 前者不发请求；后者显示原版流程 |
| 多目标、二段选择、选效果牌 | 原版流程不受影响 |
| 普通/潜能技能切换 | 目标类型及 HUD 图标随实际技能 ID 变化 |
| 拖动/点击瞄准按钮、G 键、Esc/右键 | 瞄准与取消正常 |
| 原版技能与快捷技能互斥 | 一次请求、两者遵守可用状态，下一次有效操作后恢复 |
| 原版按键设置、SmartScreenshots 同时安装 | 检查原版设置分组不重叠，单键/组合键、冲突提示、即时保存、关闭/重新打开后恢复 |
| 彩色目标提示 | 红色目标名，绿色卡牌/技能名，怪物编号正确，边缘不越界，取消/无目标/松手立即隐藏，不发送快捷短语 |
| 标记、移动、点击玩家、其他窗口 | 不发标记请求，不影响正常操作 |
| 分辨率、UI 缩放、左栏折叠 | 检查手牌边界、按钮位置/尺寸、连线与高亮 |
| 断线重连、场景切换、禁用/卸载 | 清理捕获监听、按钮、瞄准线及高亮；无自动补发请求 |
| HybridCLR 缺失成员、服务器拒绝 | 记录警告，停止对应快捷功能，不自动重试；如已进入请求阶段原版状态需等待游戏恢复 |
