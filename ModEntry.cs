using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;

namespace PointCast {
    public static class ModEntry {
        public static void Main() {
            SdkManifest.ExportSidecar();
            ModBase.Run(new PointCastMod(), tag: "PointCast");
        }
    }
}
