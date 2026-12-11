using System;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// The viewer's playback speed: 1x, 2x, 4x or half speed, cycled from the HUD,
    /// and a pause that sits on top of whichever of those is chosen.
    ///
    /// WHY A SYSTEM MAY DO WHAT A VIEW MAY NOT. Time.timeScale is the global this
    /// project once lost control of: a presentation view drove it for a slow-motion
    /// touchdown, a scene unloaded mid-effect, and the Editor was left at 0.35 (see
    /// Systems_BroadcastCameraView). The objection was to a VIEW owning a global and
    /// to nothing owning its reset. This is a Game-mode registration in
    /// Systems_GameLifetimeScope, so the container that created it disposes it when
    /// SCN_GAME unloads, and Dispose puts the scale back to 1 — there is no route out
    /// of a game that leaves the menu running fast, slow or stopped.
    ///
    /// WHAT IT DOES NOT CHANGE. Time.fixedDeltaTime is untouched, as it is in
    /// Editor_SimSpeed: a faster game runs more 0.02 s ticks per rendered frame and
    /// a slower one fewer, so every play is simulated exactly as at 1x. Nothing
    /// here can alter a result.
    ///
    /// Capped at 4x on a phone. Unity stops catching up at Time.maximumDeltaTime,
    /// so beyond about 4x on a mid-range handset the clock would stop keeping pace
    /// and the picture would turn into a slideshow without getting any faster.
    ///
    /// HALF SPEED COMES AFTER 4x, NOT BEFORE 1x. The cycle starts where a game
    /// starts, and the first two taps are still the two most people want; slow
    /// motion is one further tap round rather than a stop every viewer has to pass
    /// through to get to 2x.
    /// </summary>
    public sealed class Systems_SimSpeedSystem : IDisposable
    {
        private static readonly float[] Speeds = { 1f, 2f, 4f, 0.5f };

        /// <summary>
        /// The floor under the viewer's speed while the computer has the ball in a
        /// QB challenge (SetFastForward): computer against computer, as fast as the
        /// device will run it, until the player has the ball again. Was 4x, the
        /// cycle's own top speed; a phone that cannot step physics this fast just
        /// runs it as fast as it can (Time.maximumDeltaTime), with the same
        /// results, because fixed delta time never changes.
        /// </summary>
        public const float FAST_FORWARD_SCALE = 10f;

        private bool _fastForward;

        /// <summary>
        /// Starts at 1x WITHOUT writing it. Construction happens while the scene
        /// loads, and the Editor's measurement modes (Editor_SimSpeed,
        /// Editor_RealismEval) set their own scale around that moment; writing 1 here
        /// would race them. A player is already at 1 when a game starts.
        /// </summary>
        private int _speedIndex;

        /// <summary>The multiplier the viewer last chose: 1, 2, 4 or 0.5. Unchanged by a pause.</summary>
        public float Speed => Speeds[_speedIndex];

        public bool IsPaused { get; private set; }

        /// <summary>
        /// Plays the snaps that are not the human's at FAST_FORWARD_SCALE or the
        /// viewer's speed, whichever is faster. A QB challenge scores only his
        /// points, and the computer's drives were spending a third or more of his
        /// three minutes in real time watching other people play
        /// (Systems_QbChallengeSystem). Game clock and results are untouched —
        /// fixed delta time is, as everywhere here, left alone. Writes the scale
        /// only when the setting changes, so it can be called every tick.
        /// </summary>
        public void SetFastForward(bool fastForward)
        {
            if (_fastForward == fastForward)
            {
                return;
            }

            _fastForward = fastForward;
            Apply();
        }

        /// <summary>1x -> 2x -> 4x -> 0.5x -> 1x. Applies when play resumes if paused.</summary>
        public void Cycle()
        {
            _speedIndex = (_speedIndex + 1) % Speeds.Length;
            Apply();
        }

        /// <summary>
        /// Stops the simulation dead, or lets it go again at the chosen speed. The
        /// camera and the HUD keep running — both read unscaled time while this is
        /// set — so a paused play can still be panned around and inspected.
        /// </summary>
        public void TogglePause()
        {
            IsPaused = !IsPaused;
            Apply();
        }

        /// <summary>
        /// Back to 1x, unpaused — at the final whistle, where the speed and pause
        /// buttons leave the screen. A game that ended at 4x or 0.5x otherwise
        /// played its highlights and moved its camera at that speed with no control
        /// left to change it.
        ///
        /// ONLY IF THE VIEWER MOVED IT. A scale this system never chose — the
        /// Editor's Sim Speed and realism runs set their own — is not this
        /// system's to put back, and writing 1 would slow a measurement run to
        /// real time for every game after the first.
        /// </summary>
        public void ResetToNormal()
        {
            if (_speedIndex == 0 && !IsPaused && !_fastForward)
            {
                return;
            }

            _speedIndex = 0;
            IsPaused = false;
            _fastForward = false;
            Apply();
        }

        /// <summary>
        /// The TAB overlay's training-speed benchmark (Systems_SimBenchmark): the
        /// game runs at <paramref name="scale"/> for a few real seconds while the
        /// physics ticks are counted. Fixed delta time is untouched, so it is the
        /// same simulation, only more of it per frame. EndBenchmark puts the
        /// viewer's own speed back.
        /// </summary>
        public void BeginBenchmark(float scale)
        {
            Time.timeScale = scale;
        }

        public void EndBenchmark()
        {
            Apply();
        }

        public void Dispose()
        {
            Time.timeScale = 1f;
        }

        private void Apply()
        {
            Time.timeScale = ScaleFor(Speeds[_speedIndex], IsPaused, _fastForward);
        }

        /// <summary>The time scale for a chosen speed, a pause and a fast-forward. Pause wins.</summary>
        public static float ScaleFor(float speed, bool isPaused, bool fastForward)
        {
            if (isPaused)
            {
                return 0f;
            }

            return fastForward ? Mathf.Max(speed, FAST_FORWARD_SCALE) : speed;
        }
    }
}
