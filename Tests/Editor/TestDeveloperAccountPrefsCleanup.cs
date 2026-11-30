using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Elympics.Editor.Tests
{
    public class TestDeveloperAccountPrefsCleanup
    {
        private readonly Dictionary<string, bool> _prefs = new();
        private Func<string, bool> _originalHasKey;
        private Action<string> _originalDeleteKey;
        private Func<string, bool> _originalGetBool;
        private Action<string, bool> _originalSetBool;

        [SetUp]
        public void SetUp()
        {
            _prefs.Clear();
            _originalHasKey = DeveloperAccountPrefsCleanup.HasKey;
            _originalDeleteKey = DeveloperAccountPrefsCleanup.DeleteKey;
            _originalGetBool = DeveloperAccountPrefsCleanup.GetBool;
            _originalSetBool = DeveloperAccountPrefsCleanup.SetBool;
            DeveloperAccountPrefsCleanup.HasKey = key => _prefs.ContainsKey(key);
            DeveloperAccountPrefsCleanup.DeleteKey = key => _prefs.Remove(key);
            DeveloperAccountPrefsCleanup.GetBool = key => _prefs.TryGetValue(key, out var value) && value;
            DeveloperAccountPrefsCleanup.SetBool = (key, value) => _prefs[key] = value;
        }

        [TearDown]
        public void TearDown()
        {
            DeveloperAccountPrefsCleanup.HasKey = _originalHasKey;
            DeveloperAccountPrefsCleanup.DeleteKey = _originalDeleteKey;
            DeveloperAccountPrefsCleanup.GetBool = _originalGetBool;
            DeveloperAccountPrefsCleanup.SetBool = _originalSetBool;
        }

        [Test]
        public void SecondRunIsANoOp()
        {
            DeveloperAccountPrefsCleanup.DeleteStoredLogin();
            _prefs["Username"] = true;
            _prefs["IsLogin"] = true;
            _prefs["AuthTokenExp"] = true;

            DeveloperAccountPrefsCleanup.DeleteStoredLogin();

            Assert.That(_prefs.ContainsKey("Username"), Is.True);
            Assert.That(_prefs.ContainsKey("IsLogin"), Is.True);
        }

        [Test]
        public void TrustedHostIsDeletedWithoutMarkers()
        {
            _prefs[DeveloperAccountPrefsCleanup.TrustedHostKey] = true;
            _prefs["Username"] = true;

            DeveloperAccountPrefsCleanup.DeleteStoredLogin();

            Assert.That(_prefs.ContainsKey(DeveloperAccountPrefsCleanup.TrustedHostKey), Is.False);
            Assert.That(_prefs.ContainsKey("Username"), Is.True);
        }

        [TestCase("IsLogin")]
        [TestCase("AuthTokenExp")]
        public void OneMarkerAloneDeletesNothing(string marker)
        {
            _prefs[marker] = true;
            _prefs["Username"] = true;
            _prefs["AuthToken"] = true;

            DeveloperAccountPrefsCleanup.DeleteStoredLogin();

            Assert.That(_prefs.ContainsKey(marker), Is.True);
            Assert.That(_prefs.ContainsKey("Username"), Is.True);
            Assert.That(_prefs.ContainsKey("AuthToken"), Is.True);
        }

        [Test]
        public void AllMarkersDeleteTheKeysAndTheMarkers()
        {
            foreach (var key in DeveloperAccountPrefsCleanup.GenericKeys)
                _prefs[key] = true;
            foreach (var marker in DeveloperAccountPrefsCleanup.Markers)
                _prefs[marker] = true;
            _prefs["Unrelated"] = true;

            DeveloperAccountPrefsCleanup.DeleteStoredLogin();

            Assert.That(_prefs.Keys, Is.EquivalentTo(new[] { "Unrelated", DeveloperAccountPrefsCleanup.CleanupDoneKey }));
        }

        [Test]
        public void DoneFlagIsSetEvenWhenNothingWasDeleted()
        {
            DeveloperAccountPrefsCleanup.DeleteStoredLogin();

            Assert.That(_prefs[DeveloperAccountPrefsCleanup.CleanupDoneKey], Is.True);
        }
    }
}
