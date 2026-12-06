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

        public SynchronizedRate(bool cycleWeighted)
        {
            this.cycleWeighted = cycleWeighted;
            weighted = 0f;
            weights = 0f;
            plain = 0f;
            members = 0;
        }

        public void Add(float rate, float weight)
        {
            if (cycleWeighted)
            {
                if (rate == 0f)
                    return;
                weighted += weight / rate;
                plain += 1f / rate;
            }
            else
            {
                weighted += weight * rate;
                plain += rate;
            }
            weights += weight;
            members++;
        }

        public float Value()
        {
            if (cycleWeighted)
            {
                if (weights > 0f && weighted != 0f)
                    return Scalar.Finite(weights / weighted);
                return members > 0 && plain != 0f ? Scalar.Finite(members / plain) : 0f;
            }
            return Scalar.Finite(weights > 0f ? weighted / weights : members > 0 ? plain / members : 0f);
        }
    }
}
