using NUnit.Framework;
using PoFootball.Systems;
using UnityEngine;

namespace PoFootball.Tests
{
    /// <summary>
    /// The QB challenge's fast-forward through the computer's snaps
    /// (Systems_SimSpeedSystem.SetFastForward): never slower than the viewer chose,
    /// never through a pause, and gone at the final whistle.
    /// </summary>
    public sealed class Systems_SimSpeedFastForwardTests
    {
        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
        }

        [Test]
        public void ScaleFor_FastForward_IsAFloorUnderTheViewersSpeed()
        {
            Assert.That(Systems_SimSpeedSystem.ScaleFor(1f, false, true),
                Is.EqualTo(Systems_SimSpeedSystem.FAST_FORWARD_SCALE));
            Assert.That(Systems_SimSpeedSystem.ScaleFor(0.5f, false, true),
                Is.EqualTo(Systems_SimSpeedSystem.FAST_FORWARD_SCALE));
            float aboveTheFloor = Systems_SimSpeedSystem.FAST_FORWARD_SCALE * 1.6f;
            Assert.That(Systems_SimSpeedSystem.ScaleFor(aboveTheFloor, false, true), Is.EqualTo(aboveTheFloor));
            Assert.That(Systems_SimSpeedSystem.ScaleFor(2f, false, false), Is.EqualTo(2f));
        }

        [Test]
        public void ScaleFor_Paused_StaysStoppedEvenFastForwarding()
        {
            Assert.That(Systems_SimSpeedSystem.ScaleFor(1f, true, true), Is.Zero);
        }

        [Test]
        public void SetFastForward_AppliesAndReleasesTheScale()
        {
            using (Systems_SimSpeedSystem speed = new Systems_SimSpeedSystem())
            {
                speed.SetFastForward(true);
                Assert.That(Time.timeScale, Is.EqualTo(Systems_SimSpeedSystem.FAST_FORWARD_SCALE));
                Assert.That(speed.Speed, Is.EqualTo(1f), "fast-forward must not change the viewer's choice");

                speed.SetFastForward(false);
                Assert.That(Time.timeScale, Is.EqualTo(1f));
            }
        }

        [Test]
        public void ResetToNormal_AtTheFinalWhistle_EndsAFastForward()
        {
            using (Systems_SimSpeedSystem speed = new Systems_SimSpeedSystem())
            {
                speed.SetFastForward(true);

                speed.ResetToNormal();

                Assert.That(Time.timeScale, Is.EqualTo(1f));
            }
        }
    }
}
