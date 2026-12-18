using UnityEngine;

namespace PoFootball.Models
{
    /// <summary>
    /// Where the ball is and who has it. Split out from Systems_PlayModel in
    /// milestone 2, when the ball stopped being permanently welded to one player.
    ///
    /// Flight is straight-line at constant speed across the plane: a thrown ball is
    /// either caught or ruled incomplete when it runs out of flight time.
    ///
    /// A PASS HAS A REAL HEIGHT SINCE REVISION 19 (<see cref="ArcHeight"/>, relative
    /// to the hands). Through revision 18 <see cref="Height"/> was drawn but never
    /// read, so a deep ball could be intercepted by a linebacker it was sailing
    /// over. Now Systems_BallSystem throws each pass with the climb that brings it
    /// back to hand height at the lead point, lets nobody catch it out of reach,
    /// lets a defensive lineman bat it, and rules it incomplete on the turf.
    /// <see cref="Height"/> stays the drawn arc, never below zero. The QB
    /// challenge's pass to a spot (ThrowToSpot) keeps its own rule: the human
    /// threw it at the grass, not at a man, so whether it is over a head is the
    /// whole of who can catch it.
    ///
    /// A KICKED BALL IS DIFFERENT, and that is revision 14. A punt that hangs four
    /// seconds is not catchable for most of those four seconds, and whether a field
    /// goal clears the crossbar is the whole of whether it is good, so for
    /// <see cref="Systems_BallState.Kicked"/> the height is a real third axis under
    /// real gravity, read by Systems_BallSystem.
    /// </summary>
    public sealed class Systems_BallModel
    {
        public Systems_BallState State { get; private set; } = Systems_BallState.Held;

        /// <summary>Formation slot of the holder. Meaningful only while Held.</summary>
        public int CarrierId { get; private set; }

        public Vector2 Position { get; private set; }

        /// <summary>Metres per second across the turf while InFlight, Kicked or Loose; zero while Held.</summary>
        public Vector2 Velocity { get; private set; }

        /// <summary>Physics ticks the current pass or kick has been airborne, or the ball has been loose.</summary>
        public int FlightTicks { get; private set; }

        /// <summary>Who threw or kicked it last, so the completion can be credited.</summary>
        public int ThrowerId { get; private set; } = -1;

        /// <summary>Where the throw or kick was released from, for measuring its length.</summary>
        public Vector2 ThrowOrigin { get; private set; }

        /// <summary>Forward pass or lateral, for the ball currently in flight.</summary>
        public Systems_PassKind PassKind { get; private set; }

        /// <summary>
        /// Furthest the ball has travelled up the field (+Y) during the current pass.
        /// Intentional grounding asks whether a throwaway reached the line of
        /// scrimmage, and where the ball happens to land does not answer that.
        /// </summary>
        public float FurthestFlightY { get; private set; }

        /// <summary>
        /// The side whose hands, foot or fumble last put the ball where it is — the
        /// IMPETUS, in the rulebook's word. While the ball is held it is simply the
        /// carrier's side. Touchback against safety turns on it.
        /// </summary>
        public Systems_TeamSide PossessingSide { get; private set; } = Systems_TeamSide.Offense;

        /// <summary>
        /// Bumped whenever the ball changes sides, is kicked, or comes loose. The
        /// dense yardage reward re-baselines on a change rather than paying the
        /// distance across it: forty-five yards of punt in the air is not the
        /// offense driving the ball, and an interception is not the defense's gain
        /// until it is returned.
        /// </summary>
        public int PossessionEpoch { get; private set; }

        /// <summary>
        /// Metres above the turf. Zero unless a pass or kick is in the air. For a
        /// pass this is the drawn arc, never below zero; the real one is
        /// <see cref="ArcHeight"/>.
        /// </summary>
        public float Height { get; private set; }

        /// <summary>
        /// A forward pass's height relative to the hands it left — and the hands
        /// that meet it, which are at the same height (revision 19). Below zero
        /// once it has dropped past them. Real: Systems_BallSystem lets nobody
        /// catch a ball over his reach or at his shoelaces, and a ball that
        /// reaches the turf is incomplete.
        /// </summary>
        public float ArcHeight { get; private set; }

        /// <summary>
        /// The wind's push on the ball in flight, m/s² across the turf (revision
        /// 19). Zero unless Systems_BallSystem set one for this throw or kick.
        /// </summary>
        public Vector2 Drift { get; private set; }

        /// <summary>Sets the wind's push for the flight just launched. Cleared by the next throw, kick or catch.</summary>
        public void SetDrift(Vector2 acceleration)
        {
            Drift = acceleration;
        }

