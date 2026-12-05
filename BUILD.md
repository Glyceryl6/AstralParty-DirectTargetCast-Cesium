# 构建与维护 / DirectTargetCast 1.5.2

## 构建

使用 .NET SDK（支持 RoslynCodeTaskFactory）以及与你当前游戏热更新匹配的 CesiumLoader SDK 4.1.14、游戏引用 DLL。将 `DirectTargetCast.csproj` 中声明的程序集放入 `refs/`。FairyGUI 若已在 AstralParty.Runtime 内则不需要单独 DLL；其余传递引用视实际 refs 包补齐。

```powershell
dotnet build .\DirectTargetCast.csproj -c Release
```

将 `bin/Release/netstandard2.0/DirectTargetCast.dll` 与 `DirectTargetCast.json` 放入 `AstralParty_ModLoader/mods/DirectTargetCast/`。本包不分发游戏代码、游戏引用 DLL、加载器或第三方资源。

## 依据与边界

- CesiumLoader 官方： https://github.com/higashitaniyume/CesiumLoader ，CHANGELOG 4.1.14 (2026-12-02)，`docs/SDK-Overview.md`、`docs/SDK-InputAndCursor.md`、`docs/SDK-ConfigAndMetadata.md`。SDK 输入接口继续使用 4.1.14 的 `InputService`。
- 游戏依据：用户提供的 `AstralParty.Runtime(6).zip` 中 `UI/HandCardPanel.cs`、`UI/UIHandCard_Button_Card.cs`、`UI/UIBattleInfo_Com_Player.cs`、`UI/BattleSelectMonsterWindow.cs`、`GameLogic/Card.cs`、`GameLogic/CardLogic.cs`、`GameLogic/Skill.cs`、`CardInfoConfigure.cs`、`CardType.cs`、`CardTargetType.cs` 及各具体 Card_/Skill_ 实现；`Core.Mark/MarkDetectionSystem.cs`、`UI/ExpressionWindow.cs`、`UI/UIExpression_Com_Preview.cs`、`UI/GameObjectManager.cs`、`Core.Unit/CharacterAnimator.cs`、`FairyGUI/EventBridge.cs`、`FairyGUI/Stage.cs`。
- `Features/NativeContext.cs` 只接入已存在的手牌面板、卡牌数据、原版候选目标方法、操作锁和卡牌移除列表。使用正常 CardLogic/Skill 请求，不自己构造网络协议、不清除已完成流水号、不绕过服务器规则。私有成员访问可能因 HybridCLR 或游戏更新失效。
- `HandCardPanel.DragStartEvent` 将 `launchHotZone` 切到 1。捕获阶段记录卡牌、面板、流水号及实际手牌范围，普通回调追加在原版回调后，立即切回 0；同时暂时隐藏释放区的显示与命中，不改其原始尺寸。`CardAimVisual` 将卡图透明度临时设为原值的 82%，保留 `effectGuide`（游戏加载 22 号特效的 GGraph），不额外绘制瞄准标志。先以 `Stage.inst.touchPosition` / `Input.mousePosition` 检测鼠标指针，命中合法目标即返回；否则以 `com_Card.LocalToGlobal` 转换后的四个实际角为命中点，旋转和缩放后的卡图仍按实际角检测；多个角命中合法目标时，最靠近鼠标的命中角优先，等距时按左上、右上、左下、右下的固定顺序。
- 命中时短暂将手牌面板从 FairyGUI 命中检测中排除，再恢复其输入属性；行动列表使用实际四个玩家组件，世界射线将每个角转换为 Unity 的左下角屏幕坐标，高亮与松手使用相同的鼠标优先、四角后备规则。技能使用原版标记系统的 `GRoot.inst.touchTarget` 和 `Input.mousePosition`，不再将原版标记所属的全屏窗口误当作遮挡；仍排除操作按钮及其他交互窗口。地图优先查找原版 `IMarkTarget`，对嵌套碰撞体尝试查找父级角色组件，再验证目标仍属于原版合法名单。鼠标返回手牌区域仍优先取消。原版 `battlePreMonster` 是只读预览弹窗，若 popup stack 中只有它才关闭/忽略；其他弹窗仍阻止快捷施放。该识别依赖 `_popupStack`，无法读取时保守退回。
- 仅在真正松开鼠标左键后处理；原版 `DragEnd` 根据卡牌原点及释放区矩形（不是鼠标位置）判断是否使用。合法目标时 retain 原版 onDragEnd 并走原版请求；无目标则将卡牌原点移入原版释放区后交回原版回调，返回手牌栏则移至释放区外取消。原操作失效时不允许拖动触发新操作。临时的透明度、显示和命中状态在结束、取消、故障或离开场景时还原。
- 技能指向施放直接绑定原版 `UIHandCard_Com_Skill.btn_Skill`。单击按钮进入瞄准，再单击合法目标施放；按住拖向目标则在松开时施放。通过 `Stage.onTouchEnd` 区分按钮初次点击与目标确认点击，拦截原版 `onClick`，避免原版选择窗口抢先打开。未命中合法目标时取消，不回退到原版选择窗口。原版 `KeyboardType.Skill` 和 Mod 自定义快捷键也会进入瞄准。成功施放时由原版 `ForbidOperate` 接管按钮锁，使用 `Skill.RequestReleaseSkillBySelectTarget` 发送原版请求。
- 对规则表中适配的当前技能，在原版「发动技能」按钮左侧创建独立圆形徽标。徽标保持自绘阴影、双层圆形边框和图标，仅将原来的棕金/米色底色调整为粉红色；图标使用 `image_HP` 或 `image_Attack`，按纹理宽高比显示。悬停提示同步写入原版 `UIHandCard_Com_Skill` 容器、`image_Tip`、`image_Hover` 及 Mod 徽标的 `tooltips`，显示实际目标类型（例如「对怪物施放」「对队友施放」），复用游戏原版 tooltip 样式；退出适配状态时恢复原始提示文字。点击徽标不执行技能操作，也不修改原版按钮尺寸、文字或冷却状态。
- 卡牌目标类型不再维护 ID 清单。运行时直接读取 `UIHandCard_Button_Card._config`（`CardInfoConfigure`）：`CardType.Effect + CardTargetType.Target` 表示玩家/怪物目标牌，按 `IsContainPlayer` / `IsContainMonster` 区分玩家、怪物或混合目标；玩家分类再依据 `IsContainSelf`、`IsFriendly`、`IsHostile` 区分自身、队友、自身/队友、敌方或其他组合。候选对象仍由原版 `Card.GetTargetPlayers()` 返回，阵营、存活状态、距离等限制不由 Mod 重算。`CardType.Effect + CardTargetType.Land` 表示普通地块效果牌，当前原版实现均以 `Params[0]` 作为范围，并叠加 `CardAddDistance`；`CardType.Build` 且动作继承 `Card_Building` 表示建筑牌，固定选择一个空建筑位，范围为无限（`-1`），不叠加 `CardAddDistance`。普通地块牌与建筑牌因此不会再混用同一规则类型。按当前热更新源码及已核对的卡牌配置，适配范围内均为单目标；20007 在 PvP 需要选择两名玩家时仍保留原版流程。若未来新增多地块卡牌，应先核对其 `CardAction` 的目标数量，再决定是否允许直接施放。
- 地块瞄准通过 `MapLand` 射线找到 `UnitLand`，距离由 `LandManager.CheckDistance` 检查，建筑牌由 `LandBuildingManager` 检查可用槽位。`LandAimVisual` 独立加载原版 8000100 号高亮特效，停留一秒后展示不可交互的 `UIBattleLandTipWindow` 资源，避免原版鼠标离开延时隐藏与瞄准冲突。建筑预览复用 `LandBuilding.ShowBuildingPreview/HideBuildingPreview`，等待加载完成后清理过期目标；预览模型碰撞体映射回所属地块。命中后仍调用原版 `CardLogic.RequestUseEffectCardC2S`，建筑牌同时提交原版建筑槽 ID 列表，不自行构造协议。
- 效果牌指向怪物时，`MonsterTargetInfoPreview` 创建独立 `UIButton_MonsterItem`，通过反射调用 `BattleMonsterWindow.RefreshMonsterItem(item, target, true)`，复用原版怪物选择行的生命、攻击、防御、状态和 Buff 显示。信息行现在作为原版 `UIExpression_Com_Preview` 的子组件，提示框背景同步扩大，确保信息和施放文字都位于同一圆角外框内。递归关闭所有子控件的输入，每 6 帧更新一次数据；预览失败只停用信息面板，不影响卡牌施放。

