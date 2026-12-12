using System;
using SA.Animation;
using SA.Motion.Numerics;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(TrajectorySystem))]
    public partial struct MotionMatchingSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var dt = math.clamp(SystemAPI.Time.DeltaTime, 0f, 0.1f);
            state.Dependency = new MotionMatchJob { DeltaTime = dt }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        unsafe partial struct MotionMatchJob : IJobEntity
        {
            public float DeltaTime;

            void Execute(ref MotionBlackboard board, in MotionDatabaseRef db, in DynamicBuffer<ClipAsset> clips, ref DynamicBuffer<LayerCommand> commands)
            {
                if (!db.Value.IsCreated || db.Value.Value.Features.Length == 0 || clips.Length == 0)
                    return;

                board.SearchTimer -= DeltaTime;
                if (board.SearchTimer > 0f && board.ActiveClipIndex >= 0)
                    return;

                var interval = db.QueryIntervalSeconds > 0f ? db.QueryIntervalSeconds : 0.08f;
                board.SearchTimer = interval;

                var localVel = TrajectoryMath.WorldToLocalPlanar(
                    new Float2(board.PlanarVelocity.x, board.PlanarVelocity.y),
                    board.FacingRadians);

                var query = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(board.HorizonNear.LocalPosition.X, board.HorizonNear.LocalPosition.Z),
                    TrajPosMid = new Float2(board.HorizonMid.LocalPosition.X, board.HorizonMid.LocalPosition.Z),
                    TrajPosFar = new Float2(board.HorizonFar.LocalPosition.X, board.HorizonFar.LocalPosition.Z),
                    TrajDirFar = TrajectoryMath.PlanarDirection(board.HorizonFar.RelativeFacingRadians),
                    PlanarVelocity = localVel
                };

                var weights = db.Weights.TrajectoryPosition > 0f || db.Weights.Velocity > 0f
                    ? db.Weights
                    : MotionFeatureWeights.Default;

                ref var blob = ref db.Value.Value;
                var span = new ReadOnlySpan<MotionFeatureDescriptor>(UnsafeUtility.AddressOf(ref blob.Features[0]), blob.Features.Length);
                var result = MotionMatch.Search(
                    query,
                    span,
                    weights,
                    board.RequiredTags,
                    board.ForbiddenTags,
                    board.ActiveClipIndex,
                    board.ActiveClipTime);

                if (result.Found == 0)
                    return;

                var clip = Names.ClipAt(clips.AsNativeArray().AsReadOnlySpan(), result.ClipIndex);
                if (clip.IsNone)
                    return;

                var switchNeeded = board.ActiveClipIndex != result.ClipIndex || math.abs(result.ClipTimeSeconds - board.ActiveClipTime) > 0.25f;
                if (!switchNeeded)
                    return;

                board.ActiveClipIndex = result.ClipIndex;
                board.ActiveClipTime = result.ClipTimeSeconds;

                var speedRatio = ProportionWarp.SafeRatio(1f, board.Proportions.LegRatio);
                var entry = new LayerCommand
                {
                    Slot = AnimationLayerSlot.Locomotion,
                    Clip = clip,
                    MaskMode = LayerMaskMode.FullBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Loop,
                    Weight = 1f,
                    BlendSeconds = 0.16f,
                    Speed = speedRatio > 0f ? speedRatio : 1f,
                    Synced = 1,
                    Mirror = 0,
                    Active = 1,
                    Clear = 0
                };

                Upsert(ref commands, entry);
            }

            static void Upsert(ref DynamicBuffer<LayerCommand> commands, in LayerCommand entry)
            {
                for (var i = 0; i < commands.Length; i++)
                {
                    if (commands[i].Slot == entry.Slot)
                    {
                        commands[i] = entry;
                        return;
                    }
                }
                commands.Add(entry);
            }
        }
    }
}
