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
        float plain;
        int members;
        float weightedCycles;
        float movingWeights;
        float cycles;
        int movingMembers;
        bool forward;
        bool reverse;

        public SynchronizedRate(bool cycleWeighted)
        {
            this = default;
            this.cycleWeighted = cycleWeighted;
        }

        public void Add(float rate, float weight)
        {
            weighted += weight * rate;
            weights += weight;
            plain += rate;
            members++;
            if (!cycleWeighted || rate == 0f)
                return;
            forward |= rate > 0f;
            reverse |= rate < 0f;
            weightedCycles += weight / rate;
            movingWeights += weight;
            cycles += 1f / rate;
            movingMembers++;
        }

        public float Value()
        {
            if (cycleWeighted && !(forward && reverse))
            {
                if (movingWeights > 0f && weightedCycles != 0f)
                    return Scalar.Finite(movingWeights / weightedCycles);
                return movingMembers > 0 && cycles != 0f ? Scalar.Finite(movingMembers / cycles) : 0f;
            }
            return Scalar.Finite(weights > 0f ? weighted / weights : members > 0 ? plain / members : 0f);
        }
    }
}
