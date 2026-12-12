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
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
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

            foreach (var (reactState, ragdoll) in SystemAPI.Query<RefRW<TimelineReactionState>, RefRW<Ragdoll>>())
            {
                ref var rs = ref reactState.ValueRW;
                if (!rs.TryConsume())
                    continue;
                if (!rs.Active)
                    continue;
                ref var r = ref ragdoll.ValueRW;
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
