using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Spatial stadium acoustics & distance air-absorption controller (#13).
    /// Configures stadium reverb (Dome vs. OpenAir vs. ColdWeather) and mic-perspective
    /// low-pass air absorption on the BroadcastMic AudioListener cleanly across Desktop
    /// and Android (with WebAudio filter fallback in Systems_GranularAudioEngine on WebGL).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_SpatialAcousticsView : MonoBehaviour, Systems_IInjectableView
    {
        private Systems_PresentationBudget _budget;
        private Systems_StadiumThemeModel _theme;

#if !UNITY_WEBGL || UNITY_EDITOR
        private AudioReverbFilter _reverb;
        private AudioLowPassFilter _airFilter;
#endif
        private Systems_MicPerspective _appliedPerspective = (Systems_MicPerspective)(-1);
        private Systems_StadiumArchetype _appliedArchetype = (Systems_StadiumArchetype)(-1);

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_StadiumThemeModel theme)
        {
            _budget = budget;
            _theme = theme;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

#if !UNITY_WEBGL || UNITY_EDITOR
            AudioListener listener = FindAnyObjectByType<AudioListener>();
            if (listener != null)
            {
                _reverb = listener.gameObject.GetComponent<AudioReverbFilter>()
                    ?? listener.gameObject.AddComponent<AudioReverbFilter>();
                _airFilter = listener.gameObject.GetComponent<AudioLowPassFilter>()
                    ?? listener.gameObject.AddComponent<AudioLowPassFilter>();
            }
#endif
            ApplyAcousticsIfChanged();
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();
            ApplyAcousticsIfChanged();
        }

        private void ApplyAcousticsIfChanged()
        {
            Systems_MicPerspective perspective = Systems_AudioSettings.MicPerspective;
            Systems_StadiumArchetype archetype = _theme != null
                ? _theme.Archetype
                : Systems_StadiumArchetype.OpenAir;

            if (perspective == _appliedPerspective && archetype == _appliedArchetype)
            {
                return;
            }

            _appliedPerspective = perspective;
            _appliedArchetype = archetype;

#if !UNITY_WEBGL || UNITY_EDITOR
            if (_reverb != null)
            {
                if (perspective == Systems_MicPerspective.BoothDry)
                {
                    _reverb.reverbPreset = AudioReverbPreset.Off;
                }
                else if (archetype == Systems_StadiumArchetype.Dome)
                {
                    _reverb.reverbPreset = AudioReverbPreset.Arena;
                }
                else
                {
                    _reverb.reverbPreset = AudioReverbPreset.City;
                }
            }

            if (_airFilter != null)
            {
                _airFilter.cutoffFrequency = perspective switch
                {
                    Systems_MicPerspective.HelmetMic => 16500f,
                    Systems_MicPerspective.BoothDry => 9200f,
                    _ => archetype == Systems_StadiumArchetype.ColdWeather ? 15000f : 12800f
                };
            }
#endif
        }
    }
}