- 快捷键设置参考用户上传的 `SmartScreenshots.zip`（`Framework/Settings/NativeHotkeyGroup.cs`、`NativeHotkeyRegistry.cs`、`Input/HotkeyChord.cs`、`SmartScreenshotsMod.cs`）。本项目自行实例化 `UISetting_Com_BindingList`，不依赖 SmartScreenshots DLL，也不修改游戏的 KeyboardType 枚举和原版键位字典。分组命名 `Cesium.NativeHotkeys.direct-target-cast`，和 SmartScreenshots 共用按名称整理分组的规则。快捷键仍经 SDK InputService 读取并保存至独立 ModConfig。已检查原版主键冲突；未实现跨 Mod 快捷键冲突仲裁，避免同时编辑多个 Mod 的快捷键。
- `skills.shortcut` 是字符串，旧 `skills.shortcutKey` 仅在新键缺失时作为默认值来源。项目 ID 变更后配置目录不会自动迁移；手动复制旧 `config.json`，移除旧 DLL/元数据。Unity 焦点查询失败时快捷键不工作，按钮仍可尝试使用。
- `Features/TargetPreview.cs` 通过 `UIExpression_Com_Preview.CreateInstance()` 创建独立的原版提示组件，保留其圆角背景、文字对象、布局和字体，显式开启 `txt_Tip.UBBEnabled`。使用游戏原版 GetNick/CharacterHandle/GetLocal 获取目标与当前技能或卡牌名称，沿用原版 `BattlePlayerMarkMessage.GetMsg` 的 `[color=#…]` 标签。按实际文本对象是 GTextField 或 GRichTextField 对普通文本进行一次 XML 转义。玩家昵称单独解析，保留合法 UBB 颜色（包括游戏 HtmlParser 支持的 1–4 色渐变）、粗体、斜体、下划线、删除线及上下标；字号限制在原提示字体约 80%–120%，八位 ARGB 颜色转为不透明 RGB，过滤链接、图片、字体资源、对齐等不适合本地 HUD 的标签，并闭合已接受的标签，避免污染动作名颜色。普通目标默认红色，昵称自带的合法颜色可以覆盖该默认色。简繁中文连接文字之间加入空格。组件不可点击，不修改原版标记 HUD 的状态。沿用原版怪物编号；不发送聊天消息，也不进入原版标记模式。UI/文本失败时仅停用提示，继续快捷施放。
- 仅初始支持合作 PvE 与战役（不含 MapType 2、10），不更改其他模式。未进行 DLL 编译、图形布局或实机测试。

