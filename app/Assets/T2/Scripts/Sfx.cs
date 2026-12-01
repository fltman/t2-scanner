using System.Collections.Generic;
using UnityEngine;

namespace T2
{
    // Ljudeffekterna ligger i Resources/Audio (genererade en gång med tools/make-sfx.mjs).
    public class Sfx : MonoBehaviour
    {
        static readonly string[] Names = { "boot", "scan", "lock", "data", "match", "threat", "servo", "hum", "select", "error", "listen", "acquired", "glitch" };
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        AudioSource oneShots;

        void Awake()
        {
            foreach (var n in Names)
            {
                var c = Resources.Load<AudioClip>("Audio/" + n);
                if (c) clips[n] = c;
                else Debug.LogWarning("[T2] ljud saknas: " + n);
            }
            oneShots = gameObject.AddComponent<AudioSource>();
            oneShots.playOnAwake = false;
            oneShots.spatialBlend = 0f;
        }

        public void Play(string name, float volume = 1f)
        {
            if (clips.TryGetValue(name, out var c)) oneShots.PlayOneShot(c, volume);
        }

        public AudioSource Loop(string name, float volume)
        {
            if (!clips.TryGetValue(name, out var c)) return null;
            var s = gameObject.AddComponent<AudioSource>();
            s.clip = c;
            s.loop = true;
            s.volume = volume;
            s.spatialBlend = 0f;
            s.Play();
            return s;
        }

        public void Stop(AudioSource s)
        {
            if (s) Destroy(s);
        }
    }
}
