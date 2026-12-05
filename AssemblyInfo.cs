using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.4.8",
    "Glyceryl6",
    "快捷效果牌按目标对象分类，排除战斗牌，支持指向施放与自身确认，技能徽标描边加粗并放大提示文字，建筑牌支持原版手牌单击瞄准。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
