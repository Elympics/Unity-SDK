#nullable enable

using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Elympics.Editor.Tests
{
    [Category("PrefabRegistry")]
    public class TestPrefabRegistryCollector
    {
        private const string TempFolder = "Assets/ElympicsPrefabRegistryTestTemp";
        private const string SdkPrefabGuid = "f96262bc694c229408688203398b88ed";

        [TestCase("Assets/Resources/Units/Tank.prefab")]
        [TestCase("Assets/Game/Resources/Tank.prefab")]
        [TestCase("Packages/com.example.game/Runtime/Resources/A/B.prefab")]
        [TestCase("Assets/Game/Resources/Outer/Resources/Tank.prefab")]
        public void PrefabsInPlayerResourcesAreDetected(string assetPath) =>
            Assert.That(PrefabRegistryCollector.IsInPlayerResources(assetPath), Is.True);

        [TestCase("Assets/Editor/Resources/Tank.prefab")]
        [TestCase("Assets/Game/Editor/Tools/Resources/Tank.prefab")]
        [TestCase("Assets/Prefabs/Tank.prefab")]
        [TestCase("Assets/Resources.prefab")]
        [TestCase("Library/Resources/Tank.prefab")]
        public void PrefabsOutsidePlayerResourcesAreNotDetected(string assetPath) =>
            Assert.That(PrefabRegistryCollector.IsInPlayerResources(assetPath), Is.False);

        [Test]
        public void EmptyRegistryHashIsTheDefaultHash() =>
            Assert.That(PrefabRegistryCollector.ComputeHash(System.Array.Empty<string>()), Is.EqualTo(default(Hash128)));

        [Test]
        public void HashDependsOnGuidsAndTheirOrder()
        {
            var hash = PrefabRegistryCollector.ComputeHash(new[] { "0a", "0b" });

            Assert.That(PrefabRegistryCollector.ComputeHash(new[] { "0a", "0b" }), Is.EqualTo(hash));
            Assert.That(PrefabRegistryCollector.ComputeHash(new[] { "0b", "0a" }), Is.Not.EqualTo(hash));
            Assert.That(PrefabRegistryCollector.ComputeHash(new[] { "0a" }), Is.Not.EqualTo(hash));
        }

        [Test]
        public void EntryRuleRegistersInstantiableAndNetworkedResourcesPrefabsOnly()
        {
            try
            {
                var instantiable = CreatePrefab("Instantiable.prefab", true, false);
                var notInstantiable = CreatePrefab("NotInstantiable.prefab", false, false);
                var nestedInResources = CreatePrefab("Resources/Units/Nested.prefab", false, true);
                var plainInResources = CreatePrefab("Resources/Plain.prefab", null, false);
                var inEditorResources = CreatePrefab("Editor/Resources/InEditor.prefab", false, false);

                Assert.That(TryCreateEntry(instantiable, out var instantiableEntry), Is.True);
                Assert.That(instantiableEntry.guid, Is.EqualTo(AssetDatabase.AssetPathToGUID(instantiable)));
                Assert.That(instantiableEntry.prefab, Is.SameAs(AssetDatabase.LoadAssetAtPath<GameObject>(instantiable)));
                Assert.That(TryCreateEntry(nestedInResources, out _), Is.True);
                Assert.That(TryCreateEntry(notInstantiable, out _), Is.False);
                Assert.That(TryCreateEntry(plainInResources, out _), Is.False);
                Assert.That(TryCreateEntry(inEditorResources, out _), Is.False);
            }
            finally
            {
                _ = AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        [Test]
        public void SdkPrefabIsNotRegistered()
        {
            var path = AssetDatabase.GUIDToAssetPath(SdkPrefabGuid);
            Assume.That(path, Does.StartWith("Packages/com.daftmobile.elympics/"));
            Assume.That(AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentInChildren<ElympicsBehaviour>(true), Is.Not.Null);

            Assert.That(TryCreateEntry(path, out _), Is.False);
        }

        [Test]
        public void MovingAPrefabOutOfResourcesKeepsItRegistered() =>
            AssertMoveKeepsPrefabRegistered($"{TempFolder}/Resources/Units/Moved.prefab", $"{TempFolder}/Moved.prefab", $"{TempFolder}/Moved.prefab");

        [Test]
        public void RenamingAResourcesFolderKeepsItsPrefabsRegistered() =>
            AssertMoveKeepsPrefabRegistered($"{TempFolder}/Resources", $"{TempFolder}/Content", $"{TempFolder}/Content/Units/Moved.prefab");

        private static void AssertMoveKeepsPrefabRegistered(string moveFrom, string moveTo, string newPrefabPath)
        {
            var registryExisted = PrefabRegistryCollector.LoadRegistry() != null;
            try
            {
                var oldPath = CreatePrefab("Resources/Units/Moved.prefab", false, false);
                var guid = AssetDatabase.AssetPathToGUID(oldPath);
                _ = PrefabRegistryCollector.RescanAll(out var registry);
                Assert.That(registry!.Entries.Select(entry => entry.guid), Does.Contain(guid));

                Assert.That(AssetDatabase.MoveAsset(moveFrom, moveTo), Is.Empty);
                _ = PrefabRegistryCollector.Update(new[] { oldPath, newPrefabPath });

                Assert.That(TryCreateEntry(newPrefabPath, out _), Is.True);
                Assert.That(PrefabRegistryCollector.LoadRegistry()!.Entries.Select(entry => entry.guid), Does.Contain(guid));
            }
            finally
            {
                _ = AssetDatabase.DeleteAsset(TempFolder);
                if (registryExisted)
                    _ = PrefabRegistryCollector.RescanAll(out _);
                else
                    _ = AssetDatabase.DeleteAsset(PrefabRegistryCollector.RegistryAssetPath);
            }
        }

        [Test]
        public void MovingAPrefabWithOnlyAChildBehaviourOutOfResourcesWarns()
        {
            try
            {
                var oldPath = CreatePrefab("Resources/Nested.prefab", null, true);
                var newPath = $"{TempFolder}/Nested.prefab";
                Assert.That(AssetDatabase.MoveAsset(oldPath, newPath), Is.Empty);
                LogAssert.Expect(LogType.Warning, new Regex("Nested.prefab was moved out of Resources.*Fix: add an ElympicsBehaviour to the root"));

                _ = PrefabRegistryCollector.Update(new[] { oldPath, newPath });

                Assert.That(TryCreateEntry(newPath, out _), Is.False);
            }
            finally
            {
                _ = AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        [Test]
        public void RescanWritesTheRegistryOnlyWhenItChanges()
        {
            var registryExisted = PrefabRegistryCollector.LoadRegistry() != null;
            try
            {
                _ = PrefabRegistryCollector.RescanAll(out _);
                _ = CreatePrefab("Instantiable.prefab", true, false);

                Assert.That(PrefabRegistryCollector.RescanAll(out _), Is.True);
                Assert.That(PrefabRegistryCollector.RescanAll(out _), Is.False);
            }
            finally
            {
                _ = AssetDatabase.DeleteAsset(TempFolder);
                if (registryExisted)
                    _ = PrefabRegistryCollector.RescanAll(out _);
                else
                    _ = AssetDatabase.DeleteAsset(PrefabRegistryCollector.RegistryAssetPath);
            }
        }

        [Test]
        public void PrefabsWithTheSameIdAreReported()
        {
            var first = new ElympicsPrefabRegistry.Entry("72a1b3c4000000000000000000000000", null!);
            var sameId = new ElympicsPrefabRegistry.Entry("f2a1b3c4d5e6f708192a3b4c5d6e7f80", null!);
            var otherId = new ElympicsPrefabRegistry.Entry("5b0c2a4e9f6d4c1e8a7b3d2f1e0c9b8a", null!);

            Assert.That(PrefabRegistryCollector.FindIdCollision(new[] { first, otherId }), Is.Null);
            StringAssert.Contains("same prefab ID", PrefabRegistryCollector.FindIdCollision(new[] { first, otherId, sameId }));
        }

        [Test]
        public void UnregisteredPrefabAssetThrowsWithTheInstantiableFix()
        {
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CreatePrefab("NotInstantiable.prefab", false, false));

                var exception = Assert.Throws<ElympicsException>(() => new PrefabRegistryLookup(registry).GetId(prefab));

                StringAssert.Contains("Fix: enable Instantiable", exception.Message);
            }
            finally
            {
                Object.DestroyImmediate(registry);
                _ = AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RemovingTheRegistryAssetForcesAFullRescanAndKeepsMovedPrefabsQueued(bool deleted)
        {
            const string movedPrefabPath = "Assets/Units/Tank.prefab";
            var registryPaths = new[] { PrefabRegistryCollector.RegistryAssetPath };
            var movedAssets = deleted ? new[] { movedPrefabPath } : new[] { "Assets/Registry.asset", movedPrefabPath };
            var movedFromAssetPaths = deleted
                ? new[] { "Assets/Resources/Units/Tank.prefab" }
                : new[] { PrefabRegistryCollector.RegistryAssetPath, "Assets/Resources/Units/Tank.prefab" };
            var none = System.Array.Empty<string>();
            var scannedVersion = SessionState.GetInt(PrefabRegistryCollector.ScannedVersionKey, 0);
            var movedOutOfResources = SessionState.GetString(PrefabRegistryCollector.MovedOutOfResourcesKey, string.Empty);
            var pendingPaths = SessionState.GetString(PrefabRegistryCollector.PendingPathsKey, string.Empty);
            try
            {
                SessionState.SetInt(PrefabRegistryCollector.ScannedVersionKey, PrefabRegistryCollector.CollectorVersion);

                PrefabRegistryPostprocessor.OnAssetsChanged(none, deleted ? registryPaths : none, movedAssets, movedFromAssetPaths);

                Assert.That(SessionState.GetInt(PrefabRegistryCollector.ScannedVersionKey, 0), Is.Zero);
                Assert.That(SessionState.GetString(PrefabRegistryCollector.MovedOutOfResourcesKey, string.Empty).Split('\n'), Does.Contain(movedPrefabPath));
            }
            finally
            {
                SessionState.SetInt(PrefabRegistryCollector.ScannedVersionKey, scannedVersion);
                SessionState.SetString(PrefabRegistryCollector.MovedOutOfResourcesKey, movedOutOfResources);
                SessionState.SetString(PrefabRegistryCollector.PendingPathsKey, pendingPaths);
            }
        }

        private static bool TryCreateEntry(string path, out ElympicsPrefabRegistry.Entry entry) =>
            PrefabRegistryCollector.TryCreateEntry(path, AssetDatabase.AssetPathToGUID(path), out entry);

        /// <param name="rootInstantiable">Instantiable of the root's ElympicsBehaviour, or null for a root without one.</param>
        /// <param name="childBehaviour">Whether a child gets an ElympicsBehaviour.</param>
        private static string CreatePrefab(string relativePath, bool? rootInstantiable, bool childBehaviour)
        {
            var path = $"{TempFolder}/{relativePath}";
            _ = System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var root = new GameObject(System.IO.Path.GetFileNameWithoutExtension(path));
            try
            {
                if (rootInstantiable.HasValue)
                    root.AddComponent<ElympicsBehaviour>().instantiable = rootInstantiable.Value;
                if (childBehaviour)
                {
                    var child = new GameObject("Child");
                    child.transform.SetParent(root.transform);
                    _ = child.AddComponent<ElympicsBehaviour>();
                }
                _ = PrefabUtility.SaveAsPrefabAsset(root, path);
                return path;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
