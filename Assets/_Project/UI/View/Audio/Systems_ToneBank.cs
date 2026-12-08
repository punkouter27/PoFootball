using UnityEngine;

namespace PoFootball.Views
{
    /// <summary>
    /// Builds every sound in the game as raw samples at load time.
    ///
    /// WHY SYNTHESISED. docs/ASSETS.md is explicit that the project's only art
    /// dependency is eight generated PNGs, and that Asset Store audio packs cannot
    /// be fetched without a signed-in human clicking "Add to My Assets". Shipping a
    /// game that is silent until someone does that is worse than shipping one that
    /// makes its own noise, and a whistle is a swept square wave — there is not
    /// much to import. Every clip here is a few kilobytes of float array built once
    /// at startup.
    ///
    /// If real recordings are imported later, Systems_AudioView takes serialized
    /// overrides and these become the fallback.
    ///
    /// Nothing here allocates after Build — clips are created once and reused.
    /// </summary>
    /// <remarks>
    /// Eight cues, two layers under the tackle (Thud, Crack), one bed, two
    /// held loops (Grind, Scrum), one UI tick, and the synthesis primitives. A second
    /// file once extended this with crowd layers, cue variants, an organ and a PA;
    /// it was three times the size of this one and none of it told a viewer
    /// anything about the game, so it is gone. Keep additions here to sounds that
    /// carry information.
    /// </remarks>
    public static class Systems_ToneBank
    {
        private const int SAMPLE_RATE = 44100;

        /// <summary>
        /// Referee's whistle: a hard two-tone shriek with a fast attack. Two close
        /// frequencies beating against each other is what gives a real whistle its
        /// warble, and it is the single cue that reads as "football" instantly.
        /// </summary>
        public static AudioClip Whistle()
        {
            return Build("Whistle", 0.45f, (t, duration) =>
            {
                float envelope = Attack(t, 0.01f) * Release(t, duration, 0.12f);
                float warble = 1f + (0.010f * Mathf.Sin(2f * Mathf.PI * 18f * t));

                float first = Square(3150f * warble, t);
                float second = Square(4020f * warble, t);

                return envelope * 0.28f * ((first * 0.6f) + (second * 0.4f));
            });
        }

        /// <summary>
        /// Pad pop on a tackle: a short burst of filtered noise with a low thump
        /// under it. Pitched noise rather than a tone because a collision has no
        /// fundamental — it is broadband, and a sine here would sound like a beep.
        /// </summary>
        public static AudioClip Impact()
        {
            System.Random random = new System.Random(20260810);
            float lowPassState = 0f;

            return Build("Impact", 0.22f, (t, duration) =>
            {
                float envelope = Attack(t, 0.002f) * Release(t, duration, 0.16f);

                float noise = (float)((random.NextDouble() * 2.0) - 1.0);

                // One-pole low pass. Raw white noise reads as a hiss; rolling the
                // top off leaves the thud.
                lowPassState += (noise - lowPassState) * 0.28f;

                float thump = Mathf.Sin(2f * Mathf.PI * 90f * t) * Mathf.Exp(-22f * t);

                return envelope * 0.55f * ((lowPassState * 0.8f) + (thump * 0.6f));
            });
        }

        /// <summary>
        /// The body under a tackle: the low end the pop leaves out, played UNDER
        /// it and weighted by the tackler's mass. A 140 kg lineman landing is a
        /// thud you feel; a 92 kg corner is barely there. A sine sweeping down
        /// from 70 to 40 Hz — the floor going out of a chest — over noise with the
        /// filter almost shut, and nothing above a few hundred hertz, so it adds
        /// weight to the pop and never a second attack.
        /// </summary>
        public static AudioClip Thud()
        {
            System.Random random = new System.Random(20261022);
            float lowPassState = 0f;
            float phase = 0f;

            return Build("Thud", 0.3f, (t, duration) =>
            {
                float envelope = Attack(t, 0.004f) * Release(t, duration, 0.24f);

                float frequency = Mathf.Lerp(70f, 40f, t / duration);
                phase += frequency / SAMPLE_RATE;
                float body = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-9f * t);

                float noise = (float)((random.NextDouble() * 2.0) - 1.0);
                lowPassState += (noise - lowPassState) * 0.03f;

                return envelope * 0.9f * ((body * 0.8f) + (lowPassState * 2.2f));
            });
        }