## 扩展规则表

`Resources/target_rules.json` 被作为内嵌资源，并在构建时转成编译字符串，避免运行时读取清单流的兼容风险。

- `Resources/target_rules.json` 现在只保存 `skills`。卡牌不再逐个登记 ID：目标玩家/怪物、普通地块效果牌和建筑牌均通过 `CardInfoConfigure.CardType`、`CardTargetType` 及目标包含标记在运行时识别。普通地块效果牌的 `Params[0]` 是范围；建筑牌通过 `CardType.Build` 与 `Card_Building` 动作识别，不受普通卡牌距离限制，但必须命中空建筑位。
- `skills` 键为实际主动技能 ID（不是角色 ID，因普通、潜能以及临时技能可能不同）。`target` 为 `player`、`monster` 或 `enemy`（原版候选中的敌方玩家或怪物）；`countParam: -1` 表示原版固定选择 1 个目标；非负整数表示目标数量取自 `skillConfig.Params` 的指定索引。只有实际数量为 1 时才启用。
- 技能暂时保留显式规则：`SkillInfoConfigure` 只有 `SkillType`（主动/被动）、参数、名称和表现等字段，没有目标类别或是否需要目标的字段；基类 `Skill` 也没有统一的目标选择方法。部分派生类虽然有私有 `GetTargetPlayers()`，但方法存在并不代表可直接施放，例如 `11801/11802` 后续还会进入选牌流程，`306` 系列则选择地块。因此不能仅凭反射发现该方法就自动启用。
- 新增技能 ID 前核对实际 `SkillReleaseAction`、`GetTargetPlayers`、目标数量及选择后的确认逻辑；只有简单单目标选择才能直接走现有请求。禁止加入多目标、多阶段、选牌、额外选择或地块技能；规则表不能用来放宽距离或目标条件。
- 例：角色 120 的 `12001` 原版选择玩家，`12002` 原版选择怪物；分别列入 `skills`。`12701`、`30701`、`30702` 使用原版敌方候选，后两者的目标选择方法在父类 `Skill_307`。`11801`、`11802`、`30302` 有额外选牌流程，`11102` 选择召唤物而非玩家/怪物，均不直接施放。

## 实机验收清单（待完成）

