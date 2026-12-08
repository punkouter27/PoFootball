using System;
using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Bio-acoustic procedural animal vocalizer (#17) & weather-adaptive kinematic turf
    /// foley engine (#18).
    /// Maps each football role to a procedurally synthesized animal call modulated in
    /// real time by speed, mass, closing impulse, and fatigue:
    ///   - QB -> Hawk/Eagle cry on deep passes & snaps
    ///   - RB/WR -> Cheetah chirp on high-G cuts, Panther snarl on catches & breakaways
    ///   - OL/DL -> Bear/Bull sub-bass growl on trench collisions & heavy tackles
    ///   - LB/DB -> Wolf blitz howl on high-leverage downs, Predator snap on INTs & big hits
    /// Also layers wet mud squelch or snow crunch over cuts/tackles from Systems_WeatherModel.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_AgentAnimalVoiceSynth : MonoBehaviour, Systems_IInjectableView
    {
        private const int VOICE_POOL_SIZE = 5;
        private const float MIN_VOCAL_INTERVAL = 0.45f;

        private Systems_PresentationBudget _budget;
        private Systems_PlayerRegistry _registry;
        private Systems_WeatherModel _weather;
        private Systems_GameModel _game;
        private Systems_BallModel _ball;

        private ISubscriber<Systems_PassThrownMessage> _thrownSubscriber;
        private ISubscriber<Systems_PassCaughtMessage> _caughtSubscriber;
        private ISubscriber<Systems_TurfCutMessage> _cutSubscriber;
        private ISubscriber<Systems_ContactMessage> _contactSubscriber;
        private ISubscriber<Systems_TackleMessage> _tackleSubscriber;
        private ISubscriber<Systems_PlaySnappedMessage> _snappedSubscriber;
        private IDisposable _subscriptions;

        private AudioSource[] _voices;
        private int _nextVoice;
        private float _vocalCooldown;
        private float _trenchCooldown;

        private AudioClip _hawkCry;
        private AudioClip _pantherSnarl;
        private AudioClip _cheetahChirp;
        private AudioClip _bearGrowl;
        private AudioClip _wolfHowl;
        private AudioClip _predatorSnap;
        private AudioClip _mudSquelch;
        private AudioClip _snowCrunch;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_PlayerRegistry registry,
            Systems_WeatherModel weather,
            Systems_GameModel game,
            Systems_BallModel ball,
            ISubscriber<Systems_PassThrownMessage> thrownSubscriber,
            ISubscriber<Systems_PassCaughtMessage> caughtSubscriber,
            ISubscriber<Systems_TurfCutMessage> cutSubscriber,
            ISubscriber<Systems_ContactMessage> contactSubscriber,
            ISubscriber<Systems_TackleMessage> tackleSubscriber,
            ISubscriber<Systems_PlaySnappedMessage> snappedSubscriber)
        {
            _budget = budget;
            _registry = registry;
            _weather = weather;
            _game = game;
            _ball = ball;
            _thrownSubscriber = thrownSubscriber;
            _caughtSubscriber = caughtSubscriber;
            _cutSubscriber = cutSubscriber;
            _contactSubscriber = contactSubscriber;
            _tackleSubscriber = tackleSubscriber;
            _snappedSubscriber = snappedSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            _hawkCry = Systems_ToneBank.AnimalHawkCry();
            _pantherSnarl = Systems_ToneBank.AnimalPantherSnarl();
            _cheetahChirp = Systems_ToneBank.AnimalCheetahChirp();
            _bearGrowl = Systems_ToneBank.AnimalBearGrowl();
            _wolfHowl = Systems_ToneBank.AnimalWolfHowl();
            _predatorSnap = Systems_ToneBank.AnimalPredatorSnap();
            _mudSquelch = Systems_ToneBank.MudSquelch();
            _snowCrunch = Systems_ToneBank.SnowCrunch();

            _voices = new AudioSource[VOICE_POOL_SIZE];
            for (int index = 0; index < VOICE_POOL_SIZE; index++)
            {
                GameObject holder = new GameObject($"AnimalVoice{index}");
                holder.transform.SetParent(transform, false);
                AudioSource src = holder.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 0.85f;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                src.minDistance = 12f;
                src.maxDistance = 125f;
                _voices[index] = src;
            }

            DisposableBagBuilder bag = DisposableBag.CreateBuilder();
            _thrownSubscriber?.Subscribe(OnPassThrown).AddTo(bag);
            _caughtSubscriber?.Subscribe(OnPassCaught).AddTo(bag);
            _cutSubscriber?.Subscribe(OnTurfCut).AddTo(bag);
            _contactSubscriber?.Subscribe(OnContact).AddTo(bag);
            _tackleSubscriber?.Subscribe(OnTackle).AddTo(bag);
            _snappedSubscriber?.Subscribe(OnSnapped).AddTo(bag);
            _subscriptions = bag.Build();
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (_vocalCooldown > 0f)
            {
                _vocalCooldown -= dt;
            }

            if (_trenchCooldown > 0f)
            {
                _trenchCooldown -= dt;
            }
        }

        private void OnDestroy()
        {
            _subscriptions?.Dispose();
            _subscriptions = null;
        }

        private void OnSnapped(Systems_PlaySnappedMessage message)
        {
            if (!Systems_AudioSettings.AnimalVoices || _vocalCooldown > 0f)
            {
                return;
            }

            float leverage = _game != null ? Systems_Leverage.Of(_game) : 0f;
            if (leverage >= 0.45f)
            {
                // High-leverage defensive pack wolf howl!
                Vector2 spot = new Vector2(0f, message.LineOfScrimmageY + 4f);
                PlaySpatial(_wolfHowl, spot, 0.55f + (leverage * 0.25f), 0.94f + (leverage * 0.14f));
                _vocalCooldown = 1.4f;
            }
        }

        private void OnPassThrown(Systems_PassThrownMessage message)
        {
            if (!Systems_AudioSettings.AnimalVoices || _vocalCooldown > 0f)
            {
                return;
            }

            Systems_IPlayerHandle qb = _registry?.FindById(message.ThrowerId);
            Vector2 pos = qb != null ? qb.Position : (_ball != null ? _ball.Position : Vector2.zero);
            float speedNorm = Mathf.Clamp01(message.Speed / 26f);
            float fatiguePitch = qb != null ? 1f - (qb.Fatigue * 0.10f) : 1f;
            PlaySpatial(_hawkCry, pos, 0.35f + (speedNorm * 0.40f), (0.92f + (speedNorm * 0.22f)) * fatiguePitch);
            _vocalCooldown = MIN_VOCAL_INTERVAL;
        }

        private void OnPassCaught(Systems_PassCaughtMessage message)
        {
            if (!Systems_AudioSettings.AnimalVoices || _vocalCooldown > 0f)
            {
                return;
            }

            Systems_IPlayerHandle catcher = _registry?.FindById(message.CatcherId);
            Vector2 pos = catcher != null ? catcher.Position : (_ball != null ? _ball.Position : Vector2.zero);

            if (message.Intercepted)
            {
                PlaySpatial(_predatorSnap, pos, 0.72f, 1.05f);
            }
            else
            {
                PlaySpatial(_pantherSnarl, pos, 0.52f, 0.96f + Mathf.Clamp01(message.AirYards / 35f) * 0.16f);
            }

            _vocalCooldown = MIN_VOCAL_INTERVAL;
        }

        private void OnTurfCut(Systems_TurfCutMessage message)
        {
            // #18 Weather-adaptive kinematic turf foley on every explosive cut.
            PlayWeatherTurfFoley(message.Point, Mathf.Clamp01(message.Strength));

            if (!Systems_AudioSettings.AnimalVoices || _vocalCooldown > 0f || message.Strength < 0.55f)
            {
                return;
            }

            PlaySpatial(_cheetahChirp, message.Point, 0.38f + (message.Strength * 0.25f), 0.95f + (message.Strength * 0.18f));
            _vocalCooldown = MIN_VOCAL_INTERVAL * 1.4f;
        }

        private void OnContact(Systems_ContactMessage message)
        {
            if (!Systems_AudioSettings.AnimalVoices || _trenchCooldown > 0f || message.Strength < 0.45f)
            {
                return;
            }

            // Lineman Bull/Bear trench growl scaled by collision strength.
            PlaySpatial(_bearGrowl, message.Point, 0.32f + (message.Strength * 0.38f), 0.86f + (message.Strength * 0.16f));
            _trenchCooldown = 1.15f;
        }

        private void OnTackle(Systems_TackleMessage message)
        {
            Systems_IPlayerHandle tackler = _registry?.FindById(message.TacklerId);
            Systems_IPlayerHandle carrier = _registry?.FindById(message.CarrierId);
            Vector2 pos = carrier != null ? carrier.Position : (_ball != null ? _ball.Position : Vector2.zero);
            float intensity = Mathf.InverseLerp(
                Systems_SimConstants.TACKLE_CLOSING_SPEED,
                Systems_SimConstants.MAX_BODY_SPEED,
                message.ClosingSpeed);

            PlayWeatherTurfFoley(pos, 0.45f + (intensity * 0.55f));

            if (!Systems_AudioSettings.AnimalVoices || _vocalCooldown > 0f)
            {
                return;
            }

            AudioClip vocal = SelectRoleAnimal(tackler != null ? tackler.Role : Systems_PlayerRole.Linebacker, intensity);
            float mass = tackler != null ? Systems_RoleTable.MassOf(tackler.Role) : 110f;
            float massPitch = Mathf.Lerp(1.14f, 0.84f, Mathf.InverseLerp(88f, 142f, mass));
            PlaySpatial(vocal, pos, 0.42f + (intensity * 0.42f), massPitch);
            _vocalCooldown = MIN_VOCAL_INTERVAL;
        }

        internal static AudioClip SelectRoleAnimalClip(
            Systems_PlayerRole role,
            AudioClip hawk,
            AudioClip panther,
            AudioClip bear,
            AudioClip wolf,
            AudioClip snap,
            float intensity)
        {
            switch (role)
            {
                case Systems_PlayerRole.Quarterback:
                    return hawk;
                case Systems_PlayerRole.RunningBack:
                case Systems_PlayerRole.Fullback:
                case Systems_PlayerRole.WideReceiver:
                case Systems_PlayerRole.TightEnd:
                    return panther;
                case Systems_PlayerRole.OffensiveLine:
                case Systems_PlayerRole.DefensiveLine:
                    return bear;
                default:
                    return intensity >= 0.65f ? snap : wolf;
            }
        }

        private AudioClip SelectRoleAnimal(Systems_PlayerRole role, float intensity)
        {
            return SelectRoleAnimalClip(role, _hawkCry, _pantherSnarl, _bearGrowl, _wolfHowl, _predatorSnap, intensity);
        }

        private void PlayWeatherTurfFoley(Vector2 point, float strength)
        {
            if (_weather == null || !_weather.IsReady)
            {
                return;
            }

            if (_weather.Condition == Systems_WeatherCondition.Rain)
            {
                PlaySpatial(_mudSquelch, point, strength * 0.48f, 0.92f + (strength * 0.22f));
            }
            else if (_weather.Condition == Systems_WeatherCondition.Snow)
            {
                PlaySpatial(_snowCrunch, point, strength * 0.45f, 0.94f + (strength * 0.18f));
            }
        }

        private void PlaySpatial(AudioClip clip, Vector2 position, float volumeScale, float pitch)
        {
            if (clip == null || _voices == null || _voices.Length == 0)
            {
                return;
            }

            float level = Mathf.Clamp01(Systems_AudioSettings.EffectsBus * volumeScale);
            if (level <= 0.002f)
            {
                return;
            }

            AudioSource voice = _voices[_nextVoice];
            _nextVoice = (_nextVoice + 1) % _voices.Length;
            voice.transform.position = new Vector3(position.x, position.y, 0f);
            voice.pitch = Mathf.Clamp(pitch, 0.65f, 1.45f);
            voice.PlayOneShot(clip, level);
        }
    }
}
