using Tl;
using Unity.Burst;
using Unity.Entities;

namespace SA.Tl
{
    [BurstCompile]
    [UpdateInGroup(typeof(TlSimulationGroup), OrderLast = true)]
    public partial struct TimelineClipSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (timeline, states, intents, sources, clips) in SystemAPI.Query<RefRW<TimelineClip>, DynamicBuffer<ClipState>, DynamicBuffer<TransitionIntent>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>())
            {
                if (!TakeRequest(ref timeline.ValueRW, sources, clips, out var clip))
                    continue;
                var playing = states;
                var pending = intents;
                TransitionPlayback.Play(ref playing, ref pending, timeline.ValueRO.Requests, clip, timeline.ValueRO.BlendSeconds, OptionsOf(timeline.ValueRO));
            }
            foreach (var (timeline, states, sources, clips) in SystemAPI.Query<RefRW<TimelineClip>, DynamicBuffer<ClipState>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>().WithNone<TransitionIntent>())
            {
                if (!TakeRequest(ref timeline.ValueRW, sources, clips, out var clip))
                    continue;
                var playing = states;
                Playback.CrossFade(ref playing, clip, timeline.ValueRO.BlendSeconds, OptionsOf(timeline.ValueRO));
            }
        }

        public static PlayOptions OptionsOf(in TimelineClip timeline) => PlayOptions.Default
            .WithWrap(timeline.Loop ? Wrap.Loop : Wrap.Clamp)
            .WithRestart(true);

        public static ClipId Find(in DynamicBuffer<ClipSource> sources, in DynamicBuffer<ClipAsset> clips, in AnimationClipRef clip)
        {
            if (!clip.IsSet)
                return ClipId.None;
            for (var i = 0; i < sources.Length; i++)
                if (sources[i].Is(clip))
                    return i < clips.Length && clips[i].Value.IsCreated ? Names.ClipAt(clips.AsNativeArray().AsReadOnlySpan(), i) : ClipId.None;
            return ClipId.None;
        }

        public static bool TakeRequest(ref TimelineClip timeline, in DynamicBuffer<ClipSource> sources, in DynamicBuffer<ClipAsset> clips, out ClipId clip)
        {
            clip = ClipId.None;
            if (timeline.Played == timeline.Requests)
                return false;
            timeline.Played = timeline.Requests;
            clip = Find(sources, clips, timeline.Clip);
            if (clip.IsNone)
            {
                if (timeline.Clip.IsSet)
                    UnityEngine.Debug.LogWarning("This character cannot play this clip yet. Add it to Rig Authoring > Animation packs.");
                return false;
            }
            if (timeline.UseSourceLoop && sources[clip.Index].HasLoopMetadata)
                timeline.Loop = sources[clip.Index].Loop;
            return true;
        }
    }
}