| 场景 | 期望 |
| --- | --- |
| 合法玩家：行动列表、地图 | 释放区隐藏，鼠标或卡图任一角命中合法玩家，高亮，松开一次请求 |
| 合法怪物、超距怪物 | 卡图轻微透明；鼠标或任一角命中合法怪物即高亮，超距不高亮；怪物预览不拦截，超距松手回退原版 |
| 放回手牌栏 / 无目标放开 | 前者不发请求；后者显示原版流程 |
| 20007 双目标、二段选择、选效果牌 | 原版流程不受影响；21018/21019 仅独立手牌可直接使用 |
| 普通/潜能技能切换 | 目标类型及 HUD 图标随实际技能 ID 变化 |
| 原版发动技能按钮、原版技能键、G 键、Esc/右键 | 仅拦截支持的单目标技能；单击按钮后点击目标施放，或按住拖动并松开施放；无合法目标时取消；不创建新按钮 |
| 技能按钮图标 | 玩家目标显示治疗图标，怪物/敌方目标显示攻击图标；PvP 仅显示攻击图标 |
| 地块效果牌 | 单目标地块牌拖到合法地块时显示原版高亮，松开直接使用；多地块牌保留原版选择 |
| 建筑牌 | 单击或拖动瞄准空建筑位，高亮与建筑预览稳定，停留一秒显示地块资料；快速切换地块、离开或取消时清理预览；已占用建筑位不作为合法目标 |
| 怪物信息提示框 | 原版圆角外框自动扩高，完整包围怪物属性/Buff 和提示文字 |
| 原版技能与快捷技能互斥 | 一次请求、两者遵守可用状态，下一次有效操作后恢复 |
| 快捷效果牌面板 | 展开/收起、按玩家/怪物/地块/建筑分类、玩家目标细分、排除战斗牌、缩略图、数量、悬停名称、选中框、确认按钮状态 |
| 面板卡牌目标 | 玩家/怪物/地块/建筑合法目标直接使用；无效对象红色高亮并显示不可用，空白点击取消 |
| 自身效果牌 | 选择后底部确认按钮变亮，点击只发送一次原版使用请求 |
| 原版按键设置、SmartScreenshots 同时安装 | 检查原版设置分组不重叠，单键/组合键、冲突提示、即时保存、关闭/重新打开后恢复 |
| 彩色目标提示 | 普通目标名红色，卡牌/技能名绿色，昵称 UBB 格式正确且字号有界，中文空格、怪物编号正确，边缘不越界，取消/无目标/松手立即隐藏，不发送快捷短语 |
| 标记、移动、点击玩家、其他窗口 | 不发标记请求，不影响正常操作 |
| 分辨率、UI 缩放、左栏折叠 | 检查鼠标优先、四角后备、多个角命中时的优先级、实际手牌边界、左栏命中、原版技能按钮锚点、连线与高亮 |
| 断线重连、场景切换、禁用/卸载 | 清理捕获监听、原版按钮临时锁、瞄准线及高亮；无自动补发请求 |
| HybridCLR 缺失成员、服务器拒绝 | 记录警告，停止对应快捷功能，不自动重试；如已进入请求阶段原版状态需等待游戏恢复 |


## v1.4.0 快捷效果牌面板

- `Features/CardSelectionPanel.cs` 创建独立 FairyGUI 面板，采用 BattleCamera 的深色半透明背景、金色边框与左对齐标题；展示手牌缩略图、数量、悬停名称及选中框。
- `Features/AimService.Cards.cs` 负责面板卡牌可用性、单目标瞄准、地块/建筑瞄准、自身卡牌确认，以及原版 `RequestUseEffectCardC2S` 提交。
- `Features/Targeting.cs` 为面板瞄准提供候选目标检测；合法目标沿用原版高亮，不合法目标改为红色，并保留射线。地块红色状态通过 `PlatformFrame.Stamp` 的材质属性块显示，退出时恢复原状态。
- `Features/TargetPreview.cs` 增加地块目标提示和「不可用」状态行；面板瞄准不显示怪物信息组件。
- `Features/AimService.Skills.cs` 将技能目标图标放在原版技能按钮左侧，复用原版粉色标记按钮资源；徽标只提供悬停提示，不提交技能操作，也不受冷却遮罩影响。
- 快捷面板仅将单目标玩家/怪物、单地块、建筑和自身卡牌设为可用；不支持的卡牌仍显示为禁用。需要多地块选择的卡牌保留原版流程。


## Mod 启动入口与生命周期（已核对）

当前项目已经具备完整的 Mod 启动与逐帧更新链路，无需额外猜测或补写启动 API：

