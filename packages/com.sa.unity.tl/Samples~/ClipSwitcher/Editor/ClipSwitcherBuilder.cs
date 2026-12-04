using System;
using System.IO;
using System.Linq;
using SA.Editor;
using SA.Tl.Editor;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Timeline;
using UnityEngine.UIElements;

namespace SA.Tl.ClipSwitcher.Editor
{
    public static class ClipSwitcherBuilder
    {
        public const string Menu = "Tools/SA/Build Clip Switcher";
        public const string Models = "Packages/com.humanoid.clips/Models/";
        const string SceneFile = "Clip Switcher.unity";
        const string CharacterSceneFile = "Clip Switcher Character.unity";
        const string TimelineFile = "Clip Switcher.playable";
        const string PrefabFile = "Clip Switcher Character.prefab";
        const string PanelFile = "Clip Switcher Panel Settings.asset";
        const string ThemeFile = "Clip Switcher Theme.tss";

        static readonly (string clip, double start)[] Show =
        {
            ("Idle_Loop", 0), ("Walk_Loop", 2), ("Jog_Fwd_Loop", 4.5), ("Sprint_Loop", 6.5), ("Roll", 8.5),
            ("Idle_Loop", 10), ("Sword_Regular_Combo", 11), ("Punch_Jab", 13), ("Punch_Cross", 14),
            ("Spell_Simple_Shoot", 15), ("Dance_Loop", 16.5), ("Sitting_Enter", 19.5), ("Sitting_Idle_Loop", 21),
            ("Sitting_Exit", 23), ("Idle_Loop", 24.5),
        };

        [MenuItem(Menu)]
        public static void BuildAndOpen() => EditorSceneManager.OpenScene(Build());

        public static string Build()
        {
            var character = AssetDatabase.LoadAssetAtPath<GameObject>(Models + "Mannequin_F.fbx");
            var libraries = new[] { "UAL1_Standard.fbx", "UAL2_Standard.fbx" }.Select(file => AssetDatabase.LoadAssetAtPath<GameObject>(Models + file)).ToArray();
            if (character == null || libraries.Any(library => library == null))
                throw new InvalidOperationException("The Clip Switcher needs the com.humanoid.clips package. Add it in the Package Manager, then build again.");

            var folder = Folder();
            var prefab = MakeCharacter(character, libraries, folder + "/" + PrefabFile, out var clips);
            var timeline = MakeTimeline(folder + "/" + TimelineFile, clips);

            var objects = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var placed = (GameObject)PrefabUtility.InstantiatePrefab(prefab, objects);
            var director = placed.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = true;
            placed.AddComponent<ClipSwitcherAuthoring>().Timeline = timeline;
            EditorSceneManager.SaveScene(objects, folder + "/" + CharacterSceneFile);

            var main = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var camera = Camera.main;
            camera.transform.position = new Vector3(-1.1f, 1.4f, 3.6f);
            camera.transform.LookAt(new Vector3(-0.8f, 0.9f, 0f));
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            var host = new GameObject("Clip Switcher Character");
            var subScene = host.AddComponent<SubScene>();
            subScene.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(folder + "/" + CharacterSceneFile);
            subScene.AutoLoadScene = true;
            var ui = new GameObject("Clip Switcher Panel");
            ui.AddComponent<UIDocument>().panelSettings = PanelSettingsAt(folder);
            var panel = ui.AddComponent<ClipSwitcherPanel>();
            foreach (var clip in clips.Where(clip => !clip.name.Contains("TPose")))
                panel.Choices.Add(new ClipChoice { Name = clip.name, Clip = AnimationClipRefs.Of(clip) });
            var scene = folder + "/" + SceneFile;
            EditorSceneManager.SaveScene(main, scene);
            AssetDatabase.SaveAssets();
            if (GraphicsSettings.currentRenderPipeline == null)
                Debug.LogWarning("This project uses the Built-in render pipeline, so the SubScene character stays invisible. Use a Universal render pipeline project.");
            return scene;
        }

        static GameObject MakeCharacter(GameObject model, GameObject[] libraries, string path, out AnimationClip[] clips)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.name = "Clip Switcher Character";
            var rig = CharacterSetup.Configure(instance);
            rig.AnimationLibraries.AddRange(libraries);
            rig.InPlace = true;
            rig.Inertialize = true;
            clips = AnimationDiscovery.Clips(rig).ToArray();
            rig.Autoplay = clips.FirstOrDefault(clip => clip.name == "Idle_Loop");
            var saved = PrefabUtility.SaveAsPrefabAsset(instance, path);
            UnityEngine.Object.DestroyImmediate(instance);
            return saved;
        }

        static TimelineAsset MakeTimeline(string path, AnimationClip[] clips)
        {
            AssetDatabase.DeleteAsset(path);
            var timeline = TlTimelines.CreateAsset();
            AssetDatabase.CreateAsset(timeline, path);
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = Show[Show.Length - 1].start + 1.5;
            var track = timeline.CreateTrack<TlTrack>(null, "Clips");
            track.Template = new SA_Tl_PlayClip_TlData();
            for (var i = 0; i < Show.Length; i++)
            {
                var animation = clips.First(clip => clip.name == Show[i].clip);
                var end = i + 1 < Show.Length ? Show[i + 1].start : timeline.fixedDuration;
                var clip = track.CreateClip<TlClip>();
                clip.displayName = animation.name;
                clip.start = Show[i].start;
                clip.duration = end - Show[i].start;
                var data = (SA_Tl_PlayClip_TlData)((TlClip)clip.asset).Data;
                data.Clip = AnimationClipRefs.Of(animation);
                data.BlendSeconds = AnimationClipRefs.FirstBlendSeconds;
                EditorUtility.SetDirty(clip.asset);
            }
            EditorUtility.SetDirty(track);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            return timeline;
        }

        static PanelSettings PanelSettingsAt(string folder)
        {
            var path = folder + "/" + PanelFile;
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if (settings != null)
                return settings;
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(folder + "/" + ThemeFile);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1280, 720);
            AssetDatabase.CreateAsset(settings, path);
            return settings;
        }

        static string Folder()
        {
            foreach (var guid in AssetDatabase.FindAssets(nameof(ClipSwitcherBuilder) + " t:MonoScript"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == nameof(ClipSwitcherBuilder))
                    return Path.GetDirectoryName(Path.GetDirectoryName(path)).Replace(Path.DirectorySeparatorChar, '/');
            }
            throw new InvalidOperationException("Import the Clip Switcher sample first.");
        }
    }
}
