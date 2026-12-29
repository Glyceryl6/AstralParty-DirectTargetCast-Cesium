using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "效果牌与技能指向施放",
    "1.9.1",
    "Glyceryl6",
    "右键选择地图目标或行动栏中的玩家，直接使用卡牌和技能，轻松切换同格目标，还可跳过效果牌和建筑牌的翻牌动画。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.UI,
    SdkVersion = "4.1.14")]
