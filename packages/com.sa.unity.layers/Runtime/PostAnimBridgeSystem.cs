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
    [UpdateAfter(typeof(MotionWarpSystem))]
    public partial struct PostAnimBridgeSystem : ISystem
    {
        ComponentLookup<Ragdoll> ragdollLookup;
        ComponentLookup<MotionBlackboard> boardLookup;
        ComponentLookup<LocalTransform> transformLookup;
        BufferLookup<RagdollHit> hitLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            ragdollLookup = state.GetComponentLookup<Ragdoll>(false);
            boardLookup = state.GetComponentLookup<MotionBlackboard>(false);
            transformLookup = state.GetComponentLookup<LocalTransform>(true);
            hitLookup = state.GetBufferLookup<RagdollHit>(false);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ragdollLookup.Update(ref state);
            boardLookup.Update(ref state);
            transformLookup.Update(ref state);
            hitLookup.Update(ref state);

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
                    if (ragdollLookup.HasComponent(entity))
                    {
                        var r = ragdollLookup[entity];
                        if (r.Mode == RagdollMode.Tracking && r.MaxStrength > 0f && r.Strength != r.MaxStrength)
                        {
                            r.Strength = r.MaxStrength;
                            ragdollLookup[entity] = r;
                        }
                    }
                    continue;
                }

                if ((rs.TriggerRagdoll || rs.PhysicsWeight > 1e-4f) && ragdollLookup.HasComponent(entity))
                {
                    var r = ragdollLookup[entity];
                    if (rs.TriggerRagdoll)
                    {
                        r.Mode = RagdollMode.Limp;
                        r.Strength = 0f;
                    }
                    else
                    {
                        var maxStr = r.MaxStrength > 0f ? r.MaxStrength : 1f;
                        r.Strength = math.lerp(maxStr, 0f, math.saturate(rs.PhysicsWeight));
                    }
                    ragdollLookup[entity] = r;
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
        }
    }
}
