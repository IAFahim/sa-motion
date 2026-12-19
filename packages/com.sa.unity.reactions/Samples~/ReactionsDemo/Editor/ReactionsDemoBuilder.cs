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
    const string KyleMissing = "Robot Kyle is not in this project (" + Source + " and " + UpperBodyMask + "), so this built the Humanoid Clips version instead. Add those two assets and choose this menu again to build the Kyle version.";

    [MenuItem("Tools/SA/Build Reactions Demo")]
    static void OpenKyle() => OpenOrBuild("ReactionsDemo", Build);

    [MenuItem("Tools/SA/Build Reactions Demo (UAL)")]
    static void OpenUal() => OpenOrBuild("ReactionsDemoUAL", BuildUal);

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
        var built = AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null ? path : Directory + "ReactionsDemoUAL.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(built) != null && EditorSceneManager.GetActiveScene().path != built)
            EditorSceneManager.OpenScene(built);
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
        {
            var ual = BuildUal();
            return ual.StartsWith("built ", StringComparison.Ordinal) ? KyleMissing + " " + ual : ual;
        }
        EnsureFolder();
        var ragdoll = AssetDatabase.LoadAssetAtPath<GameObject>(Directory + "Kyle Ragdoll.prefab") ?? MakePrefab(source, "Kyle Ragdoll", upper, true);
        var inertial = AssetDatabase.LoadAssetAtPath<GameObject>(Directory + "Kyle Inertial.prefab") ?? MakePrefab(source, "Kyle Inertial", upper, false);
        return Compose(name, ragdoll, inertial, _ => { });
    }

    public static string BuildUal()
    {
        const string name = "ReactionsDemoUAL";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Directory + name + ".unity") != null)
            return "built " + Directory + name + ".unity";
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL1_Standard.fbx");
        if (model == null)
            return "Install the Humanoid Clips package, then choose Build Reactions Demo (UAL).";
        EnsureFolder();
        var ragdoll = AssetDatabase.LoadAssetAtPath<GameObject>(Directory + "UAL Ragdoll.prefab") ?? MakeUalPrefab(model, "UAL Ragdoll", true);
        var inertial = AssetDatabase.LoadAssetAtPath<GameObject>(Directory + "UAL Inertial.prefab") ?? MakeUalPrefab(model, "UAL Inertial", false);
        return Compose(name, ragdoll, inertial, demo =>
        {
            demo.IdleName = "Idle_Loop";
            demo.LocomotionNames = UalLocomotion;
            demo.AdditiveName = "";
            demo.UseMasks = false;
        });
    }

    static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/ReactionsDemo"))
            AssetDatabase.CreateFolder("Assets", "ReactionsDemo");
    }

    static string Compose(string name, GameObject ragdoll, GameObject inertial, Action<ReactionsDemo> configure)
    {
        var subPath = Directory + name + "Sub.unity";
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
        var materialPath = Directory + "Floor.mat";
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
        EditorSceneManager.SaveScene(main, Directory + name + ".unity");
        return "built " + main.path;
    }

    static GameObject MakeUalPrefab(GameObject model, string name, bool ragdoll)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        instance.name = name;
        var rig = CharacterSetup.Configure(instance);
        var extra = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL2_Standard.fbx");
        if (extra != null)
            rig.AnimationLibraries.Add(extra);
        rig.Engine = Engine.Cpu;
        rig.Autoplay = AnimationDiscovery.Clips(rig).Find(clip => clip.name == "Idle_Loop");
        rig.Inertialize = true;
        rig.FootIK = !ragdoll;
        if (ragdoll)
            instance.AddComponent<RagdollAuthoring>();
        var saved = PrefabUtility.SaveAsPrefabAsset(instance, Directory + name + ".prefab");
        UnityEngine.Object.DestroyImmediate(instance);
        return saved;
    }

    static GameObject MakePrefab(GameObject source, string name, AvatarMask upper, bool ragdoll)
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
        var path = Directory + name + ".prefab";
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
