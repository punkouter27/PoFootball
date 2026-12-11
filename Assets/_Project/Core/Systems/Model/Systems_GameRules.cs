namespace PoFootball.Models
{
    /// <summary>
    /// Every tuned constant of the *game* layer, in one place — the counterpart to
    /// <see cref="Systems_SimConstants"/>, which owns the physics layer.
    ///
    /// The split matters. Nothing here can change the dynamics an .onnx was fitted
    /// against, so these values are safe to tune between builds without
    /// invalidating a trained brain. Anything that changes how a body moves belongs
    /// in Systems_SimConstants and is frozen for the life of a policy.
    ///
    /// REVISION 14 MOVED THE KICKING GAME OUT OF HERE. The punt's flat forty yards,
    /// the field goal's 55-yard cliff, the kickoff's touchback chance and return
    /// spread, the onside recovery chance and the two-point success rate were all
    /// rules-layer stand-ins for plays nobody played. The plays are played now, and
    /// what decides them — distances, hang times, scatter — is execution, so it
    /// lives in Systems_SimConstants with everything else a brain is fitted against.
    /// What is left here is where the ball is spotted afterwards.
    /// </summary>
    public static class Systems_GameRules
    {
        // --- Clock -----------------------------------------------------------
        public const int QUARTER_COUNT = 4;

        /// <summary>
        /// Seconds of overtime when regulation ends level. Scaled from the NFL's
        /// ten minutes by the same factor QUARTER_SECONDS scales a quarter by
        /// (120 / 900), which puts it at 80.
        ///
        /// SINCE REVISION 14 THIS IS THE NFL'S OVERTIME, NOT SUDDEN DEATH. Each team
        /// gets a possession — a touchdown on the first no longer ends it — unless
        /// the first possession ends in a score by the defense. After both have had
        /// the ball, the next score wins. A period that expires level is a tie.
        /// Systems_GameFlowSystem's overtime bookkeeping has the detail.
        /// </summary>
        public const float OVERTIME_SECONDS = 80f;

        /// <summary>
        /// Seconds per quarter. Two minutes, so the scoreboard reads like the
        /// eight-minute game this actually is.
        ///
        /// The arithmetic: a play is live for about four seconds and then charged
        /// HUDDLE_SECONDS, two lines below. At 2.5 s that is roughly 6.5 s of game
        /// clock per down — about eighteen plays a quarter and seventy-five in a
        /// game, which is what the 300 s quarter and 12 s huddle this replaced
        /// produced too. THE TWO MOVE TOGETHER: shortening the quarter alone would
        /// have left eight snaps in it, too few for a drive to develop, which is
        /// the mistake the 25 s huddle once made.
        /// </summary>
        public const float QUARTER_SECONDS = 120f;

        /// <summary>
        /// Every clock threshold below is a real one scaled by this: a five-minute
        /// quarter is a third of a fifteen-minute one.
        /// </summary>
        public const float CLOCK_SCALE = QUARTER_SECONDS / 900f;

        /// <summary>
        /// Clock burned between snaps while the clock runs — the huddle. Without
        /// it a quarter would take hundreds of plays, because a play itself only
        /// consumes the handful of seconds it is physically live.
        ///
        /// CUT FROM 25 TO 12, AND THAT IS WHAT SETS THE LENGTH OF A GAME. A measured
        /// full game came in at 45 plays across 9 drives — an NFL game is about 130
        /// — because at 25 s a quarter can only physically contain eleven or twelve
        /// snaps. Every drive was three to five plays, which is why so few of them
        /// ever reached a fourth down, and a viewer barely saw the playbook.
        ///
        /// 12 s was a no-huddle pace rather than a leisurely one, and it roughly
        /// doubled the game to the eighty or ninety snaps that let drives actually
        /// develop. It costs nothing in real time — the wall-clock length of a game
        /// is DEAD_BALL_TICKS plus live play, not this — so the game gets longer in
        /// football and stays the same length in minutes.
        ///
        /// 2.5 NOW, SCALED WITH QUARTER_SECONDS (300 -> 120) so the snap count is
        /// unchanged; see there. Nobody huddles in this game at all — the teams
        /// re-form on the whistle — so this is only the price of a down in clock.
        /// </summary>
        public const float HUDDLE_SECONDS = 2.5f;

        /// <summary>
        /// What a hurry-up to the line costs when a team is about to spike it: the
        /// time to line up and snap without a huddle. Four tenths of a huddle, as
        /// fifteen seconds is of forty in the NFL. It was 4 s against a 12 s huddle;
        /// at the 2.5 s huddle the merge brought in, 4 s made the hurry-up the SLOW
        /// way to the line, and a spike cost more clock than the down it saved.
        /// </summary>
        public const float HURRY_UP_SECONDS = 0.4f * HUDDLE_SECONDS;

        /// <summary>Seconds per physics tick. Mirrors the pinned fixed timestep.</summary>
        public const float SECONDS_PER_TICK = 0.02f;

        /// <summary>
        /// Physics ticks the ball stays dead between the whistle and the next snap
        /// — 60 ticks = 1.2 s at the pinned 50 Hz.
        ///
        /// WAS 140 (2.8 s), sized to outlast Systems_HudView.BANNER_SECONDS (2.2 s).
        /// At about seventy-five snaps that was three and a half minutes of every
        /// game spent looking at twenty-two players standing still, and a full
        /// game ran past ten minutes. The banner is still the only place a viewer
        /// is told what just happened, and the next snap still takes it down, so
        /// this is the floor: long enough to read a headline and a yardage, short
        /// enough that the game feels like it is being played.
        ///
        /// The game clock does not run during it. Football charges the interval
        /// between plays as HUDDLE_SECONDS at the whistle, which is already counted
        /// — burning this as well would bill the offense twice for the same gap.
        /// </summary>
        public const int DEAD_BALL_TICKS = 60;

        /// <summary>
        /// The two-minute warning — an automatic stoppage at 2:00 of the second and
        /// fourth quarters, scaled. Revision 14.
        /// </summary>
        public const float TWO_MINUTE_WARNING_SECONDS = 120f * CLOCK_SCALE;

        /// <summary>
        /// A carrier who goes out of bounds stops the clock only inside the last two
        /// minutes of the first half and the last five of the second; otherwise it
        /// restarts when the ball is spotted, which here means the huddle is
        /// charged as for any other play. Through revision 13 it always stopped,
        /// which handed a team running out the clock a free timeout every time it
        /// went to the sideline.
        /// </summary>
        public const float OUT_OF_BOUNDS_STOPS_CLOCK_FIRST_HALF_SECONDS = 120f * CLOCK_SCALE;

        /// <summary>The second-half counterpart, and overtime's.</summary>
        public const float OUT_OF_BOUNDS_STOPS_CLOCK_SECOND_HALF_SECONDS = 300f * CLOCK_SCALE;

        /// <summary>Physics ticks from the snap to a kneel-down being over.</summary>
        public const int KNEEL_TICKS = 25;

        /// <summary>Physics ticks from the snap to the spike hitting the turf.</summary>
        public const int SPIKE_TICKS = 12;

        // --- Timeouts --------------------------------------------------------
        /// <summary>Timeouts each team has per half, as in the real game.</summary>
        public const int TIMEOUTS_PER_HALF = 3;

        /// <summary>Timeouts each team carries into overtime.</summary>
        public const int TIMEOUTS_IN_OVERTIME = 2;

        /// <summary>
        /// Seconds left in a half under which a team that needs the clock starts
        /// spending timeouts. A timeout is worth exactly HUDDLE_SECONDS here — it
        /// is the huddle that does not get charged — so three of them inside this
        /// window buy back a third of it. Matches ONSIDE_SECONDS_REMAINING: the two
        /// are the same judgement, that the game has reached its last fifth of a
        /// quarter — the last minute of five, when this was 60.
        /// </summary>
        public const float TIMEOUT_WINDOW_SECONDS = 24f;

        // --- Pre-snap fouls --------------------------------------------------
        // Drawn by Systems_SeededDisciplineModel during the pre-snap and refereed
        // like any other foul (Systems_PenaltySystem). Played games only.
        /// <summary>
        /// Chance per snap that an offense of average discipline false-starts.
        /// NFL teams are flagged for it about once a game each, in about
        /// sixty-five snaps; at this game's seventy-five snaps shared between two
        /// teams, 0.02 is one or two a game in total.
        /// </summary>
        public const float FALSE_START_CHANCE = 0.02f;

        /// <summary>The defense's equivalent — offside and encroachment together.</summary>
        public const float OFFSIDE_CHANCE = 0.012f;

        /// <summary>
        /// How far a player's discipline trait moves his share of the chance: at
        /// 0.8 the least disciplined player is flagged nine times as often as the
        /// most, and the average player exactly as often as the rate says.
        /// </summary>
        public const float PENALTY_DISCIPLINE_WEIGHT = 0.8f;

        // --- Downs -----------------------------------------------------------
        public const int DOWNS_PER_SERIES = 4;

        public const float YARDS_TO_GAIN = 10f;

        // --- Scoring ---------------------------------------------------------
        public const int TOUCHDOWN_POINTS = 6;

        /// <summary>A kicked try. Played since revision 14, from EXTRA_POINT_YARD_LINE.</summary>
        public const int EXTRA_POINT_POINTS = 1;

        public const int SAFETY_POINTS = 2;

        /// <summary>
        /// A try from the two that reaches the end zone. Played since revision 14;
        /// WHICH try a team takes is still the score's and the clock's decision.
        /// </summary>
        public const int TWO_POINT_POINTS = 2;

        /// <summary>
        /// What the defense scores by returning a try the whole way — an interception,
        /// a fumble, a blocked kick taken back to the other end.
        /// </summary>
        public const int DEFENSIVE_TRY_POINTS = 2;

        public const int FIELD_GOAL_POINTS = 3;

        // --- Kicking ---------------------------------------------------------
        /// <summary>
        /// Yards added to the distance-to-goal-line to get the real length of a
        /// field goal: ten yards of end zone plus seven yards from the line of
        /// scrimmage back to the hold. A kick from the opponent's 30 is therefore a
        /// 47-yarder, which is how every broadcast and every kicker measures it.
        /// </summary>
        public const float FIELD_GOAL_SNAP_YARDS = 17f;

        /// <summary>
        /// Longest attempt the quarterback may call. It used to be the longest that
        /// went in — a cliff — and since revision 14 the kick itself decides that
        /// (Systems_SimConstants.KICKER_CARRY_YARDS); this only keeps a quarterback
        /// from calling a sixty-five-yarder.
        /// </summary>
        public const float FIELD_GOAL_MAX_YARDS = 55f;

        /// <summary>The opponent's yard line a kicked try is snapped from: a 33-yard kick.</summary>
        public const float EXTRA_POINT_YARD_LINE = 15f;

        /// <summary>The opponent's yard line a two-point try is snapped from.</summary>
        public const float TWO_POINT_YARD_LINE = 2f;

        // --- Field position after a dead ball --------------------------------
        /// <summary>
        /// Where a touchback that is not a kickoff's is spotted: the team's own 20.
        /// A punt into the end zone, an interception downed in it, a fumble out of
        /// the back. Deliberately NOT the same constant as a kickoff touchback.
        /// </summary>
        public const float TOUCHBACK_YARD_LINE = 20f;

        /// <summary>
        /// Where a kickoff touchback is spotted: the receiving team's own 35, per
        /// the 2025 dynamic-kickoff rule.
        /// </summary>
        public const float KICKOFF_TOUCHBACK_YARD_LINE = 35f;

        /// <summary>The kicking team's own yard line a kickoff is taken from.</summary>
        public const float KICKOFF_YARD_LINE = 35f;

        /// <summary>
        /// The conceding team's own yard line its free kick after a safety is taken
        /// from. Revision 14 plays it; before, the scoring side was simply handed the
        /// ball on its own 40, which is where the return usually ends.
        /// </summary>
        public const float SAFETY_FREE_KICK_YARD_LINE = 20f;

        /// <summary>A kickoff out of bounds untouched: the receiving team's own 40.</summary>
        public const float KICKOFF_OUT_OF_BOUNDS_YARD_LINE = 40f;

        /// <summary>
        /// A missed field goal is spotted at the spot of the kick or here, whichever
        /// is further from the kicking team's goal — the defense never takes over
        /// inside its own 20 off a miss.
        /// </summary>
        public const float MISSED_FIELD_GOAL_MIN_YARD_LINE = 20f;

        /// <summary>
        /// A team trailing by more than this with the clock nearly gone will try an
        /// onside kick. Eight points is one score, so a team inside that still has a
        /// conventional path and should kick deep.
        /// </summary>
        public const int ONSIDE_TRAILING_BY = 8;

        /// <summary>
        /// Seconds left in the fourth quarter under which an onside kick becomes the
        /// right call.
        /// </summary>
        public const float ONSIDE_SECONDS_REMAINING = 24f;

        /// <summary>
        /// A drive may not start inside an end zone, so every computed line of
        /// scrimmage is clamped this many yards clear of both goal lines.
        /// </summary>
        public const float MIN_YARDS_FROM_GOAL_LINE = 1f;

        // --- Penalty enforcement -----------------------------------------------
        /// <summary>
        /// Pass interference in the end zone: the ball at the one, first and goal.
        /// </summary>
        public const float END_ZONE_INTERFERENCE_YARD_LINE = 1f;

        // =====================================================================
        // Revision 19: the realism pass. All of these are GAME-layer — none is
        // read in training, so tuning any of them needs no retrain.
        // =====================================================================

        /// <summary>
        /// A full-length quarter. About eighteen snaps fit in QUARTER_SECONDS; this
        /// fits about thirty-one, so four of them make the hundred and twenty-five
        /// snaps an NFL game has. The clock thresholds are not rescaled with it:
        /// they are about how fast the clock runs (see Systems_GameLength).
        /// </summary>
        public const float FULL_QUARTER_SECONDS = 200f;

        // --- Tempo ---------------------------------------------------------------

        /// <summary>
        /// The huddle of an offense protecting a lead in the fourth quarter, as a
        /// multiple of HUDDLE_SECONDS: it lets the play clock run down.
        /// </summary>
        public const float MILK_CLOCK_HUDDLE_SCALE = 1.5f;

        /// <summary>The huddle of an offense chasing a score late, as a multiple of HUDDLE_SECONDS.</summary>
        public const float CHASING_HUDDLE_SCALE = 0.6f;

        /// <summary>Seconds left in the game below which the score starts to set the tempo.</summary>
        public const float LATE_GAME_SECONDS = 600f * CLOCK_SCALE;

        // --- The depth chart -----------------------------------------------------

        /// <summary>Fraction of an athlete's fatigue still there after a snap spent on the sideline.</summary>
        public const float BENCH_FATIGUE_CARRIED = 0.35f;

        /// <summary>Fatigue at which a starting defensive lineman comes off for his backup.</summary>
        public const float ROTATE_OUT_FATIGUE_LINE = 0.45f;

        /// <summary>Fatigue at which a starting back comes off for his backup.</summary>
        public const float ROTATE_OUT_FATIGUE_BACK = 0.50f;

        /// <summary>Fatigue at which a starting receiver, tight end or linebacker comes off.</summary>
        public const float ROTATE_OUT_FATIGUE_SKILL = 0.65f;

        /// <summary>Fatigue at which a starting corner or safety comes off.</summary>
        public const float ROTATE_OUT_FATIGUE_SECONDARY = 0.80f;

        /// <summary>A rotated-out starter goes back in once his fatigue is down to this.</summary>
        public const float ROTATE_BACK_FATIGUE = 0.10f;

        /// <summary>How much worse, on every trait, a backup is than the starter's draw.</summary>
        public const float BACKUP_TRAIT_PENALTY = 0.25f;

        /// <summary>How much worse the third man on the depth chart is.</summary>
        public const float RESERVE_TRAIT_PENALTY = 0.5f;

        // --- Injuries --------------------------------------------------------------

        /// <summary>
        /// Chance a tackle hurts the ball carrier, at a full-speed hit. About a
        /// hundred tackles a game make roughly one man hurt a game, most of them
        /// back after a few snaps.
        /// </summary>
        public const float INJURY_CHANCE_CARRIER = 0.008f;

        /// <summary>Chance a tackle hurts the tackler, at a full-speed hit.</summary>
        public const float INJURY_CHANCE_TACKLER = 0.003f;

        /// <summary>Closing speed, m/s, at which a hit carries the full injury chance.</summary>
        public const float INJURY_FULL_CLOSING_SPEED = 8f;

        /// <summary>The share of the full chance a gentle tackle still carries.</summary>
        public const float INJURY_HIT_FLOOR = 0.3f;

        /// <summary>Share of injuries that end the man's game.</summary>
        public const float INJURY_OUT_FOR_GAME_SHARE = 0.25f;

        /// <summary>Snaps a man who is only shaken up misses, at least.</summary>
        public const int INJURY_MIN_PLAYS = 3;

        /// <summary>Snaps a man who is only shaken up misses, at most.</summary>
        public const int INJURY_MAX_PLAYS = 15;

        // --- Pre-snap fouls --------------------------------------------------------

        /// <summary>Per snap: the offense is not set legally (seven on the line, no one covered up).</summary>
        public const float ILLEGAL_FORMATION_CHANCE = 0.005f;

        /// <summary>Per snap: two men moving at once, or not set a full second.</summary>
        public const float ILLEGAL_SHIFT_CHANCE = 0.002f;

        /// <summary>Per snap: twelve on the field, either side (usually the defense, on a substitution).</summary>
        public const float TOO_MANY_MEN_CHANCE = 0.002f;

        /// <summary>
        /// The visiting offense's false starts and delays in a loud stadium, as a
        /// multiple of the quiet rate (1 + this).
        /// </summary>
        public const float CROWD_NOISE_GAIN = 0.6f;

        /// <summary>Further multiple on a third or fourth down, when the crowd is loudest.</summary>
        public const float LOUD_DOWN_GAIN = 0.3f;

        /// <summary>The share of a team's Discipline profile that moves its pre-snap fouls.</summary>
        public const float TEAM_DISCIPLINE_WEIGHT = 0.4f;

        // --- The head coach ----------------------------------------------------

        /// <summary>
        /// Yards to go on fourth down that one full point of coach Aggression adds
        /// to the distance he will go for it from (or takes away, for a cautious one).
        /// </summary>
        public const float AGGRESSION_FOURTH_DOWN_YARDS = 1.5f;

        /// <summary>How far one full point of a team's PassLean moves its pass share on a normal down.</summary>
        public const float PASS_LEAN_SHARE = 0.12f;

        // --- The QB challenge's offense-only drill ------------------------------

        /// <summary>Own yard line the arcade game's first drive starts from, with no kickoff (Systems_GameLength.Arcade).</summary>
        public const float DRILL_START_YARD_LINE = 25f;

        /// <summary>
        /// The arcade game's dead-ball hold around the player's own snaps: long
        /// enough to read what the play earned, short enough to keep a two-minute
        /// game moving. The clock runs through it (TickDrillClock). Between the
        /// computer's snaps there is none.
        /// </summary>
        public const int DRILL_DEAD_BALL_TICKS = 40;

        /// <summary>
        /// The drill is casual practice, not a contest of equals: the player's
        /// team plays this far above its drawn traits (Systems_PlayerTraits, each
        /// in [-1, 1]) and the computer's defense this far below — surer throws
        /// and hands, a few more broken tackles, a slightly slower pursuit.
        /// Set from scripted playthroughs at human pace (2026-12-10): with no edge
        /// a two-minute game held one first down and passes gained two yards.
        /// </summary>
        public const float DRILL_TRAIT_EDGE = 0.6f;

        // --- Arcade balance: pass defense up, the run game open -----------------

        /// <summary>
        /// On the player's throws, a defender counts as this many times closer to
        /// the ball than he is when the break-up is rolled (Systems_BallSystem):
        /// coverage contests from PASS_BREAKUP_RADIUS times this, and harder up
        /// close. With the led tap-a-receiver pass every throw was open enough;
        /// passing carried the arcade game alone and no one ran the ball. Works
        /// with the coverage shells the defense plays on his snaps
        /// (Systems_QbChallengeSystem): 1.7 on top of them held passes to 28%,
        /// 1.3 gave back 11 yards an attempt.
        /// </summary>
        public const float DRILL_PASS_COVERAGE_SCALE = 1.5f;

        /// <summary>
        /// On the player's runs (no forward pass thrown on the down), the chance a
        /// hit or a wrap-up that would have held is slipped anyway
        /// (Systems_Referee.RunnerSlips): the scripted blocking leaves a back
        /// meeting tacklers near the line, and this is what lets a well-picked run
        /// get through them. 0.4 still left a handed-off back at half a yard a
        /// carry; tacklers swarm, and each one is another roll.
        /// </summary>
        public const float DRILL_RUN_ESCAPE_CHANCE = 0.75f;

        /// <summary>
        /// Physics ticks (1 s) the computer's defense keeps playing the pass
        /// after the ball is handed to a back on the player's snap: every man holds
        /// his ground, the line engaged and the rest in their drops
        /// (Agent_FootballPlayer's DefensiveTarget). 0.6 s gave 1.7 yards a carry. The beat a run needs to reach the line; without it
        /// a handed-off back was met in the backfield on most carries.
        /// </summary>
        public const int DRILL_RUN_READ_TICKS = 50;
    }
}
