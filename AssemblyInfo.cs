using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.4.2",
    "Glyceryl6",
    "快捷效果牌按目标对象分类，排除战斗牌，支持指向施放与自身确认，技能目标图标独立显示。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
