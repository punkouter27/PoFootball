using System;
using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Reactive game-state tension & harmonic brass stinger synthesizer (#19).
    /// Adds subtle snare cadence tension on high-leverage pre-snap downs and harmonic
    /// brass broadcast fanfares/stingers on touchdowns & turnovers.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_ReactiveMusicSynth : MonoBehaviour, Systems_IInjectableView
    {
        private Systems_PresentationBudget _budget;
        private Systems_GameModel _game;
        private Systems_PlayModel _play;

        private ISubscriber<Systems_ScoreMessage> _scoreSubscriber;
        private ISubscriber<Systems_DownResolvedMessage> _resolvedSubscriber;
        private IDisposable _subscriptions;

        private AudioSource _musicSource;
        private AudioClip _snareClip;
        private AudioClip _fanfareClip;
        private AudioClip _turnoverClip;

        private float _snareTimer;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_GameModel game,
            Systems_PlayModel play,
            ISubscriber<Systems_ScoreMessage> scoreSubscriber,
            ISubscriber<Systems_DownResolvedMessage> resolvedSubscriber)
        {
            _budget = budget;
            _game = game;
            _play = play;
            _scoreSubscriber = scoreSubscriber;
            _resolvedSubscriber = resolvedSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            _snareClip = Systems_ToneBank.TensionSnare();
            _fanfareClip = Systems_ToneBank.BrassFanfare();
            _turnoverClip = Systems_ToneBank.TurnoverSting();

            _musicSource = gameObject.AddComponent<AudioSource>();
            _musicSource.playOnAwake = false;
            _musicSource.loop = false;
            _musicSource.spatialBlend = 0f;

            DisposableBagBuilder bag = DisposableBag.CreateBuilder();
            _scoreSubscriber?.Subscribe(OnScore).AddTo(bag);
            _resolvedSubscriber?.Subscribe(OnDownResolved).AddTo(bag);
            _subscriptions = bag.Build();
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (_musicSource == null || _game == null || _play == null || _game.Phase == Systems_GamePhase.Final)
            {
                return;
            }

            if (_play.Phase != Systems_PlayPhase.PreSnap)
            {
                return;
            }

            float leverage = Systems_Leverage.Of(_game);
            if (leverage < 0.42f && _game.Down < 4)
            {
                return;
            }

            _snareTimer -= Time.unscaledDeltaTime;
            if (_snareTimer > 0f)
            {
                return;
            }

            float bpmInterval = Mathf.Lerp(0.42f, 0.24f, leverage);
            _snareTimer = bpmInterval;
            float vol = Mathf.Clamp01(Systems_AudioSettings.EffectsBus * (0.22f + (leverage * 0.25f)));
            if (vol > 0.002f)
            {
                _musicSource.pitch = 0.96f + (leverage * 0.12f);
                _musicSource.PlayOneShot(_snareClip, vol);
            }
        }

        private void OnDestroy()
        {
            _subscriptions?.Dispose();
            _subscriptions = null;
        }

        private void OnScore(Systems_ScoreMessage message)
        {
            if (_musicSource == null || _fanfareClip == null)
            {
                return;
            }

            float vol = Mathf.Clamp01(Systems_AudioSettings.EffectsBus * 0.72f);
            if (vol > 0.002f)
            {
                _musicSource.pitch = 1f;
                _musicSource.PlayOneShot(_fanfareClip, vol);
            }
        }

        private void OnDownResolved(Systems_DownResolvedMessage message)
        {
            if (_musicSource == null || _turnoverClip == null)
            {
                return;
            }

            if (message.Outcome == Systems_PlayOutcome.Interception
                || message.Outcome == Systems_PlayOutcome.FumbleLost
                || message.Outcome == Systems_PlayOutcome.Safety)
            {
                float vol = Mathf.Clamp01(Systems_AudioSettings.EffectsBus * 0.65f);
                if (vol > 0.002f)
                {
                    _musicSource.pitch = 1f;
                    _musicSource.PlayOneShot(_turnoverClip, vol);
                }
            }
        }
    }
}
