using SA.Animation;
using Tl;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Tl
{
    [BurstCompile]
    [UpdateInGroup(typeof(TlSimulationGroup), OrderLast = true)]
    public partial struct TimelineClipSystem : ISystem
    {
        BufferLookup<MaskAsset> maskLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            maskLookup = state.GetBufferLookup<MaskAsset>(true);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            maskLookup.Update(ref state);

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

            foreach (var (layered, states, intents, sources, clips, entity) in SystemAPI.Query<RefRW<TimelineLayeredClip>, DynamicBuffer<ClipState>, DynamicBuffer<TransitionIntent>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>().WithEntityAccess())
            {
                var playing = states;
                var pending = intents;
                maskLookup.TryGetBuffer(entity, out var masks);
                ProcessLayeredEntity(ref layered.ValueRW, ref playing, ref pending, true, sources, clips, masks);
            }
            foreach (var (layered, states, sources, clips, entity) in SystemAPI.Query<RefRW<TimelineLayeredClip>, DynamicBuffer<ClipState>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>().WithNone<TransitionIntent>().WithEntityAccess())
            {
                var playing = states;
                DynamicBuffer<TransitionIntent> empty = default;
                maskLookup.TryGetBuffer(entity, out var masks);
                ProcessLayeredEntity(ref layered.ValueRW, ref playing, ref empty, false, sources, clips, masks);
            }

            foreach (var (scrub, states, sources, clips) in SystemAPI.Query<RefRW<TimelineScrubState>, DynamicBuffer<ClipState>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>())
            {
                ref var s = ref scrub.ValueRW;
                if (!s.Active || s.Version == s.AppliedVersion)
                    continue;
                s.AppliedVersion = s.Version;
                var clip = Find(sources, clips, s.Clip);
                if (clip.IsNone)
                    continue;
                var playing = states;
                var existing = Playback.Find(playing, s.Layer, clip);
                var options = PlayOptions.Default
                    .WithLayer(s.Layer)
                    .WithMode(s.BlendMode)
                    .WithWrap(Wrap.Clamp)
                    .WithSpeed(s.Freeze ? 0f : 1f);
                if (existing < 0)
                    Playback.Play(ref playing, clip, options);
                var idx = Playback.Find(playing, s.Layer, clip);
                if (idx >= 0)
                {
                    var clipState = playing[idx];
                    clipState.Phase = Sampling.Wrapped(s.NormalizedPhase, clipState.Wrap);
                    clipState.Weight = math.saturate(s.Weight);
                    clipState.Fade = 1f;
                    clipState.FadeRate = 0f;
                    if (s.Freeze)
                        clipState.Speed = 0f;
                    playing[idx] = clipState;
                }
            }
        }

        static void ProcessLayeredEntity(
            ref TimelineLayeredClip layered,
            ref DynamicBuffer<ClipState> playing,
            ref DynamicBuffer<TransitionIntent> pending,
            bool inertialized,
            in DynamicBuffer<ClipSource> sources,
            in DynamicBuffer<ClipAsset> clips,
            in DynamicBuffer<MaskAsset> masks)
        {
            for (var layer = 0; layer < LayerArbitration.LayerCount; layer++)
            {
                var slot = layered.Get(layer);
                if (slot.Played == slot.Requests)
                    continue;
                slot.Played = slot.Requests;

                if (slot.StopRequested)
                {
                    layered.Set(layer, slot);
                    Playback.Stop(ref playing, (byte)layer, slot.BlendSeconds);
                    continue;
                }

                var clip = Find(sources, clips, slot.Clip);
                if (clip.IsNone)
                {
                    layered.Set(layer, slot);
                    if (slot.Clip.IsSet)
                        UnityEngine.Debug.LogWarning("This character cannot play this clip yet. Add it to Rig Authoring > Animation packs.");
                    continue;
                }

                if (slot.UseSourceLoop && sources[clip.Index].HasLoopMetadata)
                    slot.Loop = sources[clip.Index].Loop;
                layered.Set(layer, slot);

                var mask = ResolveMask(masks, slot.MaskMode);
                var options = PlayOptions.Default
                    .WithLayer((byte)layer)
                    .WithMode(slot.BlendMode)
                    .WithMask(mask)
                    .WithWrap(slot.Loop ? Wrap.Loop : Wrap.Clamp)
                    .WithSpeed(slot.Speed != 0f ? slot.Speed : 1f)
                    .WithMirror(slot.Mirror)
                    .WithRestart(true);

                if (inertialized && (byte)layer == 0)
                    TransitionPlayback.Play(ref playing, ref pending, slot.Requests, clip, slot.BlendSeconds, options);
                else
                    Playback.CrossFade(ref playing, clip, slot.BlendSeconds, options);

                if (slot.Weight > 0f && slot.Weight < 1f)
                {
                    var idx = Playback.Find(playing, (byte)layer, clip);
                    if (idx >= 0)
                    {
                        var st = playing[idx];
                        st.Weight = math.saturate(slot.Weight);
                        playing[idx] = st;
                    }
                }
            }
        }

        public static MaskId ResolveMask(in DynamicBuffer<MaskAsset> masks, LayerMaskMode mode)
        {
            if (mode == LayerMaskMode.FullBody || !masks.IsCreated || masks.Length == 0)
                return MaskId.Full;
            var index = (int)mode;
            if (index >= 0 && index < masks.Length && masks[index].Value.IsCreated)
                return Names.MaskAt(masks.AsNativeArray().AsReadOnlySpan(), index);
            return MaskId.Full;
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
