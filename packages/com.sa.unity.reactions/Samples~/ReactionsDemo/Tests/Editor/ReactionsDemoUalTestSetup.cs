using System;
using System.IO;
using NUnit.Framework;
using SA.Reactions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SA.Reactions.Samples.Tests.Editor
{
    public class ReactionsDemoUalTestSetup : IPrebuildSetup, IPostBuildCleanup
    {
        internal const string ScratchKey = "SA.Reactions.Samples.GetUp.ScratchFolder";
        const string ScratchPrefix = "Assets/_SAReactionsDemoTest-";
        const string SceneName = "/ReactionsDemoUAL.unity";

        internal static string CreateScratch()
        {
            var guid = AssetDatabase.CreateFolder("Assets", "_SAReactionsDemoTest-" + Guid.NewGuid().ToString("N"));
            return string.IsNullOrEmpty(guid) ? throw new InvalidOperationException("Could not create the demo test folder.") : guid;
        }

        static string ScratchPath(string guid)
        {
            if (string.IsNullOrEmpty(guid))
                return "";
            var path = AssetDatabase.GUIDToAssetPath(guid);
            return !string.IsNullOrEmpty(path) && path.StartsWith(ScratchPrefix, StringComparison.Ordinal)
                && Guid.TryParseExact(path.Substring(ScratchPrefix.Length), "N", out _) ? path : "";
        }

        internal static void DeleteScratch(string guid)
        {
            var path = ScratchPath(guid);
            if (string.IsNullOrEmpty(path) || !AssetDatabase.IsValidFolder(path))
                return;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene.path.StartsWith(path + "/", StringComparison.Ordinal))
                    return;
            }
            AssetDatabase.DeleteAsset(path);
        }

        public void Setup()
        {
            var cached = SessionState.GetString(ScratchKey, "");
            var previous = ScratchPath(cached);
            if (!string.IsNullOrEmpty(previous) && AssetDatabase.LoadAssetAtPath<SceneAsset>(previous + SceneName) != null)
                return;
            DeleteScratch(cached);
            var guid = CreateScratch();
            SessionState.SetString(ScratchKey, guid);
            try
            {
                var result = ReactionsDemoBuilder.BuildUal(AssetDatabase.GUIDToAssetPath(guid) + "/");
                if (!result.StartsWith("built ", StringComparison.Ordinal))
                    throw new InvalidOperationException("SA: PlayMode setup failed: " + result);
            }
            catch
            {
                Cleanup();
                throw;
            }
        }

        public void Cleanup()
        {
            var guid = SessionState.GetString(ScratchKey, "");
            SessionState.EraseString(ScratchKey);
            DeleteScratch(guid);
        }
    }

    public class ReactionsDemoBuilderEditModeTests
    {
        [Test]
        public void BuildUalWiresLayToIdleAndIdleLoopOnNewAndExistingPrefabs()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.humanoid.clips/Models/UAL1_Standard.fbx");
            if (model == null)
                Assert.Ignore("Humanoid Clips package is not installed.");
            var guid = ReactionsDemoUalTestSetup.CreateScratch();
            var folder = AssetDatabase.GUIDToAssetPath(guid);
            try
            {
                var built = ReactionsDemoBuilder.BuildUal(folder + "/");
                Assert.AreEqual("built " + folder + "/ReactionsDemoUAL.unity", built);
                var prefabPath = folder + "/UAL Ragdoll.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Assert.IsNotNull(prefab);
                var ragdoll = prefab.GetComponent<RagdollAuthoring>();
                Assert.IsNotNull(ragdoll);
                Assert.IsNotNull(ragdoll.GetUpFromBack);
                Assert.AreEqual("LayToIdle", ragdoll.GetUpFromBack.name);
                Assert.IsFalse(ragdoll.GetUpFromBack.isLooping);
                Assert.IsNotNull(ragdoll.StandAfterGetUp);
                Assert.AreEqual("Idle_Loop", ragdoll.StandAfterGetUp.name);
                Assert.IsTrue(ragdoll.StandAfterGetUp.isLooping);

                var contents = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    var edit = contents.GetComponent<RagdollAuthoring>();
                    edit.GetUpFromBack = null;
                    edit.StandAfterGetUp = null;
                    PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }

                var rebuilt = ReactionsDemoBuilder.BuildUal(folder + "/");
                Assert.AreEqual("built " + folder + "/ReactionsDemoUAL.unity", rebuilt);
                var upgraded = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath).GetComponent<RagdollAuthoring>();
                Assert.IsNotNull(upgraded.GetUpFromBack);
                Assert.AreEqual("LayToIdle", upgraded.GetUpFromBack.name);
                Assert.IsNotNull(upgraded.StandAfterGetUp);
                Assert.AreEqual("Idle_Loop", upgraded.StandAfterGetUp.name);
            }
            finally
            {
                ReactionsDemoUalTestSetup.DeleteScratch(guid);
            }
        }

        [Test]
        public void ScratchBuildAndPrebuildPreserveDirtyOpenScenesAndLiveActiveHandle()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.humanoid.clips/Models/UAL1_Standard.fbx") == null)
                Assert.Ignore("Humanoid Clips package is not installed.");
            var original = SceneManager.GetActiveScene();
            var saved = default(Scene);
            var untitled = default(Scene);
            var guid = ReactionsDemoUalTestSetup.CreateScratch();
            var folder = AssetDatabase.GUIDToAssetPath(guid);
            var key = ReactionsDemoUalTestSetup.ScratchKey;
            var previousFixture = SessionState.GetString(key, "");
            var setup = new ReactionsDemoUalTestSetup();
            var setupStarted = false;
            try
            {
                saved = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                Assert.IsTrue(SceneManager.SetActiveScene(saved));
                var savedObject = new GameObject("Saved sentinel");
                Assert.AreEqual(saved, savedObject.scene);
                var path = folder + "/SavedSentinel.unity";
                Assert.IsTrue(EditorSceneManager.SaveScene(saved, path));
                var diskPath = Path.Combine(Path.GetDirectoryName(Application.dataPath), path);
                var bytes = File.ReadAllBytes(diskPath);
                var savedPosition = new Vector3(7f, 8f, 9f);
                savedObject.transform.position = savedPosition;
                Assert.IsTrue(EditorSceneManager.MarkSceneDirty(saved));

                untitled = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                Assert.IsTrue(SceneManager.SetActiveScene(untitled));
                var untitledObject = new GameObject("Untitled sentinel");
                Assert.AreEqual(untitled, untitledObject.scene);
                var unsavedPosition = new Vector3(3f, 4f, 5f);
                untitledObject.transform.position = unsavedPosition;
                Assert.IsTrue(EditorSceneManager.MarkSceneDirty(untitled));
                var before = OpenScenes();

                Assert.That(ReactionsDemoBuilder.BuildUal(folder + "/Direct/"), Does.StartWith("built "));
                VerifyPreserved();

                SessionState.EraseString(key);
                setupStarted = true;
                setup.Setup();
                VerifyPreserved();

                void VerifyPreserved()
                {
                    CollectionAssert.AreEqual(before, OpenScenes());
                    Assert.AreEqual(untitled, SceneManager.GetActiveScene());
                    Assert.IsTrue(saved.isLoaded && saved.isDirty);
                    Assert.IsTrue(untitled.isLoaded && untitled.isDirty);
                    Assert.AreEqual(path, saved.path);
                    Assert.IsEmpty(untitled.path);
                    Assert.AreEqual(savedPosition, savedObject.transform.position);
                    Assert.AreEqual(unsavedPosition, untitledObject.transform.position);
                    CollectionAssert.AreEqual(bytes, File.ReadAllBytes(diskPath), "The open dirty saved scene was written.");
                }
            }
            finally
            {
                if (setupStarted)
                {
                    setup.Cleanup();
                    SessionState.SetString(key, previousFixture);
                }
                if (original.IsValid() && original.isLoaded)
                    SceneManager.SetActiveScene(original);
                if (untitled.IsValid() && untitled.isLoaded)
                    EditorSceneManager.CloseScene(untitled, true);
                if (saved.IsValid() && saved.isLoaded)
                    EditorSceneManager.CloseScene(saved, true);
                ReactionsDemoUalTestSetup.DeleteScratch(guid);
            }
        }

        static Scene[] OpenScenes()
        {
            var scenes = new Scene[SceneManager.sceneCount];
            for (var i = 0; i < scenes.Length; i++)
                scenes[i] = SceneManager.GetSceneAt(i);
            return scenes;
        }

    }
}