        /// <summary>
        /// Pads and helmets cracking on a hit hard enough to strip the ball: a
        /// transient a twentieth of a second long, all top end, with a hard
        /// knock in it. It plays ONLY at Systems_SimConstants.FUMBLE_CLOSING_SPEED
        /// and above — the threshold Systems_ImpactView's ring, its turf ripple
        /// and Systems_PostProcessView's lens pulse share — so a viewer who hears
        /// it is hearing the fumble model's dice being picked up. Every ordinary
        /// tackle stays the pop and the thud.
        /// </summary>
        public static AudioClip Crack()
        {
            System.Random random = new System.Random(20261023);
            float lowPassState = 0f;

            return Build("Crack", 0.07f, (t, duration) =>
            {
                float envelope = Attack(t, 0.0005f) * Release(t, duration, 0.06f);

                float noise = (float)((random.NextDouble() * 2.0) - 1.0);
                lowPassState += (noise - lowPassState) * 0.3f;

                float knock = Mathf.Sin(2f * Mathf.PI * 1750f * t) * Mathf.Exp(-90f * t);

                return envelope * 0.55f * (((noise - lowPassState) * 0.9f) + (knock * 0.6f));
            });
        }

        /// <summary>
        /// The line engaged, as one sustained noise: eleven bodies leaning on
        /// eleven others. Looping, held at silence by Systems_AudioView and opened
        /// by how much contact the solver has been reporting, so it swells at the
        /// snap and settles as the blocks lock up. Lower and slower than the
        /// grind — the grind is two bodies sliding, this is a wall pushing — with
        /// an uneven grunt in the amplitude so it reads as people and not as wind.
        /// </summary>
        public static AudioClip Scrum()
        {
            System.Random random = new System.Random(20261024);
            float low = 0f;
            float lower = 0f;

            return Build("Scrum", 3.2f, (t, duration) =>
            {
                float noise = (float)((random.NextDouble() * 2.0) - 1.0);

                low += (noise - low) * 0.05f;
                lower += (low - lower) * 0.012f;

                // Rates chosen not to divide the loop, so the grunts never line up
                // the same way twice in a row.
                float grunt = 0.6f + (0.25f * Mathf.Abs(Mathf.Sin(2f * Mathf.PI * 2.7f * t)))
                    + (0.15f * Mathf.Sin(2f * Mathf.PI * 6.1f * t));

                float seam = Mathf.Min(1f, Mathf.Min(t, duration - t) / 0.2f);

                return (low - (lower * 0.6f)) * 2.4f * grunt * seam;
            });
        }

        /// <summary>
        /// Pads meeting away from the ball: a shove, not a pop. It is heard several
        /// times on every play and the tackle is heard once, so the two must not be
        /// confusable — a block that sounded like a hit would announce the end of a
        /// play that is still going. Same construction as the impact with the top
        /// taken off: the filter nearly shut, a slower attack so there is no crack
        /// at the front, and a lower thump carrying most of it.
        /// </summary>
        public static AudioClip Block()
        {
            System.Random random = new System.Random(20261004);
            float lowPassState = 0f;

            return Build("Block", 0.16f, (t, duration) =>
            {
                float envelope = Attack(t, 0.006f) * Release(t, duration, 0.12f);

                float noise = (float)((random.NextDouble() * 2.0) - 1.0);

                // A pole this far shut leaves a fraction of the noise's level
                // behind it, which is what the gain below is making back.
                lowPassState += (noise - lowPassState) * 0.09f;

                float thump = Mathf.Sin(2f * Mathf.PI * 62f * t) * Mathf.Exp(-16f * t);

                return envelope * 0.6f * ((lowPassState * 1.6f) + (thump * 0.7f));
            });
        }

        /// <summary>
        /// A cleat biting the turf on a hard cut: a short scrape of high-passed
        /// noise with nothing under it. It is the only field sound with no low
        /// end, and that is what keeps it apart from the block and the tackle — a
        /// cut is a foot tearing grass, not two bodies meeting, so it must never
        /// be heard as contact. The high pass is the noise minus a one-pole low
        /// pass of itself, the same filter the others use turned inside out.
        /// </summary>
        public static AudioClip Cut()
        {
            System.Random random = new System.Random(20261005);
            float lowPassState = 0f;

            return Build("Cut", 0.09f, (t, duration) =>
            {
                float envelope = Attack(t, 0.003f) * Release(t, duration, 0.08f);

                float noise = (float)((random.NextDouble() * 2.0) - 1.0);
                lowPassState += (noise - lowPassState) * 0.2f;

                return envelope * 0.45f * (noise - lowPassState);
            });
        }

