using Tl;
using Unity.Mathematics;

namespace SA.Tl
{
    [TlClip("SA/Look At Weight")]
    public struct TimelineLookAtClip
    {
        public float3 TargetLocalOffset;
        public float Weight;
        public float MaxRadians;
        public TlCurve BlendCurve;
        public bool UseBlendCurve;
    }

    public struct LookAtSample
    {
        public float3 TargetLocalOffset;
        public float Weight;
        public float WeightSum;
        public float MaxRadians;
    }

    public struct TimelineLookAtTrack : ITlTrack<TimelineLookAtClip>
    {
        [Feeds(typeof(TimelineLookAtKind))]
        public static LookAtSample Evaluate(in TlFrame<TimelineLookAtClip> frame) => SampleOf(frame.Clip, frame.Progress);

        public static LookAtSample SampleOf(in TimelineLookAtClip clip, float progress)
        {
            var curve = clip.UseBlendCurve ? math.saturate(clip.BlendCurve.Evaluate(progress)) : 1f;
            var w = math.saturate(clip.Weight) * curve;
            return new LookAtSample
            {
                TargetLocalOffset = clip.TargetLocalOffset * w,
                Weight = w,
                WeightSum = w,
                MaxRadians = clip.MaxRadians > 0f ? clip.MaxRadians : math.PI * 0.5f
            };
        }
    }

    [TlKind]
    public struct TimelineLookAtKind
    {
        public static void Combine(ref LookAtSample total, in LookAtSample next)
        {
            total.TargetLocalOffset += next.TargetLocalOffset;
            total.WeightSum += next.WeightSum;
            total.Weight = math.max(total.Weight, next.Weight);
            if (next.MaxRadians > 0f)
                total.MaxRadians = total.MaxRadians > 0f ? math.min(total.MaxRadians, next.MaxRadians) : next.MaxRadians;
        }

        public static void Apply(in LookAtSample value, ref TimelineLookAtState state)
        {
            state.Weight = math.saturate(value.Weight);
            state.TargetOffset = value.WeightSum > 1e-4f ? value.TargetLocalOffset / value.WeightSum : value.TargetLocalOffset;
            state.MaxRadians = value.MaxRadians > 0f ? value.MaxRadians : math.PI * 0.5f;
            state.Active = value.Weight > 1e-4f;
            state.Version++;
        }

        public static void Idle(ref TimelineLookAtState state)
        {
            if (!state.Active && state.Weight == 0f)
                return;
            state.Weight = 0f;
            state.Active = false;
            state.Version++;
        }
    }

    [TlState]
    public partial struct TimelineLookAtState
    {
        public float3 TargetOffset;
        public float Weight;
        public float MaxRadians;
        public bool Active;
        public uint Version;
        public uint ConsumedVersion;

        public bool TryConsume()
        {
            if (ConsumedVersion == Version)
                return false;
            ConsumedVersion = Version;
            return true;
        }
    }

    [TlClip("SA/Reaction Drive")]
    public struct TimelineReactionClip
    {
        public float PhysicsWeight;
        public float HitImpulseWeight;
        public bool TriggerRagdoll;
        public TlCurve Envelope;
        public bool UseEnvelope;
    }

    public struct ReactionSample
    {
        public float PhysicsWeight;
        public float HitImpulseWeight;
        public bool TriggerRagdoll;
    }

    public struct TimelineReactionTrack : ITlTrack<TimelineReactionClip>
    {
        [Feeds(typeof(TimelineReactionKind))]
        public static ReactionSample Evaluate(in TlFrame<TimelineReactionClip> frame) => SampleOf(frame.Clip, frame.Progress);

        public static ReactionSample SampleOf(in TimelineReactionClip clip, float progress)
        {
            var env = clip.UseEnvelope ? math.saturate(clip.Envelope.Evaluate(progress)) : 1f;
            return new ReactionSample
            {
                PhysicsWeight = math.saturate(clip.PhysicsWeight) * env,
                HitImpulseWeight = math.saturate(clip.HitImpulseWeight) * env,
                TriggerRagdoll = clip.TriggerRagdoll && env > 0.01f
            };
        }
    }

    [TlKind]
    public struct TimelineReactionKind
    {
        public static void Combine(ref ReactionSample total, in ReactionSample next)
        {
            total.PhysicsWeight = math.max(total.PhysicsWeight, next.PhysicsWeight);
            total.HitImpulseWeight = math.max(total.HitImpulseWeight, next.HitImpulseWeight);
            total.TriggerRagdoll |= next.TriggerRagdoll;
        }

        public static void Apply(in ReactionSample value, ref TimelineReactionState state)
        {
            state.PhysicsWeight = math.saturate(value.PhysicsWeight);
            state.HitImpulseWeight = math.saturate(value.HitImpulseWeight);
            state.TriggerRagdoll = value.TriggerRagdoll;
            state.Active = value.TriggerRagdoll || value.PhysicsWeight > 1e-4f || value.HitImpulseWeight > 1e-4f;
            state.Version++;
        }

