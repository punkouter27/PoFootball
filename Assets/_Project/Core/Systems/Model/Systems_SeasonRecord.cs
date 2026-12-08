using System;

namespace PoFootball.Models
{
    /// <summary>
    /// Persistent season record, streak, and QB Challenge history saved across sessions.
    /// </summary>
    [Serializable]
    public sealed class Systems_SeasonRecord
    {
        public int Wins;
        public int Losses;
        public int Ties;
        public int CurrentStreak;
        public int BestStreak;
        public int PointsFor;
        public int PointsAgainst;
        public int QbChallengeGames;
        public int QbChallengeBest;
        public string CustomHomeName = "HOME";
        public string CustomAwayName = "AWAY";
        public string ActivePlaybookName = "DEFAULT";

        public int GamesPlayed => Wins + Losses + Ties;

        public void RecordGame(int homeScore, int awayScore)
        {
            PointsFor += homeScore;
            PointsAgainst += awayScore;

            if (homeScore > awayScore)
            {
                Wins++;
                CurrentStreak = CurrentStreak >= 0 ? CurrentStreak + 1 : 1;
                if (CurrentStreak > BestStreak)
                {
                    BestStreak = CurrentStreak;
                }
            }
            else if (awayScore > homeScore)
            {
                Losses++;
                CurrentStreak = CurrentStreak <= 0 ? CurrentStreak - 1 : -1;
            }
            else
            {
                Ties++;
                CurrentStreak = 0;
            }
        }

        public void RecordQbChallenge(int score)
        {
            QbChallengeGames++;
            if (score > QbChallengeBest)
            {
                QbChallengeBest = score;
            }
        }
    }
}
