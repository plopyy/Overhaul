using System.IO;
using System.Linq;
using UnityEngine;

namespace Overhaul.Endgame
{
    // The sound played when the corruption (threat) event starts: demonic whispers with a Fallen Valkyrie wingspin release
    // (embedded WAV, Assets/corruption_start.wav). Played flat (2D) for the local player who set it off, through the SFX mixer.
    internal static class CorruptionSound
    {
        static AudioClip clip;

        static AudioClip Clip()
        {
            if (clip) return clip;
            using (var stream = typeof(CorruptionSound).Assembly.GetManifestResourceStream("Overhaul.Assets.corruption_start.wav"))
            using (var reader = new BinaryReader(stream))
            {
                // PCM 16-bit WAV: walk the chunks to "fmt " and "data".
                reader.ReadBytes(12); int channels = 2, rate = 44100; float[] samples = null;
                while (stream.Position < stream.Length)
                {
                    var id = new string(reader.ReadChars(4)); int size = reader.ReadInt32();
                    if (id == "fmt ") { reader.ReadInt16(); channels = reader.ReadInt16(); rate = reader.ReadInt32(); reader.ReadBytes(size - 8); }
                    else if (id == "data") { samples = new float[size / 2]; for (int i = 0; i < samples.Length; i++) samples[i] = reader.ReadInt16() / 32768f; break; }
                    else reader.ReadBytes(size + (size & 1));
                }
                if (samples == null) return null;
                clip = AudioClip.Create("Overhaul corruption start", samples.Length / channels, channels, rate, false); clip.SetData(samples, 0);
            }
            return clip;
        }

        internal static void Play()
        {
            if (ZNet.instance && ZNet.instance.IsDedicated()) return;
            var c = Clip(); if (!c) return;
            var go = new GameObject("Overhaul corruption sound"); var audio = go.AddComponent<AudioSource>();
            audio.clip = c; audio.spatialBlend = 0; audio.volume = 1;
            if (AudioMan.instance) audio.outputAudioMixerGroup = AudioMan.instance.m_masterMixer.FindMatchingGroups("SFX").FirstOrDefault();
            audio.Play(); Object.Destroy(go, c.length + .5f);
        }
    }
}
