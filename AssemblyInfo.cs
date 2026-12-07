using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.6.8",
    "Glyceryl6",
    "点击地图上的怪物、队友或地块，直接选择卡牌或发动技能，还可跳过效果牌和建筑牌的翻牌动画。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
