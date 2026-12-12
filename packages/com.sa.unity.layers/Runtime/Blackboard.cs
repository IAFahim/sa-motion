using System;
using SA.Animation;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.Layers
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(AnimationSystemGroup))]
    public partial class LayersSystemGroup : ComponentSystemGroup
    {
    }

    [Flags]
    public enum MotionTagFlags : uint
    {
        None = 0u,
        Grounded = 1u << 0,
        Crouched = 1u << 1,
        Aiming = 1u << 2,
        Cover = 1u << 3,
        Sprinting = 1u << 4,
        Injured = 1u << 5,
        Armed = 1u << 6,
        InWater = 1u << 7,
        Vehicle = 1u << 8,
        Airborne = 1u << 9,
        Custom0 = 1u << 10
    }

    public struct MotionDatabaseBlob
    {
        public BlobArray<MotionFeatureDescriptor> Features;
    }

    public struct MotionDatabaseRef : IComponentData
    {
        public BlobAssetReference<MotionDatabaseBlob> Value;
        public MotionFeatureWeights Weights;
        public float QueryIntervalSeconds;
    }

    public struct MotionBlackboard : IComponentData
    {
        public float2 MoveInput;
        public float DesiredSpeed;
        public float DesiredFacingRadians;
        public float HalfLifeSeconds;
        public uint RequiredTags;
        public uint ForbiddenTags;
        public float HitReactionWeight;
        public float TimelineHitReactionWeight;
        public float FullBodyActionWeight;
        public byte RagdollOverride;

        public float2 PlanarVelocity;
        public float2 VelocityRate;
        public float FacingRadians;
        public float FacingRate;
        public float TurnAngleRadians;

        public TrajectoryPoint HorizonNear;
        public TrajectoryPoint HorizonMid;
        public TrajectoryPoint HorizonFar;

        public float CyclePhase;
        public float LeftContactWeight;
        public float RightContactWeight;
        public StanceFoot Stance;
        public ProportionScale Proportions;

        public int ActiveClipIndex;
        public float ActiveClipTime;
        public float SearchTimer;
        public uint TransitionKey;
        public uint CommandSequence;

        public static MotionBlackboard Default => new MotionBlackboard
        {
            HalfLifeSeconds = 0.16f,
            Proportions = ProportionScale.Identity,
            Stance = StanceFoot.Both,
            ActiveClipIndex = -1
        };
    }

    [InternalBufferCapacity(8)]
    public struct LayerCommand : IBufferElementData
    {
        public AnimationLayerSlot Slot;
        public ClipId Clip;
        public LayerMaskMode MaskMode;
        public global::SA.ClipMode Mode;
        public global::SA.Wrap Wrap;
        public float Weight;
        public float BlendSeconds;
        public float Speed;
        public float TargetPhase;
        public byte SeekPhase;
        public uint CommandToken;
        public uint AppliedToken;
        public byte Synced;
        public byte Mirror;
        public byte Active;
        public byte Clear;
    }

    public struct MotionWarpTarget : IComponentData, IEnableableComponent
    {
        public float3 TargetPosition;
        public quaternion TargetRotation;
        public byte WatchLayer;
        public ClipId WatchClip;
        public float StartPhase;
        public float EndPhase;
        public float MaxTranslationPerStep;
        public byte WarpTranslation;
        public byte WarpRotation;
        public byte PreserveVerticalOffset;
        public float PreviousPhase;
        public float PreviousStepAdvance;
        public uint LastTimelineClipPlayed;
        public uint LastLayeredSlotPlayed;
        public uint LastScrubAppliedVersion;
        public byte Initialized;
    }
}
