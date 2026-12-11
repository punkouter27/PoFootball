namespace PoFootball.Models
{
    /// <summary>
    /// What makes one athlete differ from another at the same position. Each value
    /// is a deviation in [-1, 1] from the role's own number in
    /// <see cref="Systems_RoleTable"/>, so default(Systems_PlayerTraits) is exactly
    /// the role-average player every brain through revision 13 was fitted against.
    ///
    /// WHY (revision 14). Systems_RoleTable is keyed on role alone, so both
    /// receivers, all five linemen and both corners were the same body eleven
    /// times over, and no matchup on the field was ever better or worse than
    /// another.
    ///
    /// The spreads are small on purpose: they separate athletes within a position
    /// without touching the depth chart between positions, which Systems_RoleTable
    /// measured its way to (the safety is faster than the back, the linebacker is
    /// not). The fastest lineman is still slower than the slowest fullback.
    ///
    /// Every player observes its own first four values (Sensor_FootballState), so a
    /// policy is told which body it is driving rather than left to infer it.
    ///
    /// REVISION 19 ADDS THREE THAT ARE ABOUT EXECUTION, NOT THE BODY. Through
    /// revision 18 every throw, catch and tackle was drawn from one curve for the
    /// whole league (Systems_ISkillModel): being fast or heavy was the only way to
    /// be good at anything. <see cref="Accuracy"/>, <see cref="Hands"/> and
    /// <see cref="Tackling"/> move those curves for one man. They are NOT in the
    /// observation vector: none of them changes what a control input does, only
    /// how often the result comes off, so the shapes — and every checkpoint's
    /// first layer — stay as they were.
    /// </summary>
    public readonly struct Systems_PlayerTraits
    {
        public Systems_PlayerTraits(float speed, float strength, float agility, float discipline)
            : this(speed, strength, agility, discipline, 0f, 0f, 0f)
        {
        }

        public Systems_PlayerTraits(
            float speed, float strength, float agility, float discipline,
            float accuracy, float hands, float tackling)
        {
            Speed = speed;
            Strength = strength;
            Agility = agility;
            Discipline = discipline;
            Accuracy = accuracy;
            Hands = hands;
            Tackling = tackling;
        }

        /// <summary>Top speed. Scales the drive force with it, so acceleration too.</summary>
        public float Speed { get; }

        /// <summary>
        /// Mass: what a body brings into a collision and takes out of one. For the
        /// man kicking the ball it is also his leg (Systems_SeededSkillModel.DrawKick).
        /// </summary>
        public float Strength { get; }

        /// <summary>Turn rate.</summary>
        public float Agility { get; }

        /// <summary>
        /// How rarely this player jumps the snap. Read only by the game layer's
        /// pre-snap flinch (Systems_SeededDisciplineModel); nothing in the dynamics
        /// depends on it.
        /// </summary>
        public float Discipline { get; }

        /// <summary>
        /// How tight this man's throws and kicks group: the width of the throw
        /// error and of a kick's scatter. Revision 19.
        /// </summary>
        public float Accuracy { get; }

        /// <summary>
        /// Whether he holds what reaches him: the drop, the interception, the muff,
        /// the pitch, and how hard he has to be hit before the ball comes out.
        /// Revision 19.
        /// </summary>
        public float Hands { get; }

        /// <summary>
        /// The tackle, from either side of it. A defender with more of it misses
        /// fewer hits and loses fewer wrap-ups; a carrier with more of it slips and
        /// breaks more. Revision 19.
        /// </summary>
        public float Tackling { get; }

        public float SpeedScale => 1f + (Speed * Systems_SimConstants.TRAIT_SPEED_SPREAD);

        public float MassScale => 1f + (Strength * Systems_SimConstants.TRAIT_MASS_SPREAD);

        public float TurnScale => 1f + (Agility * Systems_SimConstants.TRAIT_TURN_SPREAD);

        /// <summary>Multiplier on the width of this man's throw and kick error: below 1 is tighter.</summary>
        public float ErrorScale => 1f - (Accuracy * Systems_SimConstants.TRAIT_ACCURACY_SPREAD);

        /// <summary>Multiplier on this man's chance of dropping, muffing or giving up the ball: below 1 is surer.</summary>
        public float DropScale => 1f - (Hands * Systems_SimConstants.TRAIT_HANDS_SPREAD);

        /// <summary>Multiplier on how far this man's kick carries.</summary>
        public float LegScale => 1f + (Strength * Systems_SimConstants.TRAIT_LEG_SPREAD);

        /// <summary>The same athlete with every value moved by <paramref name="delta"/>, kept inside [-1, 1].</summary>
        public Systems_PlayerTraits Shifted(float delta)
        {
            return new Systems_PlayerTraits(
                Clamp(Speed + delta), Clamp(Strength + delta), Clamp(Agility + delta),
                Clamp(Discipline + delta), Clamp(Accuracy + delta), Clamp(Hands + delta),
                Clamp(Tackling + delta));
        }

        public static float Clamp(float value)
        {
            return value < -1f ? -1f : (value > 1f ? 1f : value);
        }
    }
}
