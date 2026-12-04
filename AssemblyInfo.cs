using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.3.2",
    "Glyceryl6",
    "自动识别效果牌与建筑牌目标类型，保留主动技能目标规则，并预览怪物信息。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
