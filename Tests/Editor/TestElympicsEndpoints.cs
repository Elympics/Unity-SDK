#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using Elympics.Editor.Config;
using NUnit.Framework;

namespace Elympics.Editor.Tests
{
    public class TestElympicsEndpoints
    {
        private readonly Dictionary<string, string> _preferences = new();
        private Func<string, string> _originalReader = null!;

        [SetUp]
        public void SetUp()
        {
            _preferences.Clear();
            _originalReader = ElympicsEndpoints.ReadEditorPreference;
            ElympicsEndpoints.ReadEditorPreference = key => _preferences.TryGetValue(key, out var value) ? value : "";
            InitializeParameters(new Dictionary<string, string>());
        }

        [TearDown]
        public void TearDown()
        {
            ElympicsEndpoints.ClearTestOverride();
            ElympicsEndpoints.ReadEditorPreference = _originalReader;
            InitializeParameters(new Dictionary<string, string>());
        }

        private static void InitializeParameters(Dictionary<string, string> envVariables) =>
            Assert.IsTrue(ApplicationParameters.Parameters.Initialize(envVariables, Array.Empty<string>(), new NameValueCollection(), new NameValueCollection()));

        private void SetPreference(ElympicsEnvironment environment) => _preferences[ElympicsEndpoints.EnvironmentPreferenceKey] = environment.ToString();

        [Test]
        public void ProductionPresetHasTheExpectedUrls()
        {
            Assert.That(ElympicsEndpoints.Production.ApiUrl, Is.EqualTo("https://api.elympics.ai"));
            Assert.That(ElympicsEndpoints.Production.LobbyUrl, Is.EqualTo("https://lobby.elympics.ai"));
            Assert.That(ElympicsEndpoints.Production.GameServersUrl, Is.EqualTo("https://gs.elympics.ai"));
            Assert.That(ElympicsEndpoints.Production.PlatformUrl, Is.EqualTo("https://api-demo.joyflick.com/api"));
        }

        [Test]
        public void StagingPresetHasTheExpectedUrls()
        {
            Assert.That(ElympicsEndpoints.Staging.ApiUrl, Is.EqualTo("https://api-server.stg.elympics.ai"));
            Assert.That(ElympicsEndpoints.Staging.LobbyUrl, Is.EqualTo("https://lobby.stg.elympics.ai"));
            Assert.That(ElympicsEndpoints.Staging.GameServersUrl, Is.EqualTo("https://gs.stg.elympics.ai"));
            Assert.That(ElympicsEndpoints.Staging.PlatformUrl, Is.EqualTo("https://joyflick-demo-backend.stg.elympics.ai/api"));
        }

        [Test]
        public void WithoutAnythingSetProductionIsUsed()
        {
            Assert.That(ElympicsEndpoints.CurrentEnvironment, Is.EqualTo(ElympicsEnvironment.Production));
            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("https://api.elympics.ai"));
            Assert.That(ElympicsEndpoints.Lobby, Is.EqualTo("https://lobby.elympics.ai"));
            Assert.That(ElympicsEndpoints.GameServers, Is.EqualTo("https://gs.elympics.ai/"));
            Assert.That(ElympicsEndpoints.Platform, Is.EqualTo("https://api-demo.joyflick.com/api"));
        }

