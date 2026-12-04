using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.3.1",
    "Glyceryl6",
    "将单目标效果牌、地块效果牌与主动技能直接指向合法目标施放，并预览怪物信息。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
