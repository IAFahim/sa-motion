using System;
using System.Collections.Generic;
using SA;
using SA.Editor;
using SA.Reactions;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ReactionsDemoBuilder
{
    const string Directory = "Assets/ReactionsDemo/";
    const string Source = "Assets/SA Demo/Kyle SA Cpu.prefab";
    const string UpperBodyMask = "Assets/SA Demo/UpperBody.mask";
    const string UalModels = "Packages/com.humanoid.clips/Models/";
    static readonly string[] UalLocomotion = { "Walk_Loop", "Jog_Fwd_Loop", "Sprint_Loop" };
    const string KyleAssets = "Robot Kyle and UpperBody.mask are required. Use Build Reactions Demo (UAL) with the Humanoid Clips package.";

    [MenuItem("Tools/SA/Build Reactions Demo")]
    static void OpenKyle() => OpenOrBuild("ReactionsDemo", Build);

    [MenuItem("Tools/SA/Build Reactions Demo (UAL)")]
    static void OpenUal()
    {
        EnsureUalGetUp(Directory + "UAL Ragdoll.prefab");
        OpenOrBuild("ReactionsDemoUAL", BuildUal);
    }

    static void OpenOrBuild(string name, Func<string> build)
    {
        var path = Directory + name + ".unity";
        if (EditorSceneManager.GetActiveScene().path == path || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
        {
            EditorSceneManager.OpenScene(path);
            Debug.Log($"SA: opened '{path}'.");
            return;
        }
        var result = build();
        if (result.StartsWith("built ", StringComparison.Ordinal))
            Debug.Log("SA: " + result);
        else
            Debug.LogWarning("SA: " + result);
    }

    public static string Build()
    {
        const string name = "ReactionsDemo";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Directory + name + ".unity") != null)
            return "built " + Directory + name + ".unity";
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
        var upper = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMask);
        if (source == null || upper == null)
            return KyleAssets;
        EnsureFolder(Directory);
        var ragdoll = AssetDatabase.LoadAssetAtPath<GameObject>(Directory + "Kyle Ragdoll.prefab") ?? MakePrefab(Directory, source, "Kyle Ragdoll", upper, true);
        var inertial = AssetDatabase.LoadAssetAtPath<GameObject>(Directory + "Kyle Inertial.prefab") ?? MakePrefab(Directory, source, "Kyle Inertial", upper, false);
        return Compose(Directory, name, ragdoll, inertial, _ => { });
    }

    public static string BuildUal() => BuildUal(Directory);

    public static string BuildUal(string directory)
    {
        const string name = "ReactionsDemoUAL";
        directory = NormalizeDirectory(directory);
        EnsureUalGetUp(directory + "UAL Ragdoll.prefab");
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(directory + name + ".unity") != null)
            return "built " + directory + name + ".unity";
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL1_Standard.fbx");
        if (model == null)
            return "Install the Humanoid Clips package, then choose Build Reactions Demo (UAL).";
        EnsureFolder(directory);
        var ragdoll = AssetDatabase.LoadAssetAtPath<GameObject>(directory + "UAL Ragdoll.prefab") ?? MakeUalPrefab(directory, model, "UAL Ragdoll", true);
        var inertial = AssetDatabase.LoadAssetAtPath<GameObject>(directory + "UAL Inertial.prefab") ?? MakeUalPrefab(directory, model, "UAL Inertial", false);
        return Compose(directory, name, ragdoll, inertial, demo =>
        {
            demo.IdleName = "Idle_Loop";
            demo.LocomotionNames = UalLocomotion;
            demo.AdditiveName = "";
            demo.UseMasks = false;
        });
    }

    static string NormalizeDirectory(string directory) =>
        string.IsNullOrWhiteSpace(directory) ? Directory : directory.TrimEnd('/', '\\') + "/";

    static void EnsureFolder(string directory)
    {
        var trimmed = directory.TrimEnd('/');
        if (AssetDatabase.IsValidFolder(trimmed))
            return;
        var slash = trimmed.LastIndexOf('/');
        if (slash > 0)
            EnsureFolder(trimmed.Substring(0, slash));
        if (slash >= 0)
            AssetDatabase.CreateFolder(trimmed.Substring(0, slash), trimmed.Substring(slash + 1));
    }

    static string Compose(string directory, string name, GameObject ragdoll, GameObject inertial, Action<ReactionsDemo> configure)
    {
        var subPath = directory + name + "Sub.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(subPath) == null)
        {
            var subScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Place(ragdoll, subScene, new Vector3(-1f, 0f, 0f));
            Place(inertial, subScene, new Vector3(1.4f, 0f, 0f));
            EditorSceneManager.SaveScene(subScene, subPath);
        }
        var main = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        foreach (var root in main.GetRootGameObjects())
        {
            if (root.TryGetComponent(out Light light) && light.type == LightType.Directional)
                root.transform.rotation = Quaternion.Euler(48f, 155f, 0f);
            if (root.name == "Main Camera")
            {
                root.transform.position = new Vector3(0.2f, 1.25f, 5.4f);
                root.transform.rotation = Quaternion.LookRotation(new Vector3(0.2f, 0.95f, 0f) - root.transform.position);
                root.GetComponent<Camera>().fieldOfView = 38f;
            }
        }
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.localScale = new Vector3(2f, 1f, 2f);
        UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
        var materialPath = directory + "Floor.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.SetColor("_BaseColor", new Color(0.33f, 0.36f, 0.4f));
            AssetDatabase.CreateAsset(material, materialPath);
        }
        floor.GetComponent<MeshRenderer>().sharedMaterial = material;
        var holder = new GameObject("Subscene");
        var sub = holder.AddComponent<SubScene>();
        sub.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(subPath);
        sub.AutoLoadScene = true;
        var demo = new GameObject("Reactions Demo").AddComponent<ReactionsDemo>();
        configure(demo);
        EditorSceneManager.SaveScene(main, directory + name + ".unity");
        return "built " + main.path;
    }

    static GameObject MakeUalPrefab(string directory, GameObject model, string name, bool ragdoll)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        instance.name = name;
        var rig = CharacterSetup.Configure(instance);
        var extra = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL2_Standard.fbx");
        if (extra != null)
            rig.AnimationLibraries.Add(extra);
        rig.Engine = Engine.Cpu;
        var clips = AnimationDiscovery.Clips(rig);
        rig.Autoplay = clips.Find(clip => clip.name == "Idle_Loop");
        rig.Inertialize = true;
        rig.FootIK = !ragdoll;
        if (ragdoll)
        {
            var authoring = instance.AddComponent<RagdollAuthoring>();
            WireUalGetUp(rig, authoring);
        }
        var saved = PrefabUtility.SaveAsPrefabAsset(instance, directory + name + ".prefab");
        UnityEngine.Object.DestroyImmediate(instance);
        return saved;
    }

    static void EnsureUalGetUp(string prefabPath)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
            return;
        var contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var rig = contents.GetComponent<RigAuthoring>();
            var ragdoll = contents.GetComponent<RagdollAuthoring>();
            if (rig == null || ragdoll == null)
                return;
            var changed = false;
            var extra = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL2_Standard.fbx");
            if (extra != null && !rig.AnimationLibraries.Contains(extra))
            {
                rig.AnimationLibraries.Add(extra);
                changed = true;
            }
            if (!rig.Inertialize)
            {
                rig.Inertialize = true;
                changed = true;
            }
            if (WireUalGetUp(rig, ragdoll))
                changed = true;
            if (changed)
                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    static bool WireUalGetUp(RigAuthoring rig, RagdollAuthoring ragdoll)
    {
        var clips = AnimationDiscovery.Clips(rig);
        var layToIdle = clips.Find(clip => clip.name == "LayToIdle");
        var idle = clips.Find(clip => clip.name == "Idle_Loop");
        var changed = false;
        if (ragdoll.GetUpFromBack == null && layToIdle != null)
        {
            ragdoll.GetUpFromBack = layToIdle;
            changed = true;
        }
        if (ragdoll.StandAfterGetUp == null && idle != null)
        {
            ragdoll.StandAfterGetUp = idle;
            changed = true;
        }
        return changed;
    }

    static GameObject MakePrefab(string directory, GameObject source, string name, AvatarMask upper, bool ragdoll)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        instance.name = name;
        var rig = CharacterSetup.Configure(instance);
        rig.Masks = new List<AvatarMask> { upper };
        rig.InPlace = true;
        rig.Inertialize = true;
        rig.FootIK = !ragdoll;
        if (ragdoll)
            instance.AddComponent<RagdollAuthoring>();
        var path = directory + name + ".prefab";
        var asset = PrefabUtility.SaveAsPrefabAsset(instance, path);
        UnityEngine.Object.DestroyImmediate(instance);
        return asset;
    }

    static void Place(GameObject prefab, UnityEngine.SceneManagement.Scene scene, Vector3 position)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.transform.position = position;
        if (go.GetComponent<RagdollAuthoring>() == null)
        {
            var ik = go.AddComponent<SA.IK.IKAuthoring>();
            ik.HeadTarget = Target(go.name + " Head Target", position + new Vector3(0f, 1.7f, 2f), new Vector3(0.6f, 0.1f, 0f));
            ik.HeadAngle = 45f;
            ik.ReachTargets = new List<SA.IK.LimbTarget>
            {
                new SA.IK.LimbTarget { Limb = SA.IK.Limb.LeftArm, Target = Target(go.name + " Hand Target", position + new Vector3(-0.6f, 1.1f, 0.5f), new Vector3(0.1f, 0.15f, 0.1f)), Weight = 0.8f }
            };
        }
    }

    static Transform Target(string name, Vector3 position, Vector3 range)
    {
        var target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        target.name = name;
        target.transform.position = position;
        target.transform.localScale = Vector3.one * 0.06f;
        UnityEngine.Object.DestroyImmediate(target.GetComponent<Collider>());
        var motion = target.AddComponent<SA.IK.IKTargetMotionAuthoring>();
        motion.Range = range;
        return target.transform;
    }
}