- `ModEntry.Main()` 调用 `SdkManifest.ExportSidecar()`，随后通过 `ModBase.Run(new DirectTargetCastMod(), tag: "DirectTargetCast")` 启动 Mod。
- `DirectTargetCastMod.OnInitialize()` 创建 `AimService` 并初始化配置。
- `DirectTargetCastMod.OnUpdate()` 每帧调用 `AimService.Tick()`，驱动技能、手牌和快捷效果牌面板。
- `DirectTargetCastMod.OnUnload()` 清理按键监听并释放 `AimService`。

以上链路已通过项目源码核对。当前仍未完成 .NET 编译和游戏实机验证，不能据此宣称 DLL 已经能够在游戏中正常运行。

## v1.4.1 按目标对象分类

- 快捷效果牌面板不再按 `CardType` 原始枚举分组，而是按目标对象分类：玩家自身、玩家队友、玩家自身/队友、敌方/其他玩家组合、怪物、玩家/怪物、地块、建筑。
- 玩家子分类直接读取 `CardInfoConfigure.IsContainSelf`、`IsFriendly` 和 `IsHostile`；目标类型读取 `IsContainPlayer`、`IsContainMonster` 与 `CardTargetType`。
- 过滤 `CardType.Attack`、`Defend`、`Counter` 战斗牌；只显示可识别的目标效果牌及建筑牌。`CardTargetType.Self` 的非战斗自用卡仍归入「玩家 · 自身」。
- 本次只调整列表分组和过滤，不改变卡牌可用性、目标候选、距离判断或原版施放请求。


## v1.4.2 界面与治疗/伤害预览

- `Features/CardSelectionPanel.cs` 为卡牌缩略图增加独立透明命中层。卡面自身及其子组件不再拦截输入，点击由命中层处理，名称提示使用 FairyGUI `GObject.tooltips`；分组容器保持 touchable，使子卡牌的点击/悬停事件能够到达。建筑牌悬停时调用原版 `IShowHandCardInfo.ShowCardInfo/HideCardInfo`。布局使用缩放后的实际显示尺寸居中，标题字号提高到 30。
- `Features/AimService.Skills.cs` 使用自绘圆形技能徽标，保留阴影、双层圆形边框及图标，仅将底色改为粉红色。图标使用 `UIExpression_Com_ChatMenu.image_HP/image_Attack` 的原始 NTexture，按纹理宽高比适配，不进行非等比压缩。徽标本身使用 `tooltips` 显示当前技能目标类别，点击回调为空，不提交技能操作。
- 新增 `Features/CardImpactPreview.cs`。基础伤害从 `Card.CardDescription(playerId, handCardData)` 解析，因该重载已调用原版 `ChangeCardAttackDescription`，会包含玩家当前 `CardAddAttack`。目标为怪物时，额外伤害计算为：基础伤害 + 标记存在时的固定 1 点 + 忍术飞镖(50045)持有时的标记层数 + 贯穿之铳(50039)持有时的目标当前防御 + 脆弱中枢(10141101)当前进度 - 逆鳞(10261101)层数×2 - 灰烬(10531201)层数 - 稳定中枢(10551101)层数，结果下限为 0。标记层数读取 `BattleProperty.MarkCount`（注册 Buff ID 10006），筹码持有状态读取 `RoomPlayer.SelectedRelics`，目标减伤读取 `BuffContainer.GetBuff(id).Progress`。
- 友方玩家治疗量从卡牌描述的 `heal/cure/recover/restore/hp/health` 数值标签或中文描述提取；`Card_21006` 在描述没有数值标签时使用源码确认的 `Params[1]`。预计有效治疗量按目标缺失生命值封顶。未能从描述或已确认实现读取到数值时不显示估算，不猜测 Params 索引。
- `Features/AimService.Cards.cs` 将同一估算逻辑接入正常手牌拖动和快捷面板指向；`Features/TargetPreview.cs` 在原版提示文字下方增加独立的 UBB 颜色数值行。快捷面板无怪物信息卡片时只显示目标提示和估算；正常拖牌仍保留怪物属性/Buff 面板。
- 所有估算仅用于本地 UI，不修改卡牌效果、原版请求或服务器结算。特殊卡牌的多段/条件伤害、持续伤害、随机伤害、治疗转化等效果若没有可识别的即时数值描述，不显示估算。


## v1.4.3 界面交互修正

