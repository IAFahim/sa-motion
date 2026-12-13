using SA.IK;
using SA.Reactions;
using SA.Tl;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(TrajectorySystem))]
    [UpdateBefore(typeof(MotionMatchingSystem))]
    public partial struct PostAnimBridgeSystem : ISystem
    {
        ComponentLookup<Ragdoll> ragdollLookup;
        ComponentLookup<MotionBlackboard> boardLookup;
        ComponentLookup<LocalTransform> transformLookup;
        BufferLookup<RagdollHit> hitLookup;
        ComponentLookup<MotionWarpTarget> warpLookup;
        BufferLookup<ClipState> clipStateLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            ragdollLookup = state.GetComponentLookup<Ragdoll>(false);
            boardLookup = state.GetComponentLookup<MotionBlackboard>(false);
            transformLookup = state.GetComponentLookup<LocalTransform>(true);
            hitLookup = state.GetBufferLookup<RagdollHit>(false);
            warpLookup = state.GetComponentLookup<MotionWarpTarget>(false);
            clipStateLookup = state.GetBufferLookup<ClipState>(true);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ragdollLookup.Update(ref state);
            boardLookup.Update(ref state);
            transformLookup.Update(ref state);
            hitLookup.Update(ref state);
            warpLookup.Update(ref state);
            clipStateLookup.Update(ref state);

            foreach (var (lookState, transform, constraints) in SystemAPI.Query<RefRW<TimelineLookAtState>, RefRO<LocalTransform>, DynamicBuffer<LookAtConstraint>>())
            {
                ref var ls = ref lookState.ValueRW;
                if (!ls.TryConsume())
                    continue;
                var constraintBuffer = constraints;
                if (constraintBuffer.Length == 0)
                    continue;
                var constraint = constraintBuffer[0];
                constraint.Position = transform.ValueRO.TransformPoint(ls.TargetOffset);
                constraint.Weight = ls.Active ? math.saturate(ls.Weight) : 0f;
                if (ls.MaxRadians > 0f)
                    constraint.MaxRadians = ls.MaxRadians;
                constraintBuffer[0] = constraint;
            }

            foreach (var (reactState, entity) in SystemAPI.Query<RefRW<TimelineReactionState>>().WithEntityAccess())
            {
                ref var rs = ref reactState.ValueRW;
                if (!rs.TryConsume())
                    continue;
                if (!rs.Active)
                {
                    if (boardLookup.HasComponent(entity))
                    {
                        var b = boardLookup[entity];
                        b.TimelineHitReactionWeight = 0f;
                        boardLookup[entity] = b;
                    }
                    ReleaseOwnedRagdollStrength(ref rs, entity, ref ragdollLookup);
                    continue;
                }

                if (rs.TriggerRagdoll && ragdollLookup.HasComponent(entity))
                {
                    var r = ragdollLookup[entity];
                    r.Mode = RagdollMode.Limp;
                    r.Strength = 0f;
                    ragdollLookup[entity] = r;
                    rs.ClearRagdollStrengthOwnership();
                }
                else if (rs.PhysicsWeight > 1e-4f && ragdollLookup.HasComponent(entity))
                {
                    var r = ragdollLookup[entity];
                    r.Strength = rs.ApplyRagdollPhysicsWeight(r.Strength, r.MaxStrength, rs.PhysicsWeight);
                    ragdollLookup[entity] = r;
                }
                else
                {
                    ReleaseOwnedRagdollStrength(ref rs, entity, ref ragdollLookup);
                }

                if (boardLookup.HasComponent(entity))
                {
                    var b = boardLookup[entity];
                    b.TimelineHitReactionWeight = rs.HitImpulseWeight > 1e-4f ? math.saturate(rs.HitImpulseWeight) : 0f;
                    boardLookup[entity] = b;
                }

                if (rs.HitImpulseWeight > 1e-4f && hitLookup.HasBuffer(entity))
                {
                    var impulseWeight = math.saturate(rs.HitImpulseWeight);
                    var point = float3.zero;
                    var dir = new float3(0f, 0f, -1f);
                    if (transformLookup.HasComponent(entity))
                    {
                        var xf = transformLookup[entity];
                        point = xf.Position + math.up();
                        dir = -xf.Forward();
                    }
                    var hits = hitLookup[entity];
                    hits.Add(new RagdollHit
                    {
                        Role = 0,
                        Impulse = dir * (impulseWeight * 10f),
                        Point = point
                    });
                }
            }

            foreach (var (markerState, board) in SystemAPI.Query<RefRW<TimelineActionMarkerState>, RefRW<MotionBlackboard>>())
            {
                ref var ms = ref markerState.ValueRW;
                if (!ms.TryConsume())
                    continue;
                board.ValueRW.RequiredTags |= ms.LastTagMask;
                if (ms.LastScalar > 0f)
                    board.ValueRW.FullBodyActionWeight = math.saturate(ms.LastScalar);
            }

            foreach (var (controlState, board) in SystemAPI.Query<RefRW<TimelineMotionControlState>, RefRW<MotionBlackboard>>())
            {
                ref var cs = ref controlState.ValueRW;
                if (!cs.TryConsume())
                    continue;
                if (!cs.Active)
                {
                    board.ValueRW.TimelineRequiredTags = 0u;
                    board.ValueRW.TimelineForbiddenTags = 0u;
                    board.ValueRW.PauseMotionMatching = 0;
                    board.ValueRW.TimelineFullBodyActionWeight = 0f;
                    continue;
                }
                board.ValueRW.TimelineRequiredTags = cs.RequiredTags;
                board.ValueRW.TimelineForbiddenTags = cs.ForbiddenTags;
                board.ValueRW.PauseMotionMatching = cs.PauseMotionMatching ? (byte)1 : (byte)0;
                board.ValueRW.TimelineFullBodyActionWeight = math.saturate(cs.FullBodyActionWeight);
            }

            foreach (var (warpState, transform, entity) in SystemAPI.Query<RefRW<TimelineMotionWarpState>, RefRO<LocalTransform>>().WithEntityAccess())
            {
                ref var ws = ref warpState.ValueRW;
                if (!ws.TryConsume())
                    continue;
                if (!warpLookup.HasComponent(entity))
                    continue;
                if (!ws.Active)
                {
                    if (ws.TryReleaseWarpOwnership())
                        warpLookup.SetComponentEnabled(entity, false);
                    continue;
                }

                var target = warpLookup[entity];
                var needsAnchor = ws.NeedsWorldAnchor(ws.TargetLocalOffset, ws.TargetEulerDegrees, ws.WatchLayer);
                if (needsAnchor)
                {
                    var xf = transform.ValueRO;
                    target.TargetPosition = xf.TransformPoint(ws.TargetLocalOffset);
                    target.TargetRotation = math.mul(xf.Rotation, quaternion.EulerXYZ(math.radians(ws.TargetEulerDegrees)));
                    target.WatchLayer = ws.WatchLayer;
                    target.WatchClip = FindPlayingClip(entity, ws.WatchLayer, ref clipStateLookup);
                    target.Initialized = 0;
                }
                else if (target.WatchClip.IsNone)
                {
                    target.WatchClip = FindPlayingClip(entity, ws.WatchLayer, ref clipStateLookup);
                }
                target.StartPhase = ws.StartPhase;
                target.EndPhase = ws.EndPhase;
                target.MaxTranslationPerStep = ws.MaxTranslationPerStep;
                target.WarpTranslation = ws.WarpTranslation ? (byte)1 : (byte)0;
                target.WarpRotation = ws.WarpRotation ? (byte)1 : (byte)0;
                target.PreserveVerticalOffset = ws.PreserveVerticalOffset ? (byte)1 : (byte)0;
                warpLookup[entity] = target;
                warpLookup.SetComponentEnabled(entity, true);
                ws.MarkWarpOwned(ws.TargetLocalOffset, ws.TargetEulerDegrees, ws.WatchLayer);
            }
        }

        static ClipId FindPlayingClip(Entity entity, byte watchLayer, ref BufferLookup<ClipState> clipStateLookup)
        {
            if (clipStateLookup.TryGetBuffer(entity, out var states))
            {
                for (var i = 0; i < states.Length; i++)
                {
                    if (states[i].Layer == watchLayer && states[i].FadeRate >= 0f)
                        return states[i].Clip;
                }
            }
            return ClipId.None;
        }

        static void ReleaseOwnedRagdollStrength(ref TimelineReactionState rs, Entity entity, ref ComponentLookup<Ragdoll> ragdollLookup)
        {
            if (!ragdollLookup.HasComponent(entity))
            {
                rs.ClearRagdollStrengthOwnership();
                return;
            }
            var r = ragdollLookup[entity];
            if (!rs.TryReleaseRagdollStrength(r.Strength, r.MaxStrength, out var restored))
                return;
            if (r.Mode == RagdollMode.Tracking)
            {
                r.Strength = restored;
                ragdollLookup[entity] = r;
            }
        }
    }
}
