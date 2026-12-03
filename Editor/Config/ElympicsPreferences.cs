#nullable enable

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine.UIElements;

namespace Elympics.Editor.Config
{
    /// <summary>Preferences > Elympics: the cluster the Editor talks to. Per user, so it never reaches version control.</summary>
    internal static class ElympicsPreferences
    {
        internal const string StagingHelp = "Staging works only on the company VPN.";
        internal const string PrecedenceHelp = "Precedence: ELYMPICS_* launch parameters > these preferences > Production. The Editor reads launch parameters when Play Mode starts. Builds always use Production unless launched with parameters.";
        internal const string MultiplayerPlayModeHelp = "Multiplayer Play Mode virtual players that are already open pick up a change after a restart.";

        [SettingsProvider]
        public static SettingsProvider CreateProvider() => new("Preferences/Elympics", SettingsScope.User)
        {
            label = "Elympics",
            activateHandler = (_, root) => root.Add(CreateTree()),
            keywords = new HashSet<string>(new[] { "Elympics", "Environment", "Endpoint", "Staging", "Production", "API", "Lobby", "Platform" }),
        };

        internal static event Action? Changed;

        internal static void SaveEnvironment(ElympicsEnvironment environment)
        {
            EditorPrefs.SetString(ElympicsEndpoints.EnvironmentPreferenceKey, environment.ToString());
            Changed?.Invoke();
        }

        /// <returns>The saved custom URL if there is one, else the previous preset's URL as a starting point.</returns>
        internal static string GetPrefilledValue(string savedCustomValue, string previousPresetValue) =>
            string.IsNullOrWhiteSpace(savedCustomValue) ? previousPresetValue : savedCustomValue;

        private static VisualElement CreateTree()
        {
            var root = new VisualElement { style = { paddingLeft = 10, paddingTop = 10, paddingRight = 10 } };

            var environmentField = new DropdownField("Environment", new List<string>(Enum.GetNames(typeof(ElympicsEnvironment))), ElympicsEndpoints.CurrentEnvironment.ToString());
            root.Add(environmentField);

            var fields = new[]
            {
                CreateUrlField("API", ElympicsEndpoints.CustomApiPreferenceKey, static endpoints => endpoints.ApiUrl),
                CreateUrlField("Lobby", ElympicsEndpoints.CustomLobbyPreferenceKey, static endpoints => endpoints.LobbyUrl),
                CreateUrlField("Game servers", ElympicsEndpoints.CustomGameServersPreferenceKey, static endpoints => endpoints.GameServersUrl),
                CreateUrlField("Platform", ElympicsEndpoints.CustomPlatformPreferenceKey, static endpoints => endpoints.PlatformUrl),
            };
            foreach (var field in fields)
                root.Add(field.Field);

            root.Add(new HelpBox(StagingHelp, HelpBoxMessageType.Info));
            root.Add(new HelpBox(PrecedenceHelp, HelpBoxMessageType.Info));
            root.Add(new HelpBox(MultiplayerPlayModeHelp, HelpBoxMessageType.Info));

            RefreshFields();
            _ = environmentField.RegisterValueChangedCallback(evt =>
            {
                if (!Enum.TryParse<ElympicsEnvironment>(evt.newValue, out var environment)
                    || !Enum.TryParse<ElympicsEnvironment>(evt.previousValue, out var previous))
                    return;
                if (environment == ElympicsEnvironment.Custom)
                    foreach (var field in fields)
                        EditorPrefs.SetString(field.PreferenceKey, GetPrefilledValue(EditorPrefs.GetString(field.PreferenceKey, ""),
                            field.GetPresetValue(ElympicsEndpoints.GetPreset(previous) ?? ElympicsEndpoints.Production)));
                SaveEnvironment(environment);
                RefreshFields();
            });
            return root;

            void RefreshFields()
            {
                var environment = ElympicsEndpoints.CurrentEnvironment;
                foreach (var field in fields)
                {
                    field.Field.isReadOnly = environment != ElympicsEnvironment.Custom;
                    field.Field.SetValueWithoutNotify(environment == ElympicsEnvironment.Custom
                        ? EditorPrefs.GetString(field.PreferenceKey, "")
                        : field.GetPresetValue(ElympicsEndpoints.GetPreset(environment) ?? ElympicsEndpoints.Production));
                }
            }
        }

        private static UrlField CreateUrlField(string label, string preferenceKey, Func<ElympicsEndpoints, string> getPresetValue)
        {
            var field = new TextField(label) { isDelayed = true };
            _ = field.RegisterValueChangedCallback(evt =>
            {
                if (field.isReadOnly)
                    return;
                EditorPrefs.SetString(preferenceKey, evt.newValue.Trim());
                Changed?.Invoke();
            });
            return new UrlField(field, preferenceKey, getPresetValue);
        }

        private readonly struct UrlField
        {
            public readonly TextField Field;
            public readonly string PreferenceKey;
            private readonly Func<ElympicsEndpoints, string> _getPresetValue;

            public UrlField(TextField field, string preferenceKey, Func<ElympicsEndpoints, string> getPresetValue)
            {
                Field = field;
                PreferenceKey = preferenceKey;
                _getPresetValue = getPresetValue;
            }

            public string GetPresetValue(ElympicsEndpoints endpoints) => _getPresetValue(endpoints);
        }
    }
}
