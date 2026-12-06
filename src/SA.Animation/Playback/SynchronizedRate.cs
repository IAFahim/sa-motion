using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SynchronizedRate
    {
        readonly bool cycleWeighted;
        float weighted;
        float weights;
        Direction forward;
        Direction reverse;

        [StructLayout(LayoutKind.Sequential)]
        struct Direction
        {
            public float Weight;
            float weightedCycles;
            float cycles;
            int members;

            public void Add(float rate, float weight)
            {
                Weight += weight;
                weightedCycles += weight / rate;
                cycles += 1f / rate;
                members++;
            }

            public float Value() => weightedCycles != 0f ? Weight / weightedCycles
                : members > 0 && cycles != 0f ? members / cycles : 0f;
        }

        public SynchronizedRate(bool cycleWeighted)
        {
            this = default;
            this.cycleWeighted = cycleWeighted;
        }

        public void Add(float rate, float weight)
        {
            if (!(weight > 0f))
                return;
            if (!cycleWeighted)
            {
                weighted += weight * rate;
                weights += weight;
            }
            else if (rate > 0f)
                forward.Add(rate, weight);
            else if (rate < 0f)
                reverse.Add(rate, weight);
        }

        public float Value()
        {
            if (!cycleWeighted)
                return Scalar.Finite(weights > 0f ? weighted / weights : 0f);
            if (reverse.Weight == 0f)
                return Scalar.Finite(forward.Value());
            if (forward.Weight == 0f)
                return Scalar.Finite(reverse.Value());
            return Scalar.Finite((forward.Weight * forward.Value() + reverse.Weight * reverse.Value()) / (forward.Weight + reverse.Weight));
        }
    }
}
