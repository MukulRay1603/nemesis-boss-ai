using UnityEditor;
using UnityEngine;

/// <summary>
/// Import settings for the synthesized audio in Resources/Audio (tools/make_audio.py):
/// music loops stay compressed in memory at a modest quality to keep the web build small;
/// short effects decompress on load so they play without delay.
/// </summary>
public class AudioImport : AssetPostprocessor
{
    void OnPreprocessAudio()
    {
        if (!assetPath.Replace(System.IO.Path.DirectorySeparatorChar, '/').Contains("/Resources/Audio/")) return;
        var imp = (AudioImporter)assetImporter;
        bool music = System.IO.Path.GetFileName(assetPath).StartsWith("music_");
        var s = imp.defaultSampleSettings;
        s.compressionFormat = AudioCompressionFormat.Vorbis;
        s.loadType = music ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
        s.quality = music ? 0.45f : 0.6f;
        s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
        imp.defaultSampleSettings = s;
        imp.loadInBackground = false;   // both music layers must be ready when they start together
    }
}
