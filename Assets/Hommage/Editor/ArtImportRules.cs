using UnityEditor;

namespace Hommage.EditorTools
{
    /// <summary>
    /// Import settings for the battlefield backdrops (Resources/BattlefieldArt): kept at their own size (no rounding to a
    /// power of two, which would stretch them), no mipmaps, clamped at the edges, smooth when scaled up.
    /// </summary>
    public sealed class ArtImportRules : AssetPostprocessor
    {
        /// <summary>Bump to reimport the art with changed settings.</summary>
        public override uint GetVersion() => 1;

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/Hommage/Art/Resources/BattlefieldArt/")) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = false;
            importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            importer.filterMode = UnityEngine.FilterMode.Bilinear;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
        }
    }
}