        /// <summary>
        /// The ball leaving the hand: a short breath of noise whose brightness
        /// rises as it goes. A filter opening rather than a pitch climbing, because
        /// a thrown ball is air moving and has no note — the same reason the impact
        /// is noise and not a tone.
        /// </summary>
        public static AudioClip Throw()
        {
            System.Random random = new System.Random(20261002);
            float lowPassState = 0f;

            return Build("Throw", 0.2f, (t, duration) =>
            {
                float envelope = Attack(t, 0.03f) * Release(t, duration, 0.14f);

                float noise = (float)((random.NextDouble() * 2.0) - 1.0);

                // The pole moves from nearly shut to half open across the clip,
                // which is the whole of the whoosh.
                float openness = Mathf.Lerp(0.04f, 0.5f, t / duration);
                lowPassState += (noise - lowPassState) * openness;

                return envelope * 0.5f * lowPassState;
            });
        }

        /// <summary>
        /// Hands on leather: a slap, shorter and brighter than the pad pop, with a
        /// small knock under it. It has to be told apart from a tackle by ear on
        /// the same play, a second or so before one, so it shares the impact's
        /// construction and none of its numbers — half the length, no low thump,
        /// and a filter left open enough to keep the snap of the attack.
        /// </summary>
        public static AudioClip Catch()
        {
            System.Random random = new System.Random(20261003);
            float lowPassState = 0f;

            return Build("Catch", 0.11f, (t, duration) =>
            {
                float envelope = Attack(t, 0.001f) * Release(t, duration, 0.09f);

                float noise = (float)((random.NextDouble() * 2.0) - 1.0);
                lowPassState += (noise - lowPassState) * 0.6f;

                float knock = Mathf.Sin(2f * Mathf.PI * 310f * t) * Mathf.Exp(-60f * t);

                return envelope * 0.5f * ((lowPassState * 0.7f) + (knock * 0.5f));
            });
        }

        /// <summary>Rising two-note figure for a first down. Short, bright, unmistakable.</summary>
        public static AudioClip FirstDown()
        {
            return Build("FirstDown", 0.30f, (t, duration) =>
            {
                float envelope = Attack(t, 0.005f) * Release(t, duration, 0.18f);
                float frequency = t < 0.12f ? 660f : 880f;

                return envelope * 0.22f * Triangle(frequency, t);
            });
        }

        /// <summary>
        /// Touchdown fanfare: a three-note arpeggio. The one sound allowed to be
        /// longer than a third of a second.
        /// </summary>
        public static AudioClip Touchdown()
        {
            return Build("Touchdown", 0.9f, (t, duration) =>
            {
                float envelope = Attack(t, 0.005f) * Release(t, duration, 0.35f);

                float frequency = 523.25f;
                if (t > 0.30f) { frequency = 659.25f; }
                if (t > 0.55f) { frequency = 783.99f; }

                float body = Triangle(frequency, t);
                float shimmer = Triangle(frequency * 2f, t) * 0.25f;

                return envelope * 0.26f * (body + shimmer);
            });
        }

        /// <summary>Descending figure for a turnover — the inverse of the first-down cue.</summary>
        public static AudioClip Turnover()
        {
            return Build("Turnover", 0.5f, (t, duration) =>
            {
                float envelope = Attack(t, 0.005f) * Release(t, duration, 0.3f);
                float frequency = Mathf.Lerp(520f, 190f, t / duration);

                return envelope * 0.26f * Triangle(frequency, t);
            });
        }

        /// <summary>
        /// Looping crowd wash: many detuned noise bands. Not a real crowd, but at a
        /// low level under the action it does the job a stadium bed does — filling
        /// the silence so the discrete cues have something to cut through.
        /// </summary>
        public static AudioClip Crowd()
        {
            System.Random random = new System.Random(1926);
            float low = 0f;
            float band = 0f;

            return Build("Crowd", 4f, (t, duration) =>
            {
                float noise = (float)((random.NextDouble() * 2.0) - 1.0);

                low += (noise - low) * 0.05f;
                band += ((noise - low) - band) * 0.35f;

                // Slow swells so the bed breathes instead of sitting flat.
                float swell = 0.75f + (0.25f * Mathf.Sin(2f * Mathf.PI * 0.23f * t))
                    + (0.15f * Mathf.Sin(2f * Mathf.PI * 0.07f * t));

                // Cross-fade the loop into itself so the seam is inaudible.
                float seam = Mathf.Min(1f, Mathf.Min(t, duration - t) / 0.25f);

                return band * 0.5f * swell * seam;
            });
        }