- 快捷卡牌分组容器由不可触摸改为可触摸但不遮挡子项，使透明命中层能够收到 FairyGUI 点击和悬停事件；命中层悬停时显示卡牌名称，并为实现 `IShowHandCardInfo` 的建筑牌调用原版建筑信息提示。
- 快捷卡牌面板的显示条件不再要求本地玩家当前可行动；面板在战斗手牌可用时保持显示，`CanAct` 只用于控制卡牌是否可选/可用，非本地回合显示禁用状态。
- 标题宽度调整为 330、高度 54、字号 30，避免字号增加后文字被裁切。
- 技能目标徽标恢复自绘圆形底座，只将原有圆形层改为粉红配色；徽标容器自身负责悬停提示，不替换为原版按钮资源。
- `AssemblyInfo.cs` 的 ModManifest 版本与 csproj、JSON 和 ModBase 版本统一为 1.4.3。


## v1.4.4 窗口状态、提示及怪物预选拖放

- `CardSelectionPanel.Tick` 将面板可用性与当前可见状态分开：CardWindow、BattleSelectMonsterWindow、SkillWindow、模态等待层或手牌拖动期间仅隐藏根组件，不清空分组和展开状态。窗口关闭后重新显示；即使手牌 UI 层暂时被卸载并重建，也通过 `Clear(preserveExpanded: true)` 保留展开偏好。`AimService.Detach` 在临时脱离 UI 时不再销毁 `CardSelectionPanel` 实例，最终卸载时才 Dispose。
- FairyGUI 的 `GObject.tooltips` 依赖 `UIConfig.tooltipsWin`。热更新源码未找到游戏为该属性设置默认值的调用，因此 `Features/LocalTooltip.cs` 新增本地提示组件，直接在 `GRoot` 上显示深色圆角提示，并按鼠标位置自动避开屏幕边缘。快捷卡牌悬停显示名称并继续调用原版 `IShowHandCardInfo.ShowCardInfo/HideCardInfo`；技能徽标的悬停提示显示当前目标类别。
- 技能徽标仍是自绘圆形，不替换原版按钮资源。外层增加黑色圆形描边，主底色使用 `#ff2c91`，图标使用原始 NTexture、白色不透明显示并按原始宽高比适配。
- 对 `CardType.Effect + CardTargetType.Target + IsContainMonster` 卡牌，拖动开始后保留原版 `CardScope(true)` 打开的 `BattlePreMonsterWindow`，不再调用 `CardScope(false)` 关闭预览。`TryGetPreMonsterTarget` 使用 `UIBattlePreMonsterWindow.list_Monster` 的实际行位置和 `UIButton_MonsterItem.data` 读取目标 ID，并再次与原版 `Card.GetTargetPlayers()` 候选列表核对。拖到预选窗口中的合法怪物行时直接调用原版 `RequestUseEffectCardC2S`；拖到预选窗口空白区域时移入原版释放区，继续由原版 `CardAction` 打开 `BattleSelectMonsterWindow`；拖到窗口以外时，原有地图玩家/怪物直接瞄准逻辑继续运行。
- `Targeting.SetPreviewMonsterHover` 复用原版 `CharacterAnimator.OnMarkHoverEnter/Exit` 高亮；预选窗口目标提示仅显示名称和卡牌预计伤害，不重复显示怪物属性面板。
- `Features/AimService.Cards.cs` 统一直接目标提交逻辑，预选窗口目标与原有卡图四角/鼠标命中目标共用原版请求、操作锁、已用卡牌列表和清理流程。取消、无效目标、窗口外释放及场景切换时清理预选窗口和高亮。
- `Features/LocalTooltip.cs` 为新增文件；`CardSelectionPanel.cs`、`AimService.Cards.cs`、`AimService.Skills.cs`、`AimService.cs`、`Targeting.cs` 为修改文件。SDK 继续使用 CesiumLoader 4.1.14。


## v1.4.5 面板显示控制与手牌点击瞄准

