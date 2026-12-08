namespace PoFootball.Models
{
    /// <summary>
    /// One team's final line. A readonly struct because it is a bag of numbers with
    /// no identity, copied once and never changed.
    /// </summary>
    public readonly struct Systems_TeamSummary
    {
        public readonly Systems_TeamId Team;
        public readonly int Points;
        public readonly int FirstDowns;
        public readonly int Turnovers;
        public readonly int Touchdowns;
        public readonly int PlaysRun;
        public readonly float TotalYards;
        public readonly float RushingYards;
        public readonly float PassingYards;
        public readonly int Carries;
        public readonly int PassAttempts;
        public readonly int Completions;
        public readonly float TimeOfPossession;
        public readonly float YardsPerPlay;
        public readonly float CompletionPercentage;
        public readonly int Sacks;

        public Systems_TeamSummary(
            Systems_TeamId team,
            int points,
            int firstDowns,
            int turnovers,
            int touchdowns,
            int playsRun,
            float totalYards,
            float rushingYards,
            float passingYards,
            int carries,
            int passAttempts,
            int completions,
            float timeOfPossession,
            float yardsPerPlay,
            float completionPercentage,
            int sacks = 0)
        {
            Team = team;
            Points = points;
            FirstDowns = firstDowns;
            Turnovers = turnovers;
            Touchdowns = touchdowns;
            PlaysRun = playsRun;
            TotalYards = totalYards;
            RushingYards = rushingYards;
            PassingYards = passingYards;
            Carries = carries;
            PassAttempts = passAttempts;
            Completions = completions;
            TimeOfPossession = timeOfPossession;
            YardsPerPlay = yardsPerPlay;
            CompletionPercentage = completionPercentage;
            Sacks = sacks;
        }

        public static Systems_TeamSummary From(Systems_TeamStatLine line)
        {
            return new Systems_TeamSummary(
                line.Team,
                line.Points,
                line.FirstDowns,
                line.Turnovers,
                line.Touchdowns,
                line.PlaysRun,
                line.TotalYards,
                line.RushingYards,
                line.PassingYards,
                line.Carries,
                line.PassAttempts,
                line.Completions,
                line.TimeOfPossession,
                line.YardsPerPlay,
                line.CompletionPercentage,
                line.Sacks);
        }
    }
}
