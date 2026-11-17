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

        [TestCase("Assets/Resources/Units/Tank.prefab", "Units/Tank")]
        [TestCase("Assets/Game/Resources/Tank.prefab", "Tank")]
        [TestCase("Packages/com.example.game/Runtime/Resources/A/B.prefab", "A/B")]
        [TestCase("Assets/Game/Resources/Outer/Resources/Tank.prefab", "Tank")]
        public void PrefabsInPlayerResourcesHaveTheirLoadPath(string assetPath, string resourcesPath)
        {
            Assert.That(PrefabRegistryCollector.IsInPlayerResources(assetPath), Is.True);
            Assert.That(PrefabRegistryCollector.GetResourcesPath(assetPath), Is.EqualTo(resourcesPath));
        }

        [TestCase("Assets/Editor/Resources/Tank.prefab")]
        [TestCase("Assets/Game/Editor/Tools/Resources/Tank.prefab")]
        [TestCase("Assets/Prefabs/Tank.prefab")]
        [TestCase("Assets/Resources.prefab")]
        [TestCase("Library/Resources/Tank.prefab")]
        public void PrefabsOutsidePlayerResourcesHaveNoLoadPath(string assetPath)
        {
            Assert.That(PrefabRegistryCollector.IsInPlayerResources(assetPath), Is.False);
            Assert.That(PrefabRegistryCollector.GetResourcesPath(assetPath), Is.Empty);
        }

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
                Assert.That(spawnableEntry.resourcesPath, Is.Empty);
                Assert.That(spawnableEntry.guid, Is.EqualTo(AssetDatabase.AssetPathToGUID(spawnable)));
                Assert.That(TryCreateEntry(nestedInResources, out var nestedEntry), Is.True);
                Assert.That(nestedEntry.resourcesPath, Is.EqualTo("Units/Nested"));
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
            _ = PrefabRegistryCollector.RescanAll();

            Assert.That(PrefabRegistryCollector.RescanAll(), Is.False);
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
