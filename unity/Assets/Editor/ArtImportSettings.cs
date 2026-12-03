using UnityEditor;
using UnityEngine;

namespace MysteryGame.EditorTools
{
    /// <summary>
    /// Import settings for the game art in Resources (written by tools/import_art.py):
    /// readable as Texture2D by GameArt, alpha kept for the cut-out sprites, mipmaps so the sprites stay
    /// smooth when shrunk into small cards, clamped edges for TextureFit's "contain" mode.
    /// </summary>
    public sealed class ArtImportSettings : AssetPostprocessor
    {
        private static readonly string[] Folders =
        {
            "Assets/Resources/Characters/", "Assets/Resources/Backgrounds/", "Assets/Resources/Host/",
        };

        private void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            bool ours = false;
            foreach (var f in Folders) ours |= path.StartsWith(f);
            if (!ours) return;

            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = true;
            ti.sRGBTexture = true;
            ti.mipmapEnabled = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Trilinear;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
        }
    }
}
