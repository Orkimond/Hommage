using UnityEditor;
using UnityEngine;

namespace Hommage.EditorTools
{
    /// <summary>
    /// Import settings for the game's audio: music streams from disk as Vorbis (small in builds, little memory);
    /// short effects are decompressed on load so they play instantly.
    /// </summary>
    public sealed class AudioImportRules : AssetPostprocessor
    {
        /// <summary>Bump to reimport the audio with changed settings.</summary>
        public override uint GetVersion() => 1;

        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/Hommage/Audio/")) return;
            var importer = (AudioImporter)assetImporter;
            var settings = importer.defaultSampleSettings;
            if (assetPath.Contains("/Music/"))
            {
                settings.loadType = AudioClipLoadType.Streaming;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = 0.55f;
                importer.forceToMono = true;
            }
            else
            {
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = 0.7f;
            }
            importer.defaultSampleSettings = settings;
        }
    }
}