        /// <summary>True while an airborne forward pass has been tipped/deflected and remains live.</summary>
        public bool IsTipped { get; private set; }

        /// <summary>Number of times the current pass has been deflected in flight.</summary>
        public int TipCount { get; private set; }

        /// <summary>
        /// Vertical speed of the third axis, integrated by AdvanceFlight. Held here
        /// rather than recomputed from FlightTicks so the arc is a genuine
        /// projectile that lands on its own.
        /// </summary>
        public float VerticalVelocity { get; private set; }

        public bool IsHeld => State == Systems_BallState.Held;

        public bool IsInFlight => State == Systems_BallState.InFlight;

        public bool IsKicked => State == Systems_BallState.Kicked;

        public bool IsLoose => State == Systems_BallState.Loose;

        /// <summary>In the air off a hand or a foot.</summary>
        public bool IsAirborne => State == Systems_BallState.InFlight || State == Systems_BallState.Kicked;

        /// <summary>
        /// Puts the ball in a carrier's hands. The side is the carrier's; a change of
        /// side bumps <see cref="PossessionEpoch"/>.
        /// </summary>
        public void AttachTo(int carrierId, Vector2 position, Systems_TeamSide side)
        {
            if (side != PossessingSide || State == Systems_BallState.Kicked
                || State == Systems_BallState.Loose)
            {
                PossessionEpoch++;
            }

            State = Systems_BallState.Held;
            CarrierId = carrierId;
            PossessingSide = side;
            Position = position;
            Velocity = Vector2.zero;
            FlightTicks = 0;
            ThrowerId = -1;
            Height = 0f;
            ArcHeight = 0f;
            Drift = Vector2.zero;
            VerticalVelocity = 0f;
            IsTipped = false;
            TipCount = 0;
        }

        /// <summary>
        /// The snap: the ball starts a new play in the offense's hands with nothing
        /// carried over from the last one.
        /// </summary>
        public void ResetForSnap(int carrierId, Vector2 position)
        {
            PossessionEpoch++;
            PossessingSide = Systems_TeamSide.Offense;
            AttachTo(carrierId, position, Systems_TeamSide.Offense);
        }

        /// <summary>Follows the carrier each tick while the ball is held.</summary>
        public void FollowCarrier(Vector2 position)
        {
            Position = position;
        }

        public void Throw(
            int throwerId, Vector2 origin, Vector2 velocity, Systems_PassKind kind)
        {
            State = Systems_BallState.InFlight;
            ThrowerId = throwerId;
            CarrierId = -1;
            ThrowOrigin = origin;
            Position = origin;
            Velocity = velocity;
            FlightTicks = 0;
            PassKind = kind;
            FurthestFlightY = origin.y;

            // Loft scales with how hard the ball was thrown, so a short flick stays
            // flat and a deep ball climbs — the arc reads as the throw it belongs to
            // rather than every pass rainbowing identically.
            Height = 0f;
            ArcHeight = 0f;
            Drift = Vector2.zero;
            VerticalVelocity = velocity.magnitude * Systems_SimConstants.PASS_LOFT_RATIO;
            HasLandingSpot = false;
            IsTipped = false;
            TipCount = 0;
        }

        /// <summary>
        /// A forward pass thrown with the climb Systems_BallSystem solved for it:
        /// the one that brings it back to hand height where the receiver is meant
        /// to meet it (revision 19).
        /// </summary>
        public void Throw(
            int throwerId, Vector2 origin, Vector2 velocity, Systems_PassKind kind, float verticalSpeed)
        {
            Throw(throwerId, origin, velocity, kind);
            VerticalVelocity = verticalSpeed;
        }

        /// <summary>
        /// THE QB CHALLENGE'S PASS TO A SPOT: thrown with the climb that brings it
        /// back to the turf exactly on <paramref name="landingSpot"/>, so for this
        /// ball the height is real — Systems_BallSystem lets nobody catch it while
        /// it is over their heads, and rules it incomplete where it comes down.
        /// </summary>
        public void ThrowToSpot(
            int throwerId, Vector2 origin, Vector2 velocity, float verticalSpeed,
            Vector2 landingSpot, int landingTicks)
        {
            Throw(throwerId, origin, velocity, Systems_PassKind.Forward);
            VerticalVelocity = verticalSpeed;
            LandingSpot = landingSpot;
            LandingTicks = landingTicks;
            HasLandingSpot = true;
        }

        /// <summary>Where a pass thrown to a spot comes down. Meaningful only while <see cref="HasLandingSpot"/>.</summary>
        public Vector2 LandingSpot { get; private set; }

