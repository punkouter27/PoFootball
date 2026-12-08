using Ami.BroAudio;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.Audio;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// BroAudio broadcast mixing console (#12).
    /// Wires up the already-installed Ami.BroAudio package and routes PoFootball's
    /// AudioSources through Resources/BroAudioMixer.mixer buses (SFX, Ambience, UI, Voice)
    /// while syncing Mix Presets (Broadcast / On-Field / Quiet) and master faders.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_BroAudioConsole : MonoBehaviour, Systems_IInjectableView
    {
        private const string BRO_MIXER_RESOURCE = "BroAudioMixer";

        private Systems_PresentationBudget _budget;
        private AudioMixer _mixer;
        private AudioMixerGroup _sfxGroup;
        private AudioMixerGroup _ambienceGroup;
        private AudioMixerGroup _voiceGroup;

        private float _appliedMaster = -1f;
        private float _appliedEffects = -1f;
        private float _appliedCrowd = -1f;
        private Systems_AudioMixPreset _appliedPreset = (Systems_AudioMixPreset)(-1);

        [Inject]
        public void Construct(Systems_PresentationBudget budget)
        {
            _budget = budget;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            _mixer = Resources.Load<AudioMixer>(BRO_MIXER_RESOURCE);
            if (_mixer != null)
            {
                _sfxGroup = FindGroup("SFX");
                _ambienceGroup = FindGroup("Ambience");
                _voiceGroup = FindGroup("Voice");
                RouteExistingAudioSources();
            }

            ApplyMixIfDirty();
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();
            ApplyMixIfDirty();
        }

        private void ApplyMixIfDirty()
        {
            float master = Systems_AudioSettings.Master;
            float effects = Systems_AudioSettings.Effects;
            float crowd = Systems_AudioSettings.Crowd;
            Systems_AudioMixPreset preset = Systems_AudioSettings.MixPreset;

            if (Mathf.Approximately(master, _appliedMaster)
                && Mathf.Approximately(effects, _appliedEffects)
                && Mathf.Approximately(crowd, _appliedCrowd)
                && preset == _appliedPreset)
            {
                return;
            }

            _appliedMaster = master;
            _appliedEffects = effects;
            _appliedCrowd = crowd;
            _appliedPreset = preset;

            float effectScale = preset switch
            {
                Systems_AudioMixPreset.OnField => 1.15f,
                Systems_AudioMixPreset.Quiet => 0.45f,
                _ => 1f
            };
            float crowdScale = preset switch
            {
                Systems_AudioMixPreset.OnField => 0.78f,
                Systems_AudioMixPreset.Quiet => 0.35f,
                _ => 1f
            };

            // Sync BroAudio buses cleanly (no-ops safely when BroAudio SoundManager is idle).
            BroAudio.SetVolume(BroAudioType.All, master, 0.08f);
            BroAudio.SetVolume(BroAudioType.SFX, Mathf.Clamp01(effects * effectScale), 0.08f);
            BroAudio.SetVolume(BroAudioType.Ambience, Mathf.Clamp01(crowd * crowdScale), 0.08f);
        }

        private void RouteExistingAudioSources()
        {
            Systems_AudioView audioView = FindAnyObjectByType<Systems_AudioView>();
            if (audioView == null)
            {
                return;
            }

            AudioSource[] sources = audioView.GetComponentsInChildren<AudioSource>(includeInactive: true);
            for (int index = 0; index < sources.Length; index++)
            {
                AudioSource source = sources[index];
                if (source == null || source.outputAudioMixerGroup != null)
                {
                    continue;
                }

                if (source.gameObject == audioView.gameObject && _ambienceGroup != null)
                {
                    source.outputAudioMixerGroup = _ambienceGroup;
                }
                else if (_sfxGroup != null)
                {
                    source.outputAudioMixerGroup = _sfxGroup;
                }
            }

            if (_voiceGroup != null && TryGetComponent(out AudioSource localSource))
            {
                localSource.outputAudioMixerGroup = _voiceGroup;
            }
        }

        private AudioMixerGroup FindGroup(string groupName)
        {
            if (_mixer == null)
            {
                return null;
            }

            AudioMixerGroup[] matches = _mixer.FindMatchingGroups(groupName);
            return matches != null && matches.Length > 0 ? matches[0] : null;
        }
    }
}
