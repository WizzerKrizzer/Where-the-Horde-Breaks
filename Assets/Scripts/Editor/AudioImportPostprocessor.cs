using System.IO;
using UnityEditor;
using UnityEngine;

namespace TowerDefense.Editor
{
    /// <summary>
    /// Automatically configures Unity audio import settings for all clips under Assets/Resources/Audio/:
    /// - Reactive SFX &amp; stingers (non-ambient): DecompressOnLoad + PCM (zero decode latency, zero codec smear).
    /// - Ambient loops (ambient_*): Streaming + Vorbis (low memory footprint).
    /// </summary>
    public sealed class AudioImportPostprocessor : AssetPostprocessor
    {
        private void OnPreprocessAudio()
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return;
            }

            var normalized = assetPath.Replace('\\', '/');
            if (!normalized.StartsWith("Assets/Resources/Audio/"))
            {
                return;
            }

            var importer = (AudioImporter)assetImporter;
            var fileName = Path.GetFileNameWithoutExtension(normalized).ToLowerInvariant();
            var isAmbient = fileName.StartsWith("ambient_");

            // Keep mono/stereo exactly as authored by process_sfx.py
            importer.forceToMono = false;
            importer.loadInBackground = isAmbient;
            importer.ambisonic = false;

            var settings = importer.defaultSampleSettings;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;

            if (isAmbient)
            {
                settings.loadType = AudioClipLoadType.Streaming;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = 0.85f;
            }
            else
            {
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.PCM;
                settings.quality = 1.0f;
            }

            importer.defaultSampleSettings = settings;
        }
    }
}
