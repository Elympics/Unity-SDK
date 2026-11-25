using NUnit.Framework;
using UnityEditor;

namespace Elympics.Editor.Tests
{
    public class TestDeveloperAccountPrefsCleanup
    {
        private static readonly string[] TestKeys = { "Elympics.Tests.Cleanup.A", "Elympics.Tests.Cleanup.B" };

        private static readonly string[] TestMarkers = { "Elympics.Tests.Cleanup.MarkerA", "Elympics.Tests.Cleanup.MarkerB" };

        [TearDown]
        public void TearDown()
        {
            DeveloperAccountPrefsCleanup.DeleteKeys(TestKeys);
            DeveloperAccountPrefsCleanup.DeleteKeys(TestMarkers);
        }

        [Test]
        public void StoredKeysAreDeletedAndOthersAreKept()
        {
            EditorPrefs.SetString(TestKeys[0], "secret");
            EditorPrefs.SetBool(TestKeys[1], true);
            const string keptKey = "Elympics.Tests.Cleanup.Kept";
            EditorPrefs.SetString(keptKey, "kept");
            try
            {
                DeveloperAccountPrefsCleanup.DeleteKeys(TestKeys);

                Assert.That(EditorPrefs.HasKey(TestKeys[0]), Is.False);
                Assert.That(EditorPrefs.HasKey(TestKeys[1]), Is.False);
                Assert.That(EditorPrefs.GetString(keptKey), Is.EqualTo("kept"));
            }
            finally
            {
                EditorPrefs.DeleteKey(keptKey);
            }
        }

        [Test]
        public void GenericKeysSurviveWithoutAMarker()
        {
            EditorPrefs.SetString(TestKeys[0], "other tool");

            var wasDeleted = DeveloperAccountPrefsCleanup.DeleteKeysIfMarked(TestMarkers, TestKeys);

            Assert.That(wasDeleted, Is.False);
            Assert.That(EditorPrefs.GetString(TestKeys[0]), Is.EqualTo("other tool"));
        }

        [Test]
        public void KeysAndMarkersAreDeletedWhenAMarkerIsPresent()
        {
            EditorPrefs.SetString(TestKeys[0], "secret");
            EditorPrefs.SetBool(TestMarkers[1], true);

            var wasDeleted = DeveloperAccountPrefsCleanup.DeleteKeysIfMarked(TestMarkers, TestKeys);

            Assert.That(wasDeleted, Is.True);
            Assert.That(EditorPrefs.HasKey(TestKeys[0]), Is.False);
            Assert.That(EditorPrefs.HasKey(TestMarkers[1]), Is.False);
        }

        [Test]
        public void TheLoginMarkersAreIsLoginAndAuthTokenExp() =>
            Assert.That(DeveloperAccountPrefsCleanup.Markers, Is.EquivalentTo(new[] { "IsLogin", "AuthTokenExp" }));

        [Test]
        public void DeletingMissingKeysIsHarmless() => Assert.DoesNotThrow(() => DeveloperAccountPrefsCleanup.DeleteKeys(TestKeys));

        [Test]
        public void TheLoginAndTrustedHostKeysAreCovered() =>
            Assert.That(DeveloperAccountPrefsCleanup.Keys, Is.SupersetOf(new[]
            {
                "Username", "Password", "RefreshToken", "AuthToken", "AuthTokenExp", "IsLogin", "Elympics/TrustedCustomApiHost",
            }));
    }
}
