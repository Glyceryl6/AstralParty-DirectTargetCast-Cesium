using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.6.7",
    "Glyceryl6",
    "点击地图上的怪物、队友或地块，直接选择可用效果牌或建筑牌；关闭选择窗口后仍可继续选择目标。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
