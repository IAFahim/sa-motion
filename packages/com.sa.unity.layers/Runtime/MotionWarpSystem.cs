using SA.Animation;
using SA.Motion.Numerics;
using SA.Tl;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using PortableMotionWarp = SA.Animation.MotionWarp;
using PortableQuaternion = SA.Motion.Numerics.Quaternion;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(LayeredDirectorSystem))]
    public partial struct MotionWarpSystem : ISystem
    {
        BufferLookup<ClipAsset> clipLookup;
        ComponentLookup<TimeScale> scaleLookup;
        ComponentLookup<TimelineScrubState> scrubLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            clipLookup = state.GetBufferLookup<ClipAsset>(true);
            scaleLookup = state.GetComponentLookup<TimeScale>(true);
            scrubLookup = state.GetComponentLookup<TimelineScrubState>(true);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            clipLookup.Update(ref state);
            scaleLookup.Update(ref state);
            scrubLookup.Update(ref state);
            state.Dependency = new MotionWarpJob
            {
                ClipLookup = clipLookup,
                ScaleLookup = scaleLookup,
                ScrubLookup = scrubLookup,
                DeltaTime = SystemAPI.Time.DeltaTime
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        partial struct MotionWarpJob : IJobEntity
        {
            [ReadOnly] public BufferLookup<ClipAsset> ClipLookup;
            [ReadOnly] public ComponentLookup<TimeScale> ScaleLookup;
            [ReadOnly] public ComponentLookup<TimelineScrubState> ScrubLookup;
            public float DeltaTime;

            void Execute(Entity entity, ref LocalTransform transform, ref MotionWarpTarget warp, in DynamicBuffer<ClipState> states)
            {
                var idx = Playback.Find(states, warp.WatchLayer, warp.WatchClip);
                if (idx < 0)
                    return;

                var clipState = states[idx];
                var nextPhase = Sampling.Shape(clipState.Phase, clipState.Wrap);
                var hasAdvance = false;
                var currentAdvance = 0f;
                if (ClipLookup.TryGetBuffer(entity, out var clips) && DeltaTime > 0f)
                {
                    var clipsSpan = clips.AsNativeArray().AsReadOnlySpan();
                    var statesSpan = states.AsNativeArray().AsReadOnlySpan();
                    var rate = clipState.Synced
                        ? Playback.SyncedRate(clipsSpan, statesSpan, clipState.Layer)
                        : Playback.Rate(clipsSpan, clipState);
                    var scale = ScaleLookup.HasComponent(entity) ? ScaleLookup[entity].Value : 1f;
                    currentAdvance = rate * scale * DeltaTime;
                    hasAdvance = true;
                }

                if (warp.Initialized == 0)
                {
                    warp.PreviousPhase = nextPhase;
                    warp.PreviousStepAdvance = hasAdvance ? currentAdvance : 0f;
                    warp.Initialized = 1;
                    return;
                }

                if (ScrubLookup.HasComponent(entity) && ScrubLookup[entity].Scrubbing && ScrubLookup[entity].ScrubbedLayer == warp.WatchLayer)
                {
                    warp.PreviousPhase = nextPhase;
                    warp.PreviousStepAdvance = 0f;
                    return;
                }

                var prevPhase = warp.PreviousPhase;
                var q = warp.TargetRotation.value;
                var window = new MotionWarpWindow
                {
                    TargetPosition = new Float3(warp.TargetPosition.x, warp.TargetPosition.y, warp.TargetPosition.z),
                    TargetRotation = new PortableQuaternion(q.x, q.y, q.z, q.w),
                    StartPhase = warp.StartPhase,
                    EndPhase = warp.EndPhase,
                    MaxTranslationPerStep = warp.MaxTranslationPerStep,
                    WarpTranslation = warp.WarpTranslation,
                    WarpRotation = warp.WarpRotation,
                    PreserveVerticalOffset = warp.PreserveVerticalOffset
                };

                var forwardWrap = clipState.Wrap == global::SA.Wrap.Loop
                    && ((hasAdvance && MatchesForwardWrap(prevPhase, nextPhase, currentAdvance))
                        || MatchesForwardWrap(prevPhase, nextPhase, warp.PreviousStepAdvance));

                if (forwardWrap)
                {
                    var curTail = transform.Rotation.value;
                    var tailStep = PortableMotionWarp.EvaluateStep(
                        new Float3(transform.Position.x, transform.Position.y, transform.Position.z),
                        new PortableQuaternion(curTail.x, curTail.y, curTail.z, curTail.w),
                        prevPhase,
                        1f,
                        window,
                        Float3.Zero);
                    if (tailStep.Active != 0)
                    {
                        transform.Position += new float3(tailStep.DeltaPosition.X, tailStep.DeltaPosition.Y, tailStep.DeltaPosition.Z);
                        if (warp.WarpRotation != 0)
                            transform.Rotation = new quaternion(tailStep.NewRotation.X, tailStep.NewRotation.Y, tailStep.NewRotation.Z, tailStep.NewRotation.W);
                    }
                    prevPhase = 0f;
                }

                if (nextPhase >= prevPhase)
                {
                    var cur = transform.Rotation.value;
                    var step = PortableMotionWarp.EvaluateStep(
                        new Float3(transform.Position.x, transform.Position.y, transform.Position.z),
                        new PortableQuaternion(cur.x, cur.y, cur.z, cur.w),
                        prevPhase,
                        nextPhase,
                        window,
                        Float3.Zero);

                    if (step.Active != 0)
                    {
                        transform.Position += new float3(step.DeltaPosition.X, step.DeltaPosition.Y, step.DeltaPosition.Z);
                        if (warp.WarpRotation != 0)
                            transform.Rotation = new quaternion(step.NewRotation.X, step.NewRotation.Y, step.NewRotation.Z, step.NewRotation.W);
                    }
                }

                warp.PreviousPhase = nextPhase;
                warp.PreviousStepAdvance = hasAdvance ? currentAdvance : 0f;
            }

            static bool MatchesForwardWrap(float prevPhase, float nextPhase, float advance)
            {
                if (!math.isfinite(advance) || advance <= 0f)
                    return false;
                var total = prevPhase + advance;
                if (total < 1f - 1e-6f)
                    return false;
                if (nextPhase >= prevPhase && advance < 1f - 1e-6f)
                    return false;
                var expected = Sampling.Shape(Sampling.Wrapped(total, global::SA.Wrap.Loop), global::SA.Wrap.Loop);
                var err = math.abs(nextPhase - expected);
                if (err > 0.5f)
                    err = 1f - err;
                return err <= 1e-4f;
            }
        }
    }
}