        [Test]
        public void PreferenceSelectsAPreset()
        {
            SetPreference(ElympicsEnvironment.Staging);

            Assert.That(ElympicsEndpoints.CurrentEnvironment, Is.EqualTo(ElympicsEnvironment.Staging));
            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("https://api-server.stg.elympics.ai"));
            Assert.That(ElympicsEndpoints.Lobby, Is.EqualTo("https://lobby.stg.elympics.ai"));
            Assert.That(ElympicsEndpoints.GameServers, Is.EqualTo("https://gs.stg.elympics.ai/"));
            Assert.That(ElympicsEndpoints.Platform, Is.EqualTo("https://joyflick-demo-backend.stg.elympics.ai/api"));
        }

        [Test]
        public void UnknownPreferenceFallsBackToProduction()
        {
            _preferences[ElympicsEndpoints.EnvironmentPreferenceKey] = "Nonsense";

            Assert.That(ElympicsEndpoints.CurrentEnvironment, Is.EqualTo(ElympicsEnvironment.Production));
            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("https://api.elympics.ai"));
        }

        [Test]
        public void CustomPreferenceUsesTheCustomUrls()
        {
            SetPreference(ElympicsEnvironment.Custom);
            _preferences[ElympicsEndpoints.CustomApiPreferenceKey] = " http://localhost:5000/api ";
            _preferences[ElympicsEndpoints.CustomLobbyPreferenceKey] = "http://localhost:5002";
            _preferences[ElympicsEndpoints.CustomGameServersPreferenceKey] = "http://localhost:9000";
            _preferences[ElympicsEndpoints.CustomPlatformPreferenceKey] = "http://localhost:5003/api";

            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("http://localhost:5000/api"));
            Assert.That(ElympicsEndpoints.Lobby, Is.EqualTo("http://localhost:5002"));
            Assert.That(ElympicsEndpoints.GameServers, Is.EqualTo("http://localhost:9000/"));
            Assert.That(ElympicsEndpoints.Platform, Is.EqualTo("http://localhost:5003/api"));
        }

        [Test]
        public void CustomPreferenceWithEmptyUrlFallsBackToProductionForThatEndpoint()
        {
            SetPreference(ElympicsEnvironment.Custom);
            _preferences[ElympicsEndpoints.CustomApiPreferenceKey] = "http://localhost:5000/api";
            _preferences[ElympicsEndpoints.CustomLobbyPreferenceKey] = "  ";

            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("http://localhost:5000/api"));
            Assert.That(ElympicsEndpoints.Lobby, Is.EqualTo("https://lobby.elympics.ai"));
            Assert.That(ElympicsEndpoints.GameServers, Is.EqualTo("https://gs.elympics.ai/"));
            Assert.That(ElympicsEndpoints.Platform, Is.EqualTo("https://api-demo.joyflick.com/api"));
        }

        [Test]
        public void ParametersOverrideThePreference()
        {
            SetPreference(ElympicsEnvironment.Staging);
            InitializeParameters(new Dictionary<string, string>
            {
                { "ELYMPICS_API", "https://api.example/x" },
                { "ELYMPICS_LOBBY", "https://lobby.example/z" },
                { "ELYMPICS_GS", "https://gs.example" },
                { "ELYMPICS_PLATFORM", "https://platform.example/api" },
            });

            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("https://api.example/x"));
            Assert.That(ElympicsEndpoints.Lobby, Is.EqualTo("https://lobby.example/z"));
            Assert.That(ElympicsEndpoints.GameServers, Is.EqualTo("https://gs.example/"));
            Assert.That(ElympicsEndpoints.Platform, Is.EqualTo("https://platform.example/api"));
        }

        [Test]
        public void ParametersOverrideOnlyTheirOwnEndpoint()
        {
            SetPreference(ElympicsEnvironment.Staging);
            InitializeParameters(new Dictionary<string, string> { { "ELYMPICS_PLATFORM", "https://platform.example/api" } });

            Assert.That(ElympicsEndpoints.Platform, Is.EqualTo("https://platform.example/api"));
            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("https://api-server.stg.elympics.ai"));
        }

        [Test]
        public void TestOverrideBeatsParametersAndPreference()
        {
            SetPreference(ElympicsEnvironment.Staging);
            InitializeParameters(new Dictionary<string, string>
            {
                { "ELYMPICS_API", "https://api.example/x" },
                { "ELYMPICS_LOBBY", "https://lobby.example/z" },
                { "ELYMPICS_GS", "https://gs.example" },
                { "ELYMPICS_PLATFORM", "https://platform.example/api" },
            });

            ElympicsEndpoints.SetTestOverride("https://api.test", "https://lobby.test", "https://gs.test", "https://platform.test");

            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("https://api.test"));
            Assert.That(ElympicsEndpoints.Lobby, Is.EqualTo("https://lobby.test"));
            Assert.That(ElympicsEndpoints.GameServers, Is.EqualTo("https://gs.test/"));
            Assert.That(ElympicsEndpoints.Platform, Is.EqualTo("https://platform.test"));

            ElympicsEndpoints.ClearTestOverride();

            Assert.That(ElympicsEndpoints.Api, Is.EqualTo("https://api.example/x"));
        }

        [Test]
        public void PlatformAndGuestSlotParametersAreRead()
        {
            InitializeParameters(new Dictionary<string, string> { { "ELYMPICS_GUEST_SLOT", "3" } });

            Assert.That(ApplicationParameters.Parameters.GuestSlot.GetValue(), Is.EqualTo("3"));
        }

        [Test]
        public void ConfigGettersDelegateToTheResolvedEndpoints()
        {
            var config = UnityEngine.ScriptableObject.CreateInstance<ElympicsConfig>();
            try
            {
                SetPreference(ElympicsEnvironment.Staging);
                InitializeParameters(new Dictionary<string, string> { { "ELYMPICS_LOBBY", "https://lobby.example/z" } });

                Assert.That(config.Environment, Is.EqualTo(ElympicsEnvironment.Staging));
                Assert.That(config.ElympicsApiEndpoint, Is.EqualTo(ElympicsEndpoints.Api));
                Assert.That(config.ElympicsLobbyEndpoint, Is.EqualTo("https://lobby.example/z"));
                Assert.That(config.ElympicsGameServersEndpoint, Is.EqualTo(ElympicsEndpoints.GameServers));
                Assert.That(config.ElympicsAuthEndpoint, Is.EqualTo("https://api-server.stg.elympics.ai/auth"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(config);
            }
        }

        [Test]
        public void ConfigIgnoresItsSerializedEndpointFields()
        {
            var config = UnityEngine.ScriptableObject.CreateInstance<ElympicsConfig>();
            try
            {
                config.environment = ElympicsEnvironment.Staging;
                config.customApiEndpoint = "http://localhost:5000/api";

                Assert.That(config.Environment, Is.EqualTo(ElympicsEnvironment.Production));
                Assert.That(config.ElympicsApiEndpoint, Is.EqualTo("https://api.elympics.ai"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(config);
            }
        }

        [Test]
        public void SwitchingToCustomKeepsSavedUrlsAndPrefillsEmptyOnes()
        {
            Assert.That(ElympicsPreferences.GetPrefilledValue("http://localhost:5000/api", ElympicsEndpoints.Staging.ApiUrl), Is.EqualTo("http://localhost:5000/api"));
            Assert.That(ElympicsPreferences.GetPrefilledValue("", ElympicsEndpoints.Staging.ApiUrl), Is.EqualTo(ElympicsEndpoints.Staging.ApiUrl));
            Assert.That(ElympicsPreferences.GetPrefilledValue("  ", ElympicsEndpoints.Staging.ApiUrl), Is.EqualTo(ElympicsEndpoints.Staging.ApiUrl));
        }

        [Test]
        public void BuildWarningIsSkippedForProduction() =>
            Assert.That(ElympicsEndpointsBuildWarning.CreateWarning(), Is.Null);

        [Test]
        public void BuildWarningNamesTheEnvironmentAndTheLaunchParameters()
        {
            SetPreference(ElympicsEnvironment.Staging);

            var warning = ElympicsEndpointsBuildWarning.CreateWarning();

            Assert.That(warning, Does.StartWith("This build connects to Production; your Editor uses Staging. Fix: launch it with "));
            Assert.That(warning, Does.Contain("--elympics-api=https://api-server.stg.elympics.ai --elympics-lobby=https://lobby.stg.elympics.ai --elympics-gs=https://gs.stg.elympics.ai/ "));
            Assert.That(warning, Does.Contain("--elympics-platform=https://joyflick-demo-backend.stg.elympics.ai/api (WebGL: the elympicsApi, "));
            Assert.That(warning, Does.EndWith(", or switch Preferences → Elympics to Production."));
        }
    }
}