        /// <summary>
        /// Looping scrape for a defender who has hold of the carrier and is being
        /// dragged: pads and cloth working against each other. The only field
        /// sound that loops, because it is the only one that is a duration rather
        /// than an instant — Systems_AudioView holds it at silence and opens it
        /// with the relative speed of the two bodies.
        ///
        /// A BAND, NOT A THUD AND NOT A HISS. The block and the tackle own the low
        /// end and the cut owns the top; this sits between them so a wrap-up under
        /// way cannot be heard as either. Noise low-passed, with a slower low pass
        /// of itself taken back out.
        /// </summary>
        public static AudioClip Grind()
        {
            System.Random random = new System.Random(20261006);
            float upper = 0f;
            float lower = 0f;

            return Build("Grind", 2.4f, (t, duration) =>
            {
                float noise = (float)((random.NextDouble() * 2.0) - 1.0);

                upper += (noise - upper) * 0.22f;
                lower += (upper - lower) * 0.035f;

                // Uneven on purpose. A scrape at a constant level is a hiss; two
                // rates that never line up are what make it sound like friction
                // catching and letting go.
                float flutter = 0.7f + (0.2f * Mathf.Sin(2f * Mathf.PI * 11f * t))
                    + (0.1f * Mathf.Sin(2f * Mathf.PI * 4.3f * t));

                // The same seam the crowd bed uses, shorter because the loop is.
                float seam = Mathf.Min(1f, Mathf.Min(t, duration - t) / 0.08f);

                return (upper - lower) * 1.5f * flutter * seam;
            });
        }

        // --- #20 Velocity-scaled tactile UI micro-foley ---------------------

        public static AudioClip UiPrimaryChime()
        {
            return Build("UiPrimaryChime", 0.16f, (t, duration) =>
            {
                float env = Attack(t, 0.004f) * Mathf.Exp(-18f * t);
                float f1 = Mathf.Sin(2f * Mathf.PI * 523.25f * t);
                float f2 = Mathf.Sin(2f * Mathf.PI * 659.25f * t) * 0.65f;
                float f3 = Triangle(1046.5f, t) * 0.25f;
                return env * 0.35f * (f1 + f2 + f3);
            });
        }

