using System;
using System.IO;
using UnityEngine;

namespace T2
{
    // Spelar in röstuppdraget som 16 kHz mono och lämnar ut WAV-bytes (Gemini tar emot ljud direkt).
    public class MicRecorder
    {
        const int Rate = 16000;
        const int MaxSeconds = 10;
        AudioClip clip;
        string device;
        readonly float[] probe = new float[512];

        public bool Recording { get; private set; }

        public bool Begin()
        {
            if (Microphone.devices.Length == 0) return false;
            device = Microphone.devices[0];
            clip = Microphone.Start(device, false, MaxSeconds, Rate);
            Recording = clip != null;
            return Recording;
        }

        // Toppnivå 0–1 för nivåmätaren i HUD:en
        public float Level()
        {
            if (!Recording) return 0f;
            int pos = Microphone.GetPosition(device);
            if (pos < probe.Length) return 0f;
            clip.GetData(probe, pos - probe.Length);
            float peak = 0f;
            foreach (var s in probe) peak = Mathf.Max(peak, Mathf.Abs(s));
            return peak;
        }

        public byte[] End(out float seconds)
        {
            seconds = 0f;
            if (!Recording) return null;
            int pos = Microphone.GetPosition(device); // måste läsas före End()
            Microphone.End(device);
            Recording = false;
            if (pos <= 0) return null;
            var samples = new float[pos * clip.channels];
            clip.GetData(samples, 0);
            seconds = pos / (float)Rate;
            return ToWav(samples, clip.channels, Rate);
        }

        static byte[] ToWav(float[] samples, int channels, int rate)
        {
            using var ms = new MemoryStream(44 + samples.Length * 2);
            using var w = new BinaryWriter(ms);
            int dataLen = samples.Length * 2;
            w.Write(new[] { 'R', 'I', 'F', 'F' });
            w.Write(36 + dataLen);
            w.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            w.Write(16);
            w.Write((short)1);
            w.Write((short)channels);
            w.Write(rate);
            w.Write(rate * channels * 2);
            w.Write((short)(channels * 2));
            w.Write((short)16);
            w.Write(new[] { 'd', 'a', 't', 'a' });
            w.Write(dataLen);
            foreach (var s in samples) w.Write((short)(Mathf.Clamp(s, -1f, 1f) * short.MaxValue));
            w.Flush();
            return ms.ToArray();
        }
    }
}