        public static void Idle(ref TimelineReactionState state)
        {
            if (!state.Active && state.PhysicsWeight == 0f && state.HitImpulseWeight == 0f && !state.TriggerRagdoll)
                return;
            state.PhysicsWeight = 0f;
            state.HitImpulseWeight = 0f;
            state.TriggerRagdoll = false;
            state.Active = false;
            state.Version++;
        }
    }

    [TlState]
    public partial struct TimelineReactionState
    {
        public float PhysicsWeight;
        public float HitImpulseWeight;
        public bool TriggerRagdoll;
        public bool Active;
        public uint Version;
        public uint ConsumedVersion;
        public bool OwnsRagdollStrength;
        public float BaseRagdollStrength;
        public float LastAppliedRagdollStrength;

        public bool TryConsume()
        {
            if (ConsumedVersion == Version)
                return false;
            ConsumedVersion = Version;
            return true;
        }

        public float ApplyRagdollPhysicsWeight(float currentStrength, float maxStrength, float physicsWeight)
        {
            if (!OwnsRagdollStrength)
            {
                BaseRagdollStrength = math.max(0f, currentStrength);
                OwnsRagdollStrength = true;
            }
            else if (currentStrength <= 0f && LastAppliedRagdollStrength > 0f)
            {
                BaseRagdollStrength = 0f;
            }
            else
            {
                var delta = currentStrength - LastAppliedRagdollStrength;
                var nextBase = math.max(0f, BaseRagdollStrength + delta);
                if (maxStrength > 0f)
                    nextBase = math.min(maxStrength, nextBase);
                BaseRagdollStrength = nextBase;
            }
            var applied = BaseRagdollStrength * (1f - math.saturate(physicsWeight));
            LastAppliedRagdollStrength = applied;
            return applied;
        }

        public bool TryReleaseRagdollStrength(float currentStrength, float maxStrength, out float restoredStrength)
        {
            if (!OwnsRagdollStrength)
            {
                restoredStrength = currentStrength;
                return false;
            }
            if (currentStrength <= 0f && LastAppliedRagdollStrength > 0f)
            {
                restoredStrength = 0f;
            }
            else
            {
                var delta = currentStrength - LastAppliedRagdollStrength;
                var nextBase = math.max(0f, BaseRagdollStrength + delta);
                if (maxStrength > 0f)
                    nextBase = math.min(maxStrength, nextBase);
                restoredStrength = nextBase;
            }
            BaseRagdollStrength = 0f;
            LastAppliedRagdollStrength = 0f;
            OwnsRagdollStrength = false;
            return true;
        }

        public void ClearRagdollStrengthOwnership()
        {
            OwnsRagdollStrength = false;
            BaseRagdollStrength = 0f;
            LastAppliedRagdollStrength = 0f;
        }
    }

    [TlClip("SA/Event Marker")]
    public struct TimelineActionMarkerClip
    {
        public uint EventId;
        public uint TagMask;
        public float ScalarValue;
    }

    public struct TimelineActionEvent
    {
        public uint EventId;
        public uint TagMask;
        public float ScalarValue;
        public bool Valid;
    }

    [TlKind(Accepts = KindEntries.Pulses, Mode = KindMode.Each)]
    public struct TimelineActionMarkerKind
    {
        public static void Apply(in TimelineActionEvent value, ref TimelineActionMarkerState state)
        {
            if (!value.Valid)
                return;
            state.LastEventId = value.EventId;
            state.LastTagMask = value.TagMask;
            state.LastScalar = value.ScalarValue;
            state.FiredCount++;
        }
    }

    [TlState]
    public partial struct TimelineActionMarkerState
    {
        public uint LastEventId;
        public uint LastTagMask;
        public float LastScalar;
        public uint FiredCount;
        public uint ConsumedCount;

        public bool TryConsume()
        {
            if (ConsumedCount == FiredCount)
                return false;
            ConsumedCount = FiredCount;
            return true;
        }
    }

    public struct TimelineActionMarkerTrack : ITlTrack<TimelineActionMarkerClip>
    {
        [Pulse(typeof(TimelineActionMarkerKind), On = ClipEvent.Start)]
        public static TimelineActionEvent EmitState(in TlFrame<TimelineActionMarkerClip> frame) =>
            new TimelineActionEvent
            {
                EventId = frame.Clip.EventId,
                TagMask = frame.Clip.TagMask,
                ScalarValue = frame.Clip.ScalarValue,
                Valid = frame.Direction > 0
            };

        public static void OnClipStart(in TlFrame<TimelineActionMarkerClip> frame, ref Events<TimelineActionEvent> events)
        {
            if (frame.Direction > 0)
            {
                events.Raise(new TimelineActionEvent
                {
                    EventId = frame.Clip.EventId,
                    TagMask = frame.Clip.TagMask,
                    ScalarValue = frame.Clip.ScalarValue
                });
            }
        }
    }
}
