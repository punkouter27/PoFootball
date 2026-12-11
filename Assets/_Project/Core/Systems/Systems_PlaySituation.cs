using PoFootball.Models;

namespace PoFootball.Systems
{
    /// <summary>
    /// Everything the next snap needs to know about the game around it: where the
    /// ball is, which down it is, and how far there is to go.
    ///
    /// WHY THIS REPLACED A BARE FLOAT. The spot provider used to hand back a line of
    /// scrimmage and nothing else, because nothing else was needed — every play was
    /// an isolated rep and the only decisions were run or pass. Punt and field goal
    /// are not like that. They are correct or absurd purely as a function of down and
    /// distance, so a quarterback that cannot see the down cannot learn when to use
    /// them, and the training environment genuinely did not have downs at all:
    /// Systems_GameFlowSystem, which owns the chains, is registered only in
    /// Systems_SimMode.Game.
    ///
    /// Returning the three together rather than adding two more methods keeps them
    /// consistent by construction. Three separate calls would have to be made in the
    /// right order against a provider that samples as it goes, which is exactly the
    /// kind of implicit coupling that breaks the first time somebody reorders two
    /// lines.
    /// </summary>
    public readonly struct Systems_PlaySituation
    {
        public readonly float LineOfScrimmageY;

        /// <summary>One through Systems_GameRules.DOWNS_PER_SERIES.</summary>
        public readonly int Down;

        public readonly float YardsToGo;

        /// <summary>
        /// What sort of snap: an ordinary down, a kickoff, a try, a clock play.
        /// Revision 14 — before it every snap was a scrimmage down and the kicking
        /// game happened between snaps, at the rules layer, unplayed.
        /// </summary>
        public readonly Systems_PlayKind Kind;

        /// <summary>On a kickoff, whether the kicking team goes short.</summary>
        public readonly bool OnsideKick;

        /// <summary>
        /// A training drill: the offense may only run this snap (the RUN_FIT lesson
        /// of Systems_RandomSpotProvider). Never set by a played game.
        /// </summary>
        public readonly bool RunsOnly;

        public Systems_PlaySituation(float lineOfScrimmageY, int down, float yardsToGo)
            : this(lineOfScrimmageY, down, yardsToGo, Systems_PlayKind.Scrimmage, false)
        {
        }

        public Systems_PlaySituation(
            float lineOfScrimmageY, int down, float yardsToGo,
            Systems_PlayKind kind, bool onsideKick)
            : this(lineOfScrimmageY, down, yardsToGo, kind, onsideKick, false)
        {
        }

        public Systems_PlaySituation(
            float lineOfScrimmageY, int down, float yardsToGo,
            Systems_PlayKind kind, bool onsideKick, bool runsOnly)
        {
            RunsOnly = runsOnly;
            LineOfScrimmageY = lineOfScrimmageY;
            Down = down;
            YardsToGo = yardsToGo;
            Kind = kind;
            OnsideKick = onsideKick;
            Offense = Systems_TeamId.Home;
        }

        private Systems_PlaySituation(in Systems_PlaySituation situation, Systems_TeamId offense)
        {
            RunsOnly = situation.RunsOnly;
            LineOfScrimmageY = situation.LineOfScrimmageY;
            Down = situation.Down;
            YardsToGo = situation.YardsToGo;
            Kind = situation.Kind;
            OnsideKick = situation.OnsideKick;
            Offense = offense;
        }

        /// <summary>
        /// The team in slots 0..10 this snap (revision 19): whose depth chart, and
        /// which way the stadium's wind blows. Home in training, where there are no
        /// teams.
        /// </summary>
        public readonly Systems_TeamId Offense;

        public Systems_PlaySituation WithOffense(Systems_TeamId offense)
        {
            return new Systems_PlaySituation(this, offense);
        }
    }
}