- `NativeContext.IsQuickPanelBlocked` 通过 `UIManager` 缓存字段检查 `FightWindow`、`LandShopWindow`、`RelicWindow` 是否显示。面板只隐藏根组件，不清除 `_expanded`，这些透明窗口关闭后恢复原状态。
- 新增 `cards.panel.enabled` 配置项，默认开启；关闭时只停用快捷面板，不停用原版手牌的指向功能。新增 `cards.panel.toggleShortcut`，默认 `F8`，并在原版按键设置分组中增加第二行。
- `CardSelectionPanel.ToggleExpanded()` 由快捷键调用；标题按钮仍然可用。
- `AimService.Cards` 为原版手牌卡片注册 `onClick` 捕获。仅当 `GetCard` 识别为单目标玩家/怪物效果牌且原版 `UsableCards` 允许时，单击（未拖动）进入瞄准。`DisplayCard()` 暂时保留卡牌抬起状态，目标点击由 `Stage.onTouchEnd` 捕获并取消原始 UI 点击；合法目标调用原版 `RequestUseEffectCardC2S`。地块、建筑和自身卡牌不走此点击流程。
- `Targeting.DetectSkillHit`、`DetectCardHit` 返回目标 ID 与合法状态。非法但可识别的目标继续使用原版高亮并染红；`SkillAimLine.SetInvalid` 将 1013 号原版射线染红。目标为空时 `TargetPreview.ShowInstruction` 显示左键操作说明；技能、快捷面板及原版手牌点击瞄准均更新提示。
- 原版手牌拖动的普通地块效果牌及建筑牌使用 `DetectPanelLand` 返回候选地块与合法状态；合法建筑位置显示原版建筑预览，提示文本显示地块名称，松开后提交原版地块/建筑请求。非法地块显示红色高亮与「不可用」，释放时回退原版选择流程。检测时允许原版 `BattleLandTipWindow` 覆盖在地块上，避免地块名称提示出现后反而挡住地块命中。
- 修复快捷面板 `Rebuild` 中卡牌动作绑定变量，确保每个卡牌条目持有对应 `CardAction`。
- 需要实机验证：FightWindow/LandShopWindow/RelicWindow 显隐、F8 冲突检测、单击卡牌后移动鼠标、左侧玩家行/地图怪物命中、非法目标红色射线、建筑地块名称与放置。


## v1.4.6 技能徽标与建筑牌单击瞄准

- `Features/AimService.Skills.cs` 保留自绘技能徽标结构，只将黑色外圈加厚：外圈占满 58×58 UI 单位，粉色内圆缩至 50×50，形成约 4 UI 单位的黑色描边（约 1 mm 的视觉厚度）。图标、底色、阴影及点击行为不变。
- `Features/LocalTooltip.cs` 将本地提示文字字号从 18 提高到 20，并相应增加提示框高度与宽度估算，技能目标类型提示与卡牌名称提示使用同一字号。
- `Features/AimService.Cards.cs` 扩展原版手牌 `onClick` 捕获：除原有单目标玩家/怪物效果牌外，识别 `CardType.Build` 且动作继承 `Card_Building` 的建筑牌。单击建筑牌后保留卡牌抬起状态并创建指向射线；通过 `Targeting.DetectPanelLand` 检测地块，要求 `LandBuildingManager` 确认地块有可用空建筑位，复用 `Card_Building.ShowLandBuildingPreview` 显示预览。再次左键点击合法地块时，按原版 `CardLogic.RequestUseEffectCardC2S` 参数提交地块 ID 与可用建筑 ID 列表；无效地块保持红色提示，点击非地块区域取消。
- 建筑牌的单击瞄准不改变原版拖动放置、快捷面板放置及普通地块效果牌流程；自身/队友/怪物目标卡牌原有点击瞄准行为保持不变。
- 新增实机验收重点：建筑牌单击后射线是否出现；合法空位是否高亮并显示预览；无效/占用地块是否保持红色且不提交；点击空白区域是否取消；提交后手牌和建筑预览是否正确清理。

本次仍需使用当前游戏版本的 SDK 与游戏引用程序集编译，并进入游戏验证 UI 单位对应的描边视觉厚度及建筑牌实际放置请求。

## v1.4.7 提示文字与手牌单击动画修正

- `Features/LocalTooltip.cs` 支持按用途设置字号。技能目标徽标悬停提示使用 28 UI 字号，提示框宽度和高度根据字号重新计算；快捷卡牌名称提示仍使用默认 20 UI 字号。
- `Features/TargetPreview.cs` 将原版 `UIExpression_Com_Preview.txt_Tip` 的基础文字颜色显式重置为白色，并在整句外层增加白色 UBB 标签。对象名称单独使用红色，效果牌/技能名称单独使用绿色，固定连接文字保持白色。玩家昵称中的自带颜色标签会被剥离，避免覆盖目标名称红色。
- `Features/AimService.Cards.cs` 移除单击手牌进入瞄准时额外调用的 `UIHandCard_Button_Card.DisplayCard()`。该方法会再次触发原版 `ZoomInCard()` 和移动补间，可能让卡牌在面板内出现不必要的跳动。单击瞄准直接沿用鼠标悬停时的卡牌状态；取消时仍调用原版 `ZoomOutCard()` 恢复手牌位置，施放请求及建筑放置请求不变。
- 本次不修改卡牌效果、目标筛选、预计伤害/治疗计算、原版网络请求或技能操作流程。
- 实机验收重点：技能徽标悬停文字在不同 UI 缩放下是否足够清晰；中文/英文/日文提示的固定文本是否为白色、目标名称红色、卡牌/技能名称绿色；单击效果牌和建筑牌后卡牌是否不再额外跳到屏幕角落，取消瞄准是否正常回到手牌位置。

