#nullable enable

using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Elympics.Editor.Tests
{
    [Category("PrefabRegistry")]
    public class TestPrefabRegistryCollector
    {
        private const string TempFolder = "Assets/ElympicsPrefabRegistryTestTemp";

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
        public void EntryRuleRegistersSpawnableAndNetworkedResourcesPrefabsOnly()
        {
            try
            {
                var spawnable = CreatePrefab("Spawnable.prefab", true, false);
                var notSpawnable = CreatePrefab("NotSpawnable.prefab", false, false);
                var nestedInResources = CreatePrefab("Resources/Units/Nested.prefab", false, true);
                var plainInResources = CreatePrefab("Resources/Plain.prefab", null, false);
                var inEditorResources = CreatePrefab("Editor/Resources/InEditor.prefab", false, false);

                Assert.That(TryCreateEntry(spawnable, out var spawnableEntry), Is.True);
                Assert.That(spawnableEntry.guid, Is.EqualTo(AssetDatabase.AssetPathToGUID(spawnable)));
                Assert.That(spawnableEntry.prefab, Is.SameAs(AssetDatabase.LoadAssetAtPath<GameObject>(spawnable)));
                Assert.That(TryCreateEntry(nestedInResources, out _), Is.True);
                Assert.That(TryCreateEntry(notSpawnable, out _), Is.False);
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
            var path = AssetDatabase.GUIDToAssetPath(PrefabRegistryCollector.SdkPrefabGuid);
            Assume.That(AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentInChildren<ElympicsBehaviour>(true), Is.Not.Null);

            Assert.That(TryCreateEntry(path, out _), Is.False);
        }

        [Test]
        public void RescanWritesTheRegistryOnlyWhenItChanges()
        {
            var registryExisted = PrefabRegistryCollector.LoadRegistry() != null;
            try
            {
                _ = PrefabRegistryCollector.RescanAll();
                _ = CreatePrefab("Spawnable.prefab", true, false);

                Assert.That(PrefabRegistryCollector.RescanAll(), Is.True);
                Assert.That(PrefabRegistryCollector.RescanAll(), Is.False);
            }
            finally
            {
                _ = AssetDatabase.DeleteAsset(TempFolder);
                if (registryExisted)
                    _ = PrefabRegistryCollector.RescanAll();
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
        public void UnregisteredPrefabAssetThrowsWithTheSpawnableFix()
        {
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CreatePrefab("NotSpawnable.prefab", false, false));

                var exception = Assert.Throws<ElympicsException>(() => new PrefabRegistryLookup(registry).GetId(prefab));

                StringAssert.Contains("Fix: enable Spawnable", exception.Message);
            }
            finally
            {
                Object.DestroyImmediate(registry);
                _ = AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RemovingTheRegistryAssetForcesAFullRescan(bool deleted)
        {
            var registryPaths = new[] { PrefabRegistryCollector.RegistryAssetPath };
            var none = System.Array.Empty<string>();
            var scannedVersion = SessionState.GetInt(PrefabRegistryCollector.ScannedVersionKey, 0);
            try
            {
                SessionState.SetInt(PrefabRegistryCollector.ScannedVersionKey, PrefabRegistryCollector.CollectorVersion);

                PrefabRegistryCollector.OnAssetsChanged(none, deleted ? registryPaths : none, none, deleted ? none : registryPaths);

                Assert.That(SessionState.GetInt(PrefabRegistryCollector.ScannedVersionKey, 0), Is.Zero);
            }
            finally
            {
                SessionState.SetInt(PrefabRegistryCollector.ScannedVersionKey, scannedVersion);
            }
        }

        private static bool TryCreateEntry(string path, out ElympicsPrefabRegistry.Entry entry) =>
            PrefabRegistryCollector.TryCreateEntry(path, AssetDatabase.AssetPathToGUID(path), out entry);

        /// <param name="rootSpawnable">Spawnable of the root's ElympicsBehaviour, or null for a root without one.</param>
        /// <param name="childBehaviour">Whether a child gets an ElympicsBehaviour.</param>
        private static string CreatePrefab(string relativePath, bool? rootSpawnable, bool childBehaviour)
        {
            var path = $"{TempFolder}/{relativePath}";
            _ = System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var root = new GameObject(System.IO.Path.GetFileNameWithoutExtension(path));
            try
            {
                if (rootSpawnable.HasValue)
                    root.AddComponent<ElympicsBehaviour>().spawnable = rootSpawnable.Value;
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
