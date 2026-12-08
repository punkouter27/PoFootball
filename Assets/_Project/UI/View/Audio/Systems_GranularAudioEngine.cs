using System;
using System.Runtime.InteropServices;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Real-time granular & parametric DSP audio synthesizer (#11 — MetaSounds Grain Player analogue).
    /// Continuously synthesizes non-repetitive stadium crowd grain clouds, resonant
    /// tension formants, and procedural wind/rain textures using OnAudioFilterRead on
    /// Desktop/Android and our WebAudio .jslib bridge on WebGL.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_GranularAudioEngine : MonoBehaviour, Systems_IInjectableView
    {
        private const int GRAIN_SLOTS = 12;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void PoFootball_WebAudio_Init();

        [DllImport("__Internal")]
        private static extern void PoFootball_WebAudio_Update(
            float crowdExcitement, float windIntensity, float masterGain, float reverbWet);

        [DllImport("__Internal")]
        private static extern void PoFootball_WebAudio_Dispose();
#endif

        private Systems_PresentationBudget _budget;
        private Systems_GameModel _game;
        private Systems_BallModel _ball;
        private Systems_WeatherModel _weather;
        private Systems_WindFieldModel _windField;
        private Systems_WinProbabilityModel _winProbability;

        private AudioSource _dspSource;
        private bool _dspActive;

        // Volatile DSP parameters written on main thread, read in audio thread.
        private volatile float _excitement;
        private volatile float _windIntensity;
        private volatile float _rainIntensity;
        private volatile float _masterGain;
        private volatile float _formantHz = 560f;

        // Audio-thread grain & biquad state (zero allocations).
        private readonly float[] _grainPhase = new float[GRAIN_SLOTS];
        private readonly float[] _grainSpeed = new float[GRAIN_SLOTS];
        private readonly float[] _grainAmp = new float[GRAIN_SLOTS];
        private float _lpState;
        private float _bpState;
        private uint _dspRng = 0x12345678u;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_GameModel game,
            Systems_BallModel ball,
            Systems_WeatherModel weather,
            Systems_WindFieldModel windField,
            Systems_WinProbabilityModel winProbability)
        {
            _budget = budget;
            _game = game;
            _ball = ball;
            _weather = weather;
            _windField = windField;
            _winProbability = winProbability;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            for (int slot = 0; slot < GRAIN_SLOTS; slot++)
            {
                _grainPhase[slot] = slot / (float)GRAIN_SLOTS;
                _grainSpeed[slot] = 0.00018f + (slot * 0.00003f);
                _grainAmp[slot] = 0.04f;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            PoFootball_WebAudio_Init();
            _dspActive = true;
#else
            _dspSource = gameObject.AddComponent<AudioSource>();
            _dspSource.playOnAwake = false;
            _dspSource.loop = true;
            _dspSource.spatialBlend = 0f;
            _dspSource.volume = 1f;
            // Silent carrier clip drives OnAudioFilterRead without asset dependencies.
            _dspSource.clip = AudioClip.Create("GranularCarrier", 2048, 1, 44100, false);
            _dspSource.Play();
            _dspActive = true;
#endif
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!_dspActive)
            {
                return;
            }

            float leverage = _game != null ? Systems_Leverage.Of(_game) : 0f;
            float flightBoost = (_ball != null && _ball.IsInFlight) ? 0.35f : 0f;
            float swing = _winProbability != null ? Mathf.Clamp01(Mathf.Abs(_winProbability.LastSwing) * 4f) : 0f;
            float targetExcitement = Mathf.Clamp01((leverage * 0.6f) + flightBoost + (swing * 0.5f));

            _excitement = Mathf.Lerp(_excitement, targetExcitement, Time.unscaledDeltaTime * 3.5f);
            _windIntensity = _windField != null
                ? Mathf.Clamp01(_windField.AmbientWind.magnitude / 14f)
                : 0.1f;
            _rainIntensity = (_weather != null && _weather.IsReady && _weather.Condition == Systems_WeatherCondition.Rain)
                ? _weather.Intensity
                : 0f;

            _masterGain = Systems_AudioSettings.CrowdBus * 0.55f;
            _formantHz = 440f + (_excitement * 680f) + (_windIntensity * 220f);

#if UNITY_WEBGL && !UNITY_EDITOR
            float reverbWet = Systems_AudioSettings.MicPerspective == Systems_MicPerspective.BoothDry ? 0f : 0.45f;
            PoFootball_WebAudio_Update(_excitement, _windIntensity + (_rainIntensity * 0.5f), _masterGain, reverbWet);
#endif
        }

        private void OnDestroy()
        {
            _dspActive = false;
#if UNITY_WEBGL && !UNITY_EDITOR
            PoFootball_WebAudio_Dispose();
#endif
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_dspActive || _masterGain <= 0.0005f)
            {
                return;
            }

            float gain = _masterGain;
            float excitement = _excitement;
            float wind = _windIntensity;
            float rain = _rainIntensity;
            float cutoff = Mathf.Clamp(_formantHz / 22050f, 0.01f, 0.42f);

            int sampleCount = data.Length;
            for (int sample = 0; sample < sampleCount; sample += channels)
            {
                // Fast xorshift noise source for granular synthesis.
                _dspRng ^= _dspRng << 13;
                _dspRng ^= _dspRng >> 17;
                _dspRng ^= _dspRng << 5;
                float white = ((_dspRng & 0xFFFFu) / 32767.5f) - 1f;

                float grainSum = 0f;
                int activeGrains = 4 + (int)(excitement * (GRAIN_SLOTS - 4));
                for (int slot = 0; slot < activeGrains; slot++)
                {
                    float phase = _grainPhase[slot] + _grainSpeed[slot];
                    if (phase >= 1f)
                    {
                        phase -= 1f;
                        _grainAmp[slot] = 0.03f + (excitement * 0.07f);
                    }

                    _grainPhase[slot] = phase;
                    // Hann-like triangular grain window.
                    float window = phase < 0.5f ? (phase * 2f) : ((1f - phase) * 2f);
                    grainSum += window * _grainAmp[slot];
                }

                // State-variable bandpass formant + lowpass wind bed.
                float excitedNoise = white * (grainSum + (wind * 0.06f) + (rain * 0.08f));
                _lpState += cutoff * (excitedNoise - _lpState);
                _bpState += (cutoff * 0.45f) * (_lpState - _bpState);
                float outSample = (_lpState - (_bpState * 0.55f)) * gain;

                for (int ch = 0; ch < channels; ch++)
                {
                    data[sample + ch] += outSample;
                }
            }
        }
#endif
    }
}
