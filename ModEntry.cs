using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;

namespace DirectTargetCast {
    public static class ModEntry {
        public static void Main() {
            SdkManifest.ExportSidecar();
            ModBase.Run(new DirectTargetCastMod(), tag: "DirectTargetCast");
        }
    }
}
