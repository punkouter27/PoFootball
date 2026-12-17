using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Reactive music synth stub. Background music is removed across all Po apps;
    /// kept as an injectable no-op component so existing VContainer wiring stays valid.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_ReactiveMusicSynth : MonoBehaviour, Systems_IInjectableView
    {
        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_GameModel game,
            Systems_PlayModel play,
            ISubscriber<Systems_ScoreMessage> scoreSubscriber,
            ISubscriber<Systems_DownResolvedMessage> resolvedSubscriber)
        {
        }

        private void Start()
        {
            enabled = false;
        }
    }
}