        /// <summary>Flight ticks until it is down there.</summary>
        public int LandingTicks { get; private set; }

        private bool _hasLandingSpot;

        /// <summary>A pass to a spot is in the air.</summary>
        public bool HasLandingSpot
        {
            get => _hasLandingSpot && State == Systems_BallState.InFlight;
            private set => _hasLandingSpot = value;
        }

        /// <summary>
        /// A kick leaves the foot. <paramref name="groundVelocity"/> is its speed
        /// across the turf and <paramref name="verticalSpeed"/> its launch speed
        /// upward; Systems_BallSystem chose both to land where the kicker meant it,
        /// give or take what Systems_ISkillModel took off it.
        /// </summary>
        public void Kick(
            int kickerId, Vector2 origin, Vector2 groundVelocity, float verticalSpeed,
            Systems_TeamSide side)
        {
            State = Systems_BallState.Kicked;
            ThrowerId = kickerId;
            CarrierId = -1;
            ThrowOrigin = origin;
            Position = origin;
            Velocity = groundVelocity;
            FlightTicks = 0;
            PossessingSide = side;
            PossessionEpoch++;
            Height = Systems_SimConstants.KICK_LAUNCH_HEIGHT;
            ArcHeight = 0f;
            Drift = Vector2.zero;
            VerticalVelocity = verticalSpeed;
            IsTipped = false;
            TipCount = 0;
        }

        public void AdvanceFlight(float deltaTime)
        {
            Velocity += Drift * deltaTime;
            Position += Velocity * deltaTime;
            FlightTicks++;

            if (Position.y > FurthestFlightY)
            {
                FurthestFlightY = Position.y;
            }

            if (State == Systems_BallState.Kicked)
            {
                // A real projectile: allowed below zero so the caller sees the tick
                // it landed on rather than a ball that skims the turf forever.
                VerticalVelocity -= Systems_SimConstants.KICK_GRAVITY * deltaTime;
                Height += VerticalVelocity * deltaTime;
                return;
            }

            VerticalVelocity -= Systems_SimConstants.PASS_GRAVITY * deltaTime;
            ArcHeight += VerticalVelocity * deltaTime;
            Height = Mathf.Max(0f, ArcHeight);
        }

        public void MarkIncomplete()
        {
            State = Systems_BallState.Incomplete;
            Velocity = Vector2.zero;
            Height = 0f;
            ArcHeight = 0f;
            Drift = Vector2.zero;
            VerticalVelocity = 0f;
            IsTipped = false;
            TipCount = 0;
        }

        /// <summary>
        /// Tips/deflects an airborne forward pass upward into live tip-drill flight (#12).
        /// Remains catchable by either side until it hits the turf or leaves bounds.
        /// </summary>
        public void TipInFlight(Vector2 position, Vector2 newHorizontalVelocity, float upwardPopSpeed)
        {
            State = Systems_BallState.InFlight;
            PassKind = Systems_PassKind.Forward;
            Position = position;
            Velocity = newHorizontalVelocity;
            VerticalVelocity = Mathf.Max(2.0f, upwardPopSpeed);
            ArcHeight = Mathf.Max(0.4f, ArcHeight);
            Height = Mathf.Max(0.4f, Height);
            HasLandingSpot = false;
            IsTipped = true;
            TipCount++;
        }

        /// <summary>
        /// The ball is on the ground and live. <paramref name="impetusSide"/> is
        /// whoever put it there — the fumbling side, the kicking side.
        /// </summary>
        public void MakeLoose(Vector2 position, Vector2 velocity, Systems_TeamSide impetusSide)
        {
            State = Systems_BallState.Loose;
            CarrierId = -1;
            Position = position;
            Velocity = velocity;
            FlightTicks = 0;
            Height = 0f;
            ArcHeight = 0f;
            Drift = Vector2.zero;
            VerticalVelocity = 0f;
            PossessingSide = impetusSide;
            PossessionEpoch++;
        }

        /// <summary>A loose ball rolls and slows against the turf.</summary>
        public void AdvanceLoose(float deltaTime)
        {
            Position += Velocity * deltaTime;
            FlightTicks++;

            float speed = Velocity.magnitude;

            if (speed <= 0.0001f)
            {
                Velocity = Vector2.zero;
                return;
            }

            float slowed = Mathf.Max(
                0f, speed - (Systems_SimConstants.LOOSE_BALL_FRICTION * deltaTime));

            Velocity = Velocity * (slowed / speed);
        }
    }
}
