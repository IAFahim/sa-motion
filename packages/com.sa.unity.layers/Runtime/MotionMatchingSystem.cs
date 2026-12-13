using System;
using SA.Animation;
using SA.Motion.Numerics;
using Unity.Burst;
using Unity.Collections;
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
        ComponentLookup<Rig> rigLookup;
        BufferLookup<MaskAsset> maskLookup;
        ComponentLookup<MotionQueryBudget> budgetLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            rigLookup = state.GetComponentLookup<Rig>(true);
            maskLookup = state.GetBufferLookup<MaskAsset>(true);
            budgetLookup = state.GetComponentLookup<MotionQueryBudget>(false);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            rigLookup.Update(ref state);
            maskLookup.Update(ref state);
            budgetLookup.Update(ref state);
            var dt = math.clamp(SystemAPI.Time.DeltaTime, 0f, 0.1f);
            state.Dependency = new MotionMatchJob
            {
                DeltaTime = dt,
                RigLookup = rigLookup,
                MaskLookup = maskLookup,
                BudgetLookup = budgetLookup
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        unsafe partial struct MotionMatchJob : IJobEntity
        {
            public float DeltaTime;
            [ReadOnly] public ComponentLookup<Rig> RigLookup;
            [ReadOnly] public BufferLookup<MaskAsset> MaskLookup;
            [NativeDisableParallelForRestriction] public ComponentLookup<MotionQueryBudget> BudgetLookup;

            void Execute(
                Entity entity,
                ref MotionBlackboard board,
                in MotionDatabaseRef db,
                in DynamicBuffer<ClipAsset> clips,
                in DynamicBuffer<ClipState> states,
                ref DynamicBuffer<LayerCommand> commands)
            {
                if (!db.Value.IsCreated || clips.Length == 0)
                    return;

                ref var blob = ref db.Value.Value;
                var hasV2 = blob.StandardizedFeatures.Length > 0 && blob.BvhNodes.Length > 0 && blob.FrameMeta.Length > 0;
                var hasV1 = blob.Features.Length > 0;
                if (!hasV2 && !hasV1)
                    return;

                var actualTime = board.ActiveClipTime;
                var clipSpan = clips.AsNativeArray().AsReadOnlySpan();
                if (board.ActiveClipIndex >= 0 && board.ActiveClipIndex < clipSpan.Length && clipSpan[board.ActiveClipIndex].Value.IsCreated)
                {
                    var activeClipId = Names.ClipAt(clipSpan, board.ActiveClipIndex);
                    var playingIdx = Playback.Find(states, (byte)AnimationLayerSlot.Locomotion, activeClipId);
                    if (playingIdx >= 0)
                    {
                        var activeDuration = math.max(0f, clipSpan[board.ActiveClipIndex].Value.Value.Duration);
                        var activePhase = Sampling.Shape(states[playingIdx].Phase, states[playingIdx].Wrap);
                        actualTime = activePhase * activeDuration;
                    }
                }

                if (board.PauseMotionMatching != 0)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var reqTags = board.RequiredTags | board.TimelineRequiredTags;
                var forbTags = board.ForbiddenTags | board.TimelineForbiddenTags;
                var hasBudget = BudgetLookup.HasComponent(entity);
                var budget = hasBudget ? BudgetLookup[entity] : default;

                board.SearchTimer -= DeltaTime;
                if (hasBudget)
                {
                    budget.FrameCounter++;
                    var groupCount = budget.BudgetGroupCount > 0 ? budget.BudgetGroupCount : (byte)1;
                    var groupMatch = (budget.FrameCounter % groupCount) == (budget.BudgetGroupIndex % groupCount);
                    var speedDelta = math.abs(board.DesiredSpeed - budget.LastSearchDesiredSpeed);
                    var turnDelta = math.abs(TrajectoryMath.ShortestAngleDelta(budget.LastSearchDesiredFacing, board.DesiredFacingRadians));
                    var urgent = board.ActiveClipIndex < 0
                        || (budget.ForceSearchSpeedDelta > 0f && speedDelta >= budget.ForceSearchSpeedDelta)
                        || (budget.ForceSearchTurnRadians > 0f && turnDelta >= budget.ForceSearchTurnRadians)
                        || reqTags != budget.LastSearchRequiredTags
                        || forbTags != budget.LastSearchForbiddenTags;

                    if (!urgent && (board.SearchTimer > 0f || !groupMatch))
                    {
                        BudgetLookup[entity] = budget;
                        board.ActiveClipTime = actualTime;
                        return;
                    }
                }
                else if (board.SearchTimer > 0f && board.ActiveClipIndex >= 0)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var interval = hasBudget && budget.QueryIntervalSeconds > 0f
                    ? budget.QueryIntervalSeconds
                    : (db.QueryIntervalSeconds > 0f ? db.QueryIntervalSeconds : 0.08f);
                board.SearchTimer = interval;

                var localVel = TrajectoryMath.WorldToLocalPlanar(
                    new Float2(board.PlanarVelocity.x, board.PlanarVelocity.y),
                    board.FacingRadians);

                if (hasV2)
                {
                    ExecuteV2(
                        entity,
                        ref board,
                        in db,
                        ref blob,
                        clipSpan,
                        states,
                        ref commands,
                        localVel,
                        reqTags,
                        forbTags,
                        actualTime,
                        hasBudget,
                        ref budget);
                    if (hasBudget)
                        BudgetLookup[entity] = budget;
                    return;
                }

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

                var span = new ReadOnlySpan<MotionFeatureDescriptor>(UnsafeUtility.AddressOf(ref blob.Features[0]), blob.Features.Length);
                var result = MotionMatch.Search(
                    query,
                    span,
                    weights,
                    reqTags,
                    forbTags,
                    board.ActiveClipIndex,
                    actualTime);

                if (hasBudget)
                {
                    RecordBudget(ref budget, board, reqTags, forbTags, result.Found != 0 ? result.CandidateIndex : -1);
                    BudgetLookup[entity] = budget;
                }

                if (result.Found == 0)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }

                ApplySelection(ref board, clipSpan, ref commands, result.ClipIndex, result.ClipTimeSeconds, result.NormalizedPhase, 0, actualTime);
            }

            void ExecuteV2(
                Entity entity,
                ref MotionBlackboard board,
                in MotionDatabaseRef db,
                ref MotionDatabaseBlob blob,
                ReadOnlySpan<ClipAsset> clipSpan,
                in DynamicBuffer<ClipState> states,
                ref DynamicBuffer<LayerCommand> commands,
                in Float2 localVel,
                uint reqTags,
                uint forbTags,
                float actualTime,
                bool hasBudget,
                ref MotionQueryBudget budget)
            {
                var leftFootPos = Float3.Zero;
                var leftFootVel = Float3.Zero;
                var rightFootPos = Float3.Zero;
                var rightFootVel = Float3.Zero;
                var hipVel = Float3.Zero;
                var chestDir = new Float3(0f, 0f, 1f);

                if (RigLookup.TryGetComponent(entity, out var rigComp) && rigComp.Value.IsCreated)
                {
                    ref var rig = ref rigComp.Value.Value;
                    var bones = blob.RigBones;
                    MaskLookup.TryGetBuffer(entity, out var masks);
                    var maskSpan = masks.IsCreated ? masks.AsNativeArray().AsReadOnlySpan() : default;
                    MotionPoseSampler.SampleLivePoseFeatures(
                        ref rig,
                        clipSpan,
                        maskSpan,
                        states.AsNativeArray().AsReadOnlySpan(),
                        bones,
                        1f / 30f,
                        out leftFootPos,
                        out leftFootVel,
                        out rightFootPos,
                        out rightFootVel,
                        out hipVel,
                        out chestDir);
                }

                if (hipVel.X * hipVel.X + hipVel.Z * hipVel.Z < 1e-5f)
                {
                    hipVel.X = localVel.X;
                    hipVel.Z = localVel.Y;
                }

                var query = new MotionFeature32
                {
                    TrajPosNear = new Float2(board.HorizonNear.LocalPosition.X, board.HorizonNear.LocalPosition.Z),
                    TrajPosMid = new Float2(board.HorizonMid.LocalPosition.X, board.HorizonMid.LocalPosition.Z),
                    TrajPosFar = new Float2(board.HorizonFar.LocalPosition.X, board.HorizonFar.LocalPosition.Z),
                    TrajDirNear = TrajectoryMath.PlanarDirection(board.HorizonNear.RelativeFacingRadians),
                    TrajDirMid = TrajectoryMath.PlanarDirection(board.HorizonMid.RelativeFacingRadians),
                    TrajDirFar = TrajectoryMath.PlanarDirection(board.HorizonFar.RelativeFacingRadians),
                    PlanarVelocity = localVel,
                    LeftFootPos = leftFootPos,
                    LeftFootVel = leftFootVel,
                    RightFootPos = rightFootPos,
                    RightFootVel = rightFootVel,
                    HipVelocity = hipVel,
                    ChestDirection = chestDir
                };

                var w = db.DatabaseWeights.TrajectoryPosition > 0f || db.DatabaseWeights.FootPosition > 0f || db.DatabaseWeights.PlanarVelocity > 0f
                    ? db.DatabaseWeights
                    : (blob.DefaultWeights.TrajectoryPosition > 0f || blob.DefaultWeights.FootPosition > 0f
                        ? blob.DefaultWeights
                        : MotionDatabaseWeights.Default);

                var stdSpan = new ReadOnlySpan<MotionFeature32>(UnsafeUtility.AddressOf(ref blob.StandardizedFeatures[0]), blob.StandardizedFeatures.Length);
                var metaSpan = new ReadOnlySpan<MotionFrameMeta>(UnsafeUtility.AddressOf(ref blob.FrameMeta[0]), blob.FrameMeta.Length);
                var bvhSpan = new ReadOnlySpan<MotionBvhNode>(UnsafeUtility.AddressOf(ref blob.BvhNodes[0]), blob.BvhNodes.Length);

                var result = MotionDatabaseCore.SearchBvh(
                    query,
                    stdSpan,
                    metaSpan,
                    bvhSpan,
                    blob.Mean,
                    blob.InvStd,
                    w,
                    reqTags,
                    forbTags,
                    board.ActiveClipIndex,
                    actualTime,
                    hasBudget ? budget.LastCandidateIndex : -1,
                    board.ActiveMirrored);

                if (hasBudget)
                    RecordBudget(ref budget, board, reqTags, forbTags, result.Found != 0 ? result.CandidateIndex : -1);

                if (result.Found == 0)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }

                board.LeftContactWeight = (result.Flags & MotionFrameFlags.LeftFootPlanted) != 0 ? 1f : 0f;
                board.RightContactWeight = (result.Flags & MotionFrameFlags.RightFootPlanted) != 0 ? 1f : 0f;
                var winMirror = (byte)((result.Flags & MotionFrameFlags.Mirrored) != 0 ? 1 : 0);

                ApplySelection(ref board, clipSpan, ref commands, result.ClipIndex, result.ClipTimeSeconds, result.NormalizedPhase, winMirror, actualTime);
            }

            static void RecordBudget(ref MotionQueryBudget budget, in MotionBlackboard board, uint reqTags, uint forbTags, int candidateIdx)
            {
                budget.LastSearchDesiredSpeed = board.DesiredSpeed;
                budget.LastSearchDesiredFacing = board.DesiredFacingRadians;
                budget.LastSearchRequiredTags = reqTags;
                budget.LastSearchForbiddenTags = forbTags;
                budget.LastCandidateIndex = candidateIdx;
            }

            static void ApplySelection(
                ref MotionBlackboard board,
                ReadOnlySpan<ClipAsset> clipSpan,
                ref DynamicBuffer<LayerCommand> commands,
                int clipIndex,
                float clipTimeSeconds,
                float normalizedPhase,
                byte mirrored,
                float actualTime)
            {
                if ((uint)clipIndex >= (uint)clipSpan.Length)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }
                var clip = Names.ClipAt(clipSpan, clipIndex);
                if (clip.IsNone || !clipSpan[clipIndex].Value.IsCreated)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var jumpNeeded = board.ActiveClipIndex != clipIndex
                    || board.ActiveMirrored != mirrored
                    || math.abs(clipTimeSeconds - actualTime) > 0.25f;
                if (!jumpNeeded)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var winDuration = math.max(0f, clipSpan[clipIndex].Value.Value.Duration);
                var targetPhase = normalizedPhase > 0f || winDuration <= 1e-5f
                    ? FootPhase.WrapPhase(normalizedPhase)
                    : FootPhase.WrapPhase(clipTimeSeconds / winDuration);

                board.ActiveClipIndex = clipIndex;
                board.ActiveClipTime = clipTimeSeconds;
                board.ActiveMirrored = mirrored;
                var token = ++board.CommandSequence;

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
                    TargetPhase = targetPhase,
                    SeekPhase = 1,
                    CommandToken = token,
                    AppliedToken = 0,
                    Synced = 0,
                    Mirror = mirrored,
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