## 本地化资源

`Resources/lang/` 中有 `zh_cn.json`、`zh_tw.json`、`en_us.json`、`ja_jp.json`、`ko_kr.json` 五种语言。采用 Minecraft 式的扁平 JSON 字典，键使用小写单词和下划线（例如 `skill_target_monster`、`target_use_action`）。`Build/Languages.targets` 在构建时将 JSON 原文编入 `CompiledLanguages.g.cs`，`Localization/Lang.cs` 使用已有 CesiumJson 解析，按 `GameSettings.languageType` 选择语言。缺失项依次回退到简体中文、英语、键名；无须额外 DLL，不依赖 HybridCLR 的 manifest resource stream。修改 JSON 后重新编译即可，运行时不需要额外安装语言文件，也不支持外部语言文件热重载。

`Lang.Get(key)` 读取普通文本，`Lang.Format(key, ...)` 处理 `{0}`、`{1}` 等位置占位符，翻译时保持占位符的集合（允许调整顺序）。目标颜色标签仍由 C# 生成。`Lang.For(locale,key)` 供 SDK 的三语配置说明使用。游戏原生名字、Buff 描述和卡牌描述继续使用原版本地化；解析原版伤害描述的正则表达式、配置键、程序集元数据等不属于运行时译文。增加键时同步维护五份 JSON。

检查：五份文件的键必须一致且值为非空字符串；格式模板在所有语言中使用相同的位置占位符。实机切换语言后检查技能徽标、快捷牌分组、目标提示、按键设置。较长文本由原生 FairyGUI 自动换行或缩放，不再使用只够容纳通用标题的固定宽度。


## v1.5.1 技能目标提示

技能徽标的悬停文字同步写入原版 `UIHandCard_Com_Skill` 容器、`image_Tip`、`image_Hover` 及 Mod 徽标的 `tooltips`，使用 `Lang` 从五种语言 JSON 读取目标类别。离开当前适配技能或销毁界面时恢复原版图标的初始 tooltip，避免污染原版 UI。


## v1.5.1 原版技能目标提示

技能目标文字通过 `Lang.Get` 从 `Resources/lang/*.json` 读取。`AimService.Skills` 将该文字同步写入原版 `UIHandCard_Com_Skill` 容器、`image_Tip`、`image_Hover` 以及 Mod 徽标自身的 `GObject.tooltips`。设置新文字前保存原始 tooltip，离开适配技能或销毁徽标时恢复，避免把 Mod 文本残留在原版 UI 上。


## v1.5.2 怪物拖放与预选列表独立开关

- 新增 `cards.drag.monster_direct.enabled`，默认 `true`。仅控制原版手牌物理拖动时，是否允许通过卡图/鼠标命中地图上的怪物；关闭后不会直接命中地图怪物，但混合目标卡仍可直接命中合法玩家。此开关不影响快捷效果牌面板、手牌单击瞄准或技能瞄准。
- 新增 `cards.drag.monster_preselect.enabled`，默认 `true`。仅控制怪物目标效果牌物理拖动时，是否通过 `CardScope(true)` 显示原版 `BattlePreMonsterWindow`，并允许拖到列表具体怪物行直接提交。关闭后立即关闭该预览，避免它拦截地图射线或拖放。
- 两项设置互相独立：直接地图拖放关闭、预选列表开启时，只能通过列表行直接选择怪物；直接地图拖放开启、预选列表关闭时，地图目标仍可直接命中；两项均关闭时，怪物目标拖放回退到原版 `BattleSelectMonsterWindow`。玩家目标、地块和建筑牌的拖动规则不变。
- `AimService.Configure` 在两项设置运行时发生变化时，安全取消当前 Mod 接管的怪物拖动并恢复原版拖动流程，避免一次拖动跨越两种目标模式。
- `Targeting.DetectCardHit/DetectCard` 增加仅供物理手牌拖动使用的 `allowMonster` 参数；关闭时直接忽略地图怪物命中，但保留混合目标卡对玩家的命中。其他调用默认允许怪物，因而快捷面板和单击瞄准行为不变。
- 新增两项设置的简体中文、繁体中文、英语、日语、韩语说明。
