using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.5.1",
    "Glyceryl6",
    "快捷效果牌按目标对象分类，排除战斗牌，支持指向施放与自身确认，技能图标悬停显示具体目标类型，建筑牌支持原版手牌单击瞄准。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
