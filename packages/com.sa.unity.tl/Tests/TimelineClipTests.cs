using NUnit.Framework;
using SA.Tl.Editor;
using Unity.Collections;
using Unity.Entities;
using UnityEditor;
using UnityEngine;

namespace SA.Tl.Tests
{
    public sealed class TimelineClipTests
    {
        const string Folder = "Assets/SA.Tl.Tests.Temp";

        World world;
        BlobAssetReference<Clip> idle;
        BlobAssetReference<Clip> walk;

        static BlobAssetReference<Clip> MakeClip(uint nameHash)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            ref var clip = ref builder.ConstructRoot<Clip>();
            clip.NameHash = nameHash;
            clip.Duration = 1f;
            clip.FrameCount = 2;
            var result = builder.CreateBlobAssetReference<Clip>(Allocator.Persistent);
            builder.Dispose();
            return result;
        }

        static AnimationClipRef Ref(long localId, bool loops = false) =>
            new AnimationClipRef { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = localId, Loops = loops };

        static ClipSource Source(long localId) =>
            new ClipSource { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = localId };

        Entity Character(bool inertialized, uint requests, AnimationClipRef clip)
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            manager.AddComponentData(entity, new TimelineClip { Clip = clip, BlendSeconds = 0.25f, Loop = true, Requests = requests });
            manager.AddBuffer<ClipState>(entity);
            if (inertialized)
                manager.AddBuffer<TransitionIntent>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));
            return entity;
        }

        bool Plays(Entity entity, int index) =>
            Playback.IsPlaying(world.EntityManager.GetBuffer<ClipState>(entity), 0, Names.ClipAt(world.EntityManager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), index));

        void Tick()
        {
            world.GetExistingSystem<TimelineClipSystem>().Update(world.Unmanaged);
            world.EntityManager.CompleteAllTrackedJobs();
        }

        [SetUp]
        public void SetUp()
        {
            world = new World("SA.Tl.Tests");
            world.CreateSystem<TimelineClipSystem>();
            idle = MakeClip(11u);
            walk = MakeClip(22u);
        }

        [TearDown]
        public void TearDown()
        {
            world.Dispose();
            idle.Dispose();
            walk.Dispose();
            if (AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.DeleteAsset(Folder);
        }

        [Test]
        public void AStartedClipSwitchesAnInertializedCharacterOnce()
        {
            var entity = Character(true, 1, Ref(102));
            Tick();
            var manager = world.EntityManager;
            Assert.That(Plays(entity, 1), Is.True);
            Assert.That(manager.GetBuffer<TransitionIntent>(entity).Length, Is.EqualTo(1));
            Assert.That(manager.GetBuffer<TransitionIntent>(entity)[0].Seconds, Is.EqualTo(0.25f));
            Assert.That(manager.GetComponentData<TimelineClip>(entity).Played, Is.EqualTo(1u));
            var states = manager.GetBuffer<ClipState>(entity).Length;
            Tick();
            Assert.That(manager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(states));
        }

        [Test]
        public void AStartedClipCrossFadesACharacterWithoutInertialization()
        {
            var entity = Character(false, 1, Ref(102));
            Tick();
            Assert.That(Plays(entity, 1), Is.True);
        }

        [Test]
        public void TwoClipsWithOneNamePlayTheDraggedOne()
        {
            walk.Dispose();
            walk = MakeClip(11u);
            var entity = Character(true, 1, Ref(102));
            Tick();
            Assert.That(Plays(entity, 1), Is.True);
            Assert.That(Plays(entity, 0), Is.False);
        }

        [Test]
        public void AClipTheCharacterLacksChangesNothingAndIsNotRetried()
        {
            var entity = Character(true, 1, Ref(999));
            Tick();
            var manager = world.EntityManager;
            Assert.That(manager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(0));
            Assert.That(manager.GetBuffer<TransitionIntent>(entity).Length, Is.EqualTo(0));
            Assert.That(manager.GetComponentData<TimelineClip>(entity).Played, Is.EqualTo(1u));
        }

        [Test]
        public void NoNewRequestPlaysNothing()
        {
            var entity = Character(true, 0, Ref(102));
            Tick();
            Assert.That(world.EntityManager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(0));
        }

        [Test]
        public void AClipLoopsAsItsOwnSettingSaysUnlessTheEndOverridesIt()
        {
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, true) }, true).Loop, Is.True);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, false) }, true).Loop, Is.False);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, true), End = ClipEnd.Hold }, true).Loop, Is.False);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, false), End = ClipEnd.Loop }, true).Loop, Is.True);
        }

        [Test]
        public void PlayingBackwardOverAClipStartRequestsNothing()
        {
            var timeline = new TimelineClip();
            PlayClipKind.Apply(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1) }, false), ref timeline);
            Assert.That(timeline.Requests, Is.EqualTo(0u));
            PlayClipKind.Apply(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1) }, true), ref timeline);
            Assert.That(timeline.Requests, Is.EqualTo(1u));
        }

        [Test]
        public void AClipFieldKeepsTheDraggedClipAndWhetherItLoops()
        {
            AssetDatabase.CreateFolder("Assets", "SA.Tl.Tests.Temp");
            var clip = new AnimationClip { name = "Wave_Loop" };
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AssetDatabase.CreateAsset(clip, Folder + "/Wave_Loop.anim");
            var reference = AnimationClipRefs.Of(clip);
            Assert.That(reference.IsSet, Is.True);
            Assert.That(reference.Loops, Is.True);
            Assert.That(AnimationClipRefs.ClipOf(reference), Is.EqualTo(clip));
            Assert.That(AnimationClipRefs.SourceOf(clip).Is(reference), Is.True);
            Assert.That(AnimationClipRefs.Of(null).IsSet, Is.False);
            Assert.That(AnimationClipRefs.ClipOf(default), Is.Null);
        }

        [Test]
        public void LayeredClipPlaysConcurrentlyOnIndependentLayersAndStopsOnExit()
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            var layered = new TimelineLayeredClip();
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip { Clip = Ref(101), Layer = 0, Weight = 1f, BlendSeconds = 0.1f, End = ClipEnd.Loop }, true), ref layered);
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip { Clip = Ref(102), Layer = 2, BlendMode = SA.ClipMode.Additive, Weight = 0.6f, BlendSeconds = 0.1f, End = ClipEnd.Loop, StopOnExit = true }, true), ref layered);
            manager.AddComponentData(entity, layered);
            manager.AddBuffer<ClipState>(entity);
            manager.AddBuffer<TransitionIntent>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));

            Tick();

            var clipAssets = manager.GetBuffer<ClipAsset>(entity);
            var clip0 = Names.ClipAt(clipAssets.AsNativeArray().AsReadOnlySpan(), 0);
            var clip1 = Names.ClipAt(clipAssets.AsNativeArray().AsReadOnlySpan(), 1);
            var states = manager.GetBuffer<ClipState>(entity);
            Assert.That(Playback.IsPlaying(states, 0, clip0), Is.True);
            Assert.That(Playback.IsPlaying(states, 2, clip1), Is.True);
            var idx2 = Playback.Find(states, 2, clip1);
            Assert.That(states[idx2].Weight, Is.EqualTo(0.6f).Within(1e-4f));

            var updated = manager.GetComponentData<TimelineLayeredClip>(entity);
            LayeredPlayKind.Apply(LayeredClipTrack.StopRequestOf(new LayeredClip { Layer = 2, BlendSeconds = 0f, StopOnExit = true }, true), ref updated);
            manager.SetComponentData(entity, updated);

            Tick();

            states = manager.GetBuffer<ClipState>(entity);
            Assert.That(Playback.IsPlaying(states, 0, clip0), Is.True);
            Assert.That(Playback.IsPlaying(states, 2, clip1), Is.False);
        }

        [Test]
        public void ScrubClipSeeksExactPhaseForwardAndBackwardWithoutRebuildingClip()
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            var scrub = new TimelineScrubState();
            ScrubClipKind.Apply(ScrubClipTrack.SampleOf(new ScrubClip { Clip = Ref(102), Layer = 1, Weight = 0.85f, StartPhase = 0f, EndPhase = 1f, FreezeInEditAndScrub = true }, 0.75f), ref scrub);
            manager.AddComponentData(entity, scrub);
            manager.AddBuffer<ClipState>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));

            Tick();

            var clip1 = Names.ClipAt(manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 1);
            var states = manager.GetBuffer<ClipState>(entity);
            var idx = Playback.Find(states, 1, clip1);
            Assert.That(idx, Is.GreaterThanOrEqualTo(0));
            Assert.That(states[idx].Phase, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(states[idx].Speed, Is.EqualTo(0f));

            var cur = manager.GetComponentData<TimelineScrubState>(entity);
            ScrubClipKind.Apply(ScrubClipTrack.SampleOf(new ScrubClip { Clip = Ref(102), Layer = 1, Weight = 0.85f, StartPhase = 0f, EndPhase = 1f, FreezeInEditAndScrub = true }, 0.15f), ref cur);
            manager.SetComponentData(entity, cur);

            Tick();

            states = manager.GetBuffer<ClipState>(entity);
            idx = Playback.Find(states, 1, clip1);
            Assert.That(states[idx].Phase, Is.EqualTo(0.15f).Within(1e-4f));
        }

        [Test]
        public void MotionTimelineTracksAccumulateLookAtReactionAndEventMarkers()
        {
            var lookAtState = new TimelineLookAtState();
            var s0 = TimelineLookAtTrack.SampleOf(new TimelineLookAtClip { TargetLocalOffset = new Unity.Mathematics.float3(0f, 1.5f, 3f), Weight = 0.8f, MaxRadians = 1.1f }, 0.5f);
            var s1 = TimelineLookAtTrack.SampleOf(new TimelineLookAtClip { TargetLocalOffset = new Unity.Mathematics.float3(1f, 1.5f, 3f), Weight = 0.4f, MaxRadians = 0.9f }, 0.5f);
            TimelineLookAtKind.Combine(ref s0, s1);
            TimelineLookAtKind.Apply(s0, ref lookAtState);
            Assert.That(lookAtState.Active, Is.True);
            Assert.That(lookAtState.Weight, Is.EqualTo(0.8f).Within(1e-4f));
            Assert.That(lookAtState.MaxRadians, Is.EqualTo(0.9f).Within(1e-4f));

            var reactState = new TimelineReactionState();
            var r0 = TimelineReactionTrack.SampleOf(new TimelineReactionClip { PhysicsWeight = 0.7f, HitImpulseWeight = 0.5f, TriggerRagdoll = true }, 0.5f);
            TimelineReactionKind.Apply(r0, ref reactState);
            Assert.That(reactState.Active, Is.True);
            Assert.That(reactState.TriggerRagdoll, Is.True);
            Assert.That(reactState.PhysicsWeight, Is.EqualTo(0.7f).Within(1e-4f));

            var markerState = new TimelineActionMarkerState();
            TimelineActionMarkerKind.Apply(new TimelineActionEvent { EventId = 99u, TagMask = 1u, ScalarValue = 0.5f, Valid = false }, ref markerState);
            Assert.That(markerState.FiredCount, Is.EqualTo(0u));
            TimelineActionMarkerKind.Apply(new TimelineActionEvent { EventId = 42u, TagMask = 7u, ScalarValue = 1.25f, Valid = true }, ref markerState);
            Assert.That(markerState.LastEventId, Is.EqualTo(42u));
            Assert.That(markerState.FiredCount, Is.EqualTo(1u));
        }
    }
}
