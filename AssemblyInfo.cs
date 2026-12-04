using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.4.0",
    "Glyceryl6",
    "新增按 CardType 分类的快捷效果牌面板，支持指向施放与自身确认，技能目标图标独立显示。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