        public static AudioClip UiToggleDetent()
        {
            return Build("UiToggleDetent", 0.045f, (t, duration) =>
            {
                float env = Attack(t, 0.0015f) * Mathf.Exp(-75f * t);
                float wood = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(1450f, 680f, t / duration) * t);
                return env * 0.38f * wood;
            });
        }

        // --- #18 Weather-adaptive kinematic turf foley ----------------------

        public static AudioClip MudSquelch()
        {
            System.Random random = new System.Random(20261201);
            float lp = 0f;
            float bp = 0f;
            return Build("MudSquelch", 0.18f, (t, duration) =>
            {
                float env = Attack(t, 0.008f) * Release(t, duration, 0.12f);
                float noise = (float)((random.NextDouble() * 2.0) - 1.0);
                float sweep = Mathf.Lerp(0.06f, 0.24f, t / duration);
                lp += (noise - lp) * sweep;
                bp += (lp - bp) * 0.04f;
                float bubble = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(190f, 520f, t / duration) * t) * 0.35f;
                return env * 0.55f * ((lp - bp) * 1.4f + bubble);
            });
        }

        public static AudioClip SnowCrunch()
        {
            System.Random random = new System.Random(20261202);
            float prev = 0f;
            return Build("SnowCrunch", 0.14f, (t, duration) =>
            {
                float env = Attack(t, 0.004f) * Release(t, duration, 0.09f);
                float noise = (float)((random.NextDouble() * 2.0) - 1.0);
                float hp = noise - prev;
                prev = noise * 0.65f;
                float grain = 0.55f + 0.45f * Mathf.Sin(2f * Mathf.PI * 52f * t);
                return env * 0.36f * hp * grain;
            });
        }

        // --- #19 Reactive game-state tension & harmonic brass stingers ------

        public static AudioClip TensionSnare()
        {
            System.Random random = new System.Random(20261203);
            float lp = 0f;
            return Build("TensionSnare", 0.11f, (t, duration) =>
            {
                float env = Attack(t, 0.001f) * Mathf.Exp(-34f * t);
                float noise = (float)((random.NextDouble() * 2.0) - 1.0);
                lp += (noise - lp) * 0.45f;
                float shell = Mathf.Sin(2f * Mathf.PI * 195f * t) * Mathf.Exp(-42f * t);
                return env * 0.35f * ((noise - lp) * 0.85f + shell * 0.5f);
            });
        }

        public static AudioClip BrassFanfare()
        {
            return Build("BrassFanfare", 0.85f, (t, duration) =>
            {
                float env = Attack(t, 0.025f) * Release(t, duration, 0.35f);
                float root = t < 0.22f ? 261.63f : (t < 0.44f ? 329.63f : 392.00f);
                float fifth = root * 1.498f;
                float brass1 = Triangle(root, t) * 0.55f + (Square(root, t) * 0.14f);
                float brass2 = Triangle(fifth, t) * 0.35f;
                return env * 0.32f * (brass1 + brass2);
            });
        }

        public static AudioClip TurnoverSting()
        {
            return Build("TurnoverSting", 0.55f, (t, duration) =>
            {
                float env = Attack(t, 0.015f) * Release(t, duration, 0.28f);
                float freq = Mathf.Lerp(233.08f, 164.81f, t / duration);
                float dim = Triangle(freq, t) * 0.6f + Triangle(freq * 1.414f, t) * 0.35f;
                return env * 0.30f * dim;
            });
        }

        // --- #17 Bio-acoustic procedural animal vocalizations per role ------

        /// <summary>Quarterback (Hawk/Eagle): sweeping raptor syrinx cry.</summary>
        public static AudioClip AnimalHawkCry()
        {
            float phase = 0f;
            return Build("AnimalHawkCry", 0.48f, (t, duration) =>
            {
                float u = t / duration;
                float env = Attack(t, 0.025f) * Release(t, duration, 0.16f);
                float vibrato = 1f + (0.028f * Mathf.Sin(2f * Mathf.PI * 30f * t));
                float freq = Mathf.Lerp(2680f, 1380f, u * u) * vibrato;
                phase += freq / SAMPLE_RATE;
                float fundamental = Mathf.Sin(2f * Mathf.PI * phase);
                float overtone = Mathf.Sin(4f * Mathf.PI * phase) * 0.38f;
                float third = Mathf.Sin(6f * Mathf.PI * phase) * 0.14f;
                return env * 0.26f * (fundamental + overtone + third);
            });
        }

        /// <summary>RB / WR (Panther): FM-modulated big-cat breakaway snarl.</summary>
        public static AudioClip AnimalPantherSnarl()
        {
            System.Random random = new System.Random(20261204);
            float phase = 0f;
            float lp = 0f;
            return Build("AnimalPantherSnarl", 0.42f, (t, duration) =>
            {
                float u = t / duration;
                float env = Attack(t, 0.02f) * Release(t, duration, 0.18f);
                float baseFreq = Mathf.Lerp(210f, 118f, u);
                float fmMod = Mathf.Sin(2f * Mathf.PI * 38f * t) * 32f;
                phase += (baseFreq + fmMod) / SAMPLE_RATE;
                float vocal = (float)System.Math.Tanh(Mathf.Sin(2f * Mathf.PI * phase) * 2.4f);
                float breath = (float)((random.NextDouble() * 2.0) - 1.0);
                lp += (breath - lp) * 0.18f;
                return env * 0.34f * ((vocal * 0.65f) + (lp * 0.55f));
            });
        }

        /// <summary>RB / WR (Cheetah): quick high-agility feline chirp on sharp cuts.</summary>
        public static AudioClip AnimalCheetahChirp()
        {
            float phase = 0f;
            return Build("AnimalCheetahChirp", 0.16f, (t, duration) =>
            {
                float u = t / duration;
                float env = Attack(t, 0.01f) * Release(t, duration, 0.06f);
                float freq = Mathf.Lerp(1150f, 2250f, Mathf.Sin(u * Mathf.PI));
                phase += freq / SAMPLE_RATE;
                return env * 0.24f * (Mathf.Sin(2f * Mathf.PI * phase) + (0.25f * Triangle(freq * 2f, t)));
            });
        }

        /// <summary>OL / DL (Bear/Bull): deep resonant sub-bass trench growl & snort.</summary>
        public static AudioClip AnimalBearGrowl()
        {
            System.Random random = new System.Random(20261205);
            float phase = 0f;
            float lp = 0f;
            return Build("AnimalBearGrowl", 0.52f, (t, duration) =>
            {
                float u = t / duration;
                float env = Attack(t, 0.04f) * Release(t, duration, 0.22f);
                float freq = Mathf.Lerp(96f, 64f, u) + (Mathf.Sin(2f * Mathf.PI * 24f * t) * 14f);
                phase += freq / SAMPLE_RATE;
                float rumble = (float)System.Math.Tanh((Mathf.Sin(2f * Mathf.PI * phase) + 0.5f * Mathf.Sin(4f * Mathf.PI * phase)) * 2.1f);
                float snort = (float)((random.NextDouble() * 2.0) - 1.0);
                lp += (snort - lp) * 0.09f;
                return env * 0.42f * ((rumble * 0.72f) + (lp * 0.65f));
            });
        }

        /// <summary>LB / DB (Wolf): pack blitz howl sweeping up and settling.</summary>
        public static AudioClip AnimalWolfHowl()
        {
            float phase = 0f;
            return Build("AnimalWolfHowl", 0.68f, (t, duration) =>
            {
                float u = t / duration;
                float env = Attack(t, 0.09f) * Release(t, duration, 0.26f);
                float contour = u < 0.35f
                    ? Mathf.Lerp(360f, 640f, u / 0.35f)
                    : Mathf.Lerp(640f, 410f, (u - 0.35f) / 0.65f);
                float vib = 1f + (0.016f * Mathf.Sin(2f * Mathf.PI * 6.5f * t));
                phase += (contour * vib) / SAMPLE_RATE;
                float body = Mathf.Sin(2f * Mathf.PI * phase) * 0.72f
                    + Mathf.Sin(4f * Mathf.PI * phase) * 0.22f
                    + Mathf.Sin(6f * Mathf.PI * phase) * 0.08f;
                return env * 0.28f * body;
            });
        }

        /// <summary>LB / DB (Predator): sharp bark/snap on interceptions & strip hits.</summary>
        public static AudioClip AnimalPredatorSnap()
        {
            System.Random random = new System.Random(20261206);
            float phase = 0f;
            float lp = 0f;
            return Build("AnimalPredatorSnap", 0.20f, (t, duration) =>
            {
                float u = t / duration;
                float env = Attack(t, 0.008f) * Mathf.Exp(-14f * t);
                float freq = Mathf.Lerp(540f, 185f, u);
                phase += freq / SAMPLE_RATE;
                float bark = (float)System.Math.Tanh(Mathf.Sin(2f * Mathf.PI * phase) * 2.8f);
                float snap = (float)((random.NextDouble() * 2.0) - 1.0);
                lp += (snap - lp) * 0.25f;
                return env * 0.38f * ((bark * 0.7f) + (lp * 0.45f));
            });
        }

        // --- Synthesis primitives -------------------------------------------

        private delegate float SampleSource(float time, float duration);

        private static AudioClip Build(string clipName, float duration, SampleSource source)
        {
            int sampleCount = Mathf.CeilToInt(SAMPLE_RATE * duration);
            float[] samples = new float[sampleCount];

            for (int index = 0; index < sampleCount; index++)
            {
                float time = index / (float)SAMPLE_RATE;
                samples[index] = Mathf.Clamp(source(time, duration), -1f, 1f);
            }

            AudioClip clip = AudioClip.Create(clipName, sampleCount, 1, SAMPLE_RATE, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static float Attack(float time, float attackSeconds)
        {
            return attackSeconds <= 0f ? 1f : Mathf.Clamp01(time / attackSeconds);
        }

        private static float Release(float time, float duration, float releaseSeconds)
        {
            float remaining = duration - time;
            return releaseSeconds <= 0f ? 1f : Mathf.Clamp01(remaining / releaseSeconds);
        }

        private static float Square(float frequency, float time)
        {
            return Mathf.Sin(2f * Mathf.PI * frequency * time) >= 0f ? 1f : -1f;
        }

        /// <summary>
        /// Triangle rather than sine for the musical cues: it carries a little
        /// harmonic content, so it stays audible over the crowd bed at a volume a
        /// sine would disappear at.
        /// </summary>
        private static float Triangle(float frequency, float time)
        {
            float phase = (frequency * time) % 1f;
            return (4f * Mathf.Abs(phase - 0.5f)) - 1f;
        }
    }
}
