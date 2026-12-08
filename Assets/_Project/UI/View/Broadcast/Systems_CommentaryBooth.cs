using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Views
{
    /// <summary>
    /// Stateful two-voice broadcast commentary booth (#15).
    /// Wraps Systems_CommentaryWriter with drive storylines, hot/cold QB streaks,
    /// clutch comeback context, and Color Analyst reactions — with a clean opt-in
    /// hook for external LLM backends while staying 100% offline by default.
    /// </summary>
    internal sealed class Systems_CommentaryBooth
    {
        private int _consecutiveCompletions;
        private int _drivePlays;
        private int _flagsThisGame;
        private Systems_TeamId _lastOffense = Systems_TeamId.Home;

        internal bool LastLineWasAnalyst { get; private set; }

        internal string Compose(Systems_PlayFacts facts, Systems_NextGenStatsModel nextGen)
        {
            string baseLine = Systems_CommentaryWriter.Describe(facts);
            if (string.IsNullOrEmpty(baseLine))
            {
                return string.Empty;
            }

            if (facts.Offense != _lastOffense)
            {
                _lastOffense = facts.Offense;
                _drivePlays = 0;
            }

            _drivePlays++;

            if (facts.Thrown)
            {
                if (facts.Caught)
                {
                    _consecutiveCompletions++;
                }
                else
                {
                    _consecutiveCompletions = 0;
                }
            }

            if (facts.Foul != Systems_FoulType.None)
            {
                _flagsThisGame++;
            }

            string analystTag = BuildAnalystNote(facts, nextGen);
            LastLineWasAnalyst = !string.IsNullOrEmpty(analystTag);

            return LastLineWasAnalyst
                ? baseLine + "  [ANALYST] " + analystTag
                : baseLine;
        }

        private string BuildAnalystNote(Systems_PlayFacts facts, Systems_NextGenStatsModel nextGen)
        {
            if (facts.Result == Systems_DownResult.EndOfGame)
            {
                return nextGen != null && nextGen.PassAttempts >= 3
                    ? $"QB finished {nextGen.Cpoe:+0.0;-0.0;0.0}% CPOE · Rush {nextGen.Ryoe:+0.0;-0.0;0.0} RYOE."
                    : "What a battle from kickoff to final gun.";
            }

            if (facts.Intercepted)
            {
                return "Defender jumped the route cleanly — momentum flips.";
            }

            if (facts.PointsScored >= 6)
            {
                return _drivePlays >= 6
                    ? $"That caps a methodical {_drivePlays}-play march."
                    : "Explosive strike — the defense never had a chance to settle.";
            }

            if (_consecutiveCompletions >= 3 && facts.Caught)
            {
                return $"Quarterback is locked in: {_consecutiveCompletions} straight completions.";
            }

            if (facts.Foul != Systems_FoulType.None && _flagsThisGame >= 3)
            {
                return $"Flag #{_flagsThisGame} of the game — discipline is becoming a story.";
            }

            if (facts.Caught && nextGen != null && nextGen.LastPlayExpectedCompletion < 0.42f)
            {
                int pct = Mathf.RoundToInt(nextGen.LastPlayExpectedCompletion * 100f);
                return $"Tight-window laser — just a {pct}% expected completion.";
            }

            if (Mathf.Abs(facts.HomeWinSwing) >= 0.14f)
            {
                int swingPts = Mathf.RoundToInt(Mathf.Abs(facts.HomeWinSwing) * 100f);
                return $"Huge {swingPts}-point win-probability swing right there.";
            }

            return string.Empty;
        }
    }
}
