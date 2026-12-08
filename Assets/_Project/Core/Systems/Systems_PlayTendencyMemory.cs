using PoFootball.Models;

namespace PoFootball.Systems
{
    /// <summary>
    /// Fixed 16-entry zero-allocation ring-buffer play tendency memory (#13).
    /// Tracks recent calls and yardage per possession so the defense and utility play
    /// caller adapt in-game against spammy tendencies (anti-spam counter).
    /// Equivalent to UE 5.8 TStaticArray&lt;FPlayMemoryEntry, 16&gt; &amp; .NET 10 IndexedDB ring.
    /// </summary>
    public sealed class Systems_PlayTendencyMemory
    {
        public const int CAPACITY = 16;

        private readonly Systems_PlayCall[] _calls = new Systems_PlayCall[CAPACITY];
        private readonly float[] _yards = new float[CAPACITY];
        private readonly bool[] _succeeded = new bool[CAPACITY];

        private int _head;
        private int _count;

        public int Count => _count;

        public void Clear()
        {
            _head = 0;
            _count = 0;
        }

        public void Record(Systems_PlayCall call, float yardsGained, bool succeeded)
        {
            int slot = (_head + _count) % CAPACITY;
            if (_count == CAPACITY)
            {
                _head = (_head + 1) % CAPACITY;
            }
            else
            {
                _count++;
            }

            _calls[slot] = call;
            _yards[slot] = yardsGained;
            _succeeded[slot] = succeeded;
        }

        public float RecentRunRate(int window = 8)
        {
            if (_count == 0)
            {
                return 0.5f;
            }

            int check = window < _count ? window : _count;
            int runs = 0;

            for (int offset = 0; offset < check; offset++)
            {
                int slot = (_head + _count - 1 - offset) % CAPACITY;
                if (IsRun(_calls[slot]))
                {
                    runs++;
                }
            }

            return runs / (float)check;
        }

        public int ConsecutiveRuns()
        {
            int streak = 0;
            for (int offset = 0; offset < _count; offset++)
            {
                int slot = (_head + _count - 1 - offset) % CAPACITY;
                if (!IsRun(_calls[slot]))
                {
                    break;
                }

                streak++;
            }

            return streak;
        }

        public float RecentRunYardsAverage(int window = 6)
        {
            int check = window < _count ? window : _count;
            int runs = 0;
            float sum = 0f;

            for (int offset = 0; offset < check; offset++)
            {
                int slot = (_head + _count - 1 - offset) % CAPACITY;
                if (IsRun(_calls[slot]))
                {
                    sum += _yards[slot];
                    runs++;
                }
            }

            return runs == 0 ? 0f : sum / runs;
        }

        private static bool IsRun(Systems_PlayCall call)
        {
            return call == Systems_PlayCall.KeepQuarterback
                || call == Systems_PlayCall.HandoffFullback
                || call == Systems_PlayCall.HandoffHalfback;
        }
    }
}
