using UnityEditor;
using UnityEngine;

namespace MysteryGame.EditorTools
{
    /// <summary>
    /// Import settings for the game audio in Resources/Audio (copied by tools/import_audio.py):
    /// music streams from disk as Vorbis (the source WAVs are large), SFX are small, mono and decompressed
    /// on load so they play instantly.
    /// </summary>
    public sealed class AudioImportSettings : AssetPostprocessor
    {
        private const string MusicFolder = "Assets/Resources/Audio/Music/";
        private const string SfxFolder = "Assets/Resources/Audio/Sfx/";

        private void OnPreprocessAudio()
        {
            string path = assetPath.Replace('\\', '/');
            bool music = path.StartsWith(MusicFolder);
            bool sfx = path.StartsWith(SfxFolder);
            if (!music && !sfx) return;

            var ai = (AudioImporter)assetImporter;
            var s = ai.defaultSampleSettings;
            if (music)
            {
                ai.forceToMono = false;
                ai.loadInBackground = true;
                s.loadType = AudioClipLoadType.Streaming;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.6f;
            }
            else
            {
                ai.forceToMono = true;
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = AudioCompressionFormat.ADPCM;
            }
            s.preloadAudioData = sfx;
            ai.defaultSampleSettings = s;
        }
    }
}
