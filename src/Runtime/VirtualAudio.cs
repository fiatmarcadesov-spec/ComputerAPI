using System;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// PC speaker beep synthesis and AudioClip playback attached to the 386 speakers (with fallback).
    /// </summary>
    internal sealed class VirtualAudio : IVirtualAudio, IDisposable
    {
        private readonly GameObject _fallbackHost;
        private AudioSource _source;
        private AudioClip _activeBeep;

        public float Volume { get; set; }

        public VirtualAudio(GameObject fallbackHost)
        {
            _fallbackHost = fallbackHost;
            Volume = 0.5f;
        }

        private AudioSource EnsureSource()
        {
            if (_source != null) return _source;

            GameObject anchor = I386Bridge.TryGetSpeakersObject();
            if (anchor != null)
            {
                GameObject spkGo = new GameObject("ComputerAPI_Speaker");
                spkGo.transform.SetParent(anchor.transform, false);
                spkGo.transform.localPosition = Vector3.zero;
                _source = spkGo.AddComponent<AudioSource>();
                _source.spatialBlend = 1f;
                _source.minDistance = 0.5f;
                _source.maxDistance = 8f;
                _source.rolloffMode = AudioRolloffMode.Linear;
            }
            else if (_fallbackHost != null)
            {
                _source = _fallbackHost.AddComponent<AudioSource>();
                _source.spatialBlend = 0f;
            }

            if (_source != null)
            {
                _source.playOnAwake = false;
            }
            return _source;
        }

        public void Beep(float frequencyHz, int durationMs)
        {
            AudioSource src = EnsureSource();
            if (src == null) return;

            frequencyHz = Mathf.Clamp(frequencyHz, 40f, 8000f);
            durationMs = Mathf.Clamp(durationMs, 15, 2000);

            int sampleRate = 22050;
            int samples = Math.Max(1, (sampleRate * durationMs) / 1000);
            float[] data = new float[samples];
            float step = frequencyHz / sampleRate;
            float phase = 0f;
            int fadeSamples = Math.Min(samples / 4, 64);

            for (int i = 0; i < samples; i++)
            {
                float wave = phase < 0.5f ? 0.35f : -0.35f;
                float env = 1f;
                if (fadeSamples > 0)
                {
                    if (i < fadeSamples) env = (float)i / fadeSamples;
                    else if (i >= samples - fadeSamples) env = (float)(samples - i) / fadeSamples;
                }
                data[i] = wave * env;
                phase += step;
                if (phase >= 1f) phase -= 1f;
            }

            if (_activeBeep != null)
            {
                UnityEngine.Object.Destroy(_activeBeep);
            }

            _activeBeep = AudioClip.Create("PCBeep", samples, 1, sampleRate, false);
            _activeBeep.SetData(data, 0);
            src.PlayOneShot(_activeBeep, Mathf.Clamp01(Volume));
        }

        public void PlayClip(AudioClip clip, float volumeScale = 1f)
        {
            if (clip == null) return;
            AudioSource src = EnsureSource();
            if (src == null) return;
            src.PlayOneShot(clip, Mathf.Clamp01(Volume * volumeScale));
        }

        public void Stop()
        {
            if (_source != null)
            {
                _source.Stop();
            }
        }

        public void Dispose()
        {
            if (_activeBeep != null)
            {
                UnityEngine.Object.Destroy(_activeBeep);
                _activeBeep = null;
            }
            if (_source != null)
            {
                if (_source.gameObject != _fallbackHost)
                {
                    UnityEngine.Object.Destroy(_source.gameObject);
                }
                else
                {
                    UnityEngine.Object.Destroy(_source);
                }
                _source = null;
            }
        }
    }
}
