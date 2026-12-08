using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Compact ~176-byte per-matchup confidence & hot-hand EMA ledger (#14).
    /// Tracks exponential moving average win/success rate across all 22 formation slots
    /// so QBs target winning matchups and defenses shade safety help toward hot receivers.
    /// Equivalent to UE 5.8 TStaticArray&lt;float, 22&gt; &amp; .NET 10 Span&lt;float&gt; EMA buffer.
    /// </summary>
    public sealed class Systems_MatchupConfidenceLedger
    {
        private const float EMA_ALPHA = 0.35f;

        private readonly float[] _confidence = new float[Systems_PlayerRegistry.CAPACITY];
        private readonly int[] _samples = new int[Systems_PlayerRegistry.CAPACITY];

        public Systems_MatchupConfidenceLedger()
        {
            Reset();
        }

        public void Reset()
        {
            for (int slot = 0; slot < _confidence.Length; slot++)
            {
                _confidence[slot] = 0.5f;
                _samples[slot] = 0;
            }
        }

        public void RecordOutcome(int slot, bool wonRep)
        {
            if (slot < 0 || slot >= _confidence.Length)
            {
                return;
            }

            float target = wonRep ? 1f : 0f;
            _confidence[slot] = Mathf.Lerp(_confidence[slot], target, EMA_ALPHA);
            _samples[slot]++;
        }

        public float ConfidenceOf(int slot)
        {
            if (slot < 0 || slot >= _confidence.Length)
            {
                return 0.5f;
            }

            return _confidence[slot];
        }

        public int FindHottestSlot(int startSlot, int endSlotExclusive, out float bestConfidence)
        {
            bestConfidence = -1f;
            int bestSlot = -1;

            int min = Mathf.Max(0, startSlot);
            int max = Mathf.Min(_confidence.Length, endSlotExclusive);

            for (int slot = min; slot < max; slot++)
            {
                if (_samples[slot] > 0 && _confidence[slot] > bestConfidence)
                {
                    bestConfidence = _confidence[slot];
                    bestSlot = slot;
                }
            }

            return bestSlot;
        }
    }
}
