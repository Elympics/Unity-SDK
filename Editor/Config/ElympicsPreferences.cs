#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Elympics.Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Elympics.Editor.Config
{
    /// <summary>Preferences > Elympics: the cluster the Editor talks to. Per user, so it never reaches version control.</summary>
    internal static class ElympicsPreferences
    {
        internal const string StagingHelp = "Staging works only on the company VPN.";
        internal const string MultiplayerPlayModeHelp = "Multiplayer Play Mode virtual players that are already open pick up a change after a restart.";

        private static readonly Color UpColor = new(0.35f, 0.75f, 0.35f);
        private static readonly Color DownColor = new(0.9f, 0.4f, 0.4f);

        private const string SettingsPath = "Preferences/Elympics";

        internal static void Open() => SettingsService.OpenUserPreferences(SettingsPath);

        [SettingsProvider]
        public static SettingsProvider CreateProvider() => new(SettingsPath, SettingsScope.User)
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

            var api = CreateUrlField("API", ElympicsEndpoints.CustomApiPreferenceKey, static endpoints => endpoints.ApiUrl, EndpointHealthCheck.CheckApiAsync);
            var lobby = CreateUrlField("Lobby", ElympicsEndpoints.CustomLobbyPreferenceKey, static endpoints => endpoints.LobbyUrl, EndpointHealthCheck.CheckLobbyAsync);
            var gameServers = CreateUrlField("Game servers", ElympicsEndpoints.CustomGameServersPreferenceKey, static endpoints => endpoints.GameServersUrl,
                (url, ct) => EndpointHealthCheck.CheckGameServersAsync(url, api.Field.value, ct));
            var platform = CreateUrlField("Platform", ElympicsEndpoints.CustomPlatformPreferenceKey, static endpoints => endpoints.PlatformUrl, EndpointHealthCheck.CheckPlatformAsync);
            var fields = new[] { api, lobby, gameServers, platform };
            foreach (var field in fields)
            {
                root.Add(field.Field);
                root.Add(field.Status.Root);
            }

            var connection = new StatusRow("Connection");
            root.Add(connection.Root);

            var stagingHelp = new HelpBox(StagingHelp, HelpBoxMessageType.Info);
            root.Add(stagingHelp);
            root.Add(new HelpBox(MultiplayerPlayModeHelp, HelpBoxMessageType.Warning));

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
            foreach (var field in fields)
                _ = field.Field.RegisterValueChangedCallback(evt =>
                {
                    if (ElympicsEndpoints.CurrentEnvironment != ElympicsEnvironment.Custom)
                        return;
                    EditorPrefs.SetString(field.PreferenceKey, evt.newValue.Trim());
                    Changed?.Invoke();
                    field.RunCheck();
                    if (field.PreferenceKey == api.PreferenceKey)
                        gameServers.RunCheck();
                });
            root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                connection.Cancel();
                foreach (var field in fields)
                    field.Status.Cancel();
            });
            return root;

            void RefreshFields()
            {
                var environment = ElympicsEndpoints.CurrentEnvironment;
                var isCustom = environment == ElympicsEnvironment.Custom;
                var preset = ElympicsEndpoints.GetPreset(environment) ?? ElympicsEndpoints.Production;
                foreach (var field in fields)
                {
                    field.Field.SetEnabled(isCustom);
                    field.Field.SetValueWithoutNotify(isCustom ? EditorPrefs.GetString(field.PreferenceKey, "") : field.GetPresetValue(preset));
                    field.Status.Root.style.display = isCustom ? DisplayStyle.Flex : DisplayStyle.None;
                    if (isCustom)
                        field.RunCheck();
                    else
                        field.Status.Cancel();
                }

                connection.Root.style.display = isCustom ? DisplayStyle.None : DisplayStyle.Flex;
                if (isCustom)
                    connection.Cancel();
                else
                    connection.Run(ct => EndpointHealthCheck.CheckPlatformAsync(preset.PlatformUrl, ct));
                stagingHelp.style.display = environment == ElympicsEnvironment.Staging ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private static UrlField CreateUrlField(string label, string preferenceKey, Func<ElympicsEndpoints, string> getPresetValue,
            Func<string, CancellationToken, UniTask<EndpointHealthCheck.Status>> check) =>
            new(new TextField(label) { isDelayed = true }, preferenceKey, getPresetValue, check);

        private readonly struct UrlField
        {
            public readonly TextField Field;
            public readonly string PreferenceKey;
            public readonly StatusRow Status;
            private readonly Func<ElympicsEndpoints, string> _getPresetValue;
            private readonly Func<string, CancellationToken, UniTask<EndpointHealthCheck.Status>> _check;

            public UrlField(TextField field, string preferenceKey, Func<ElympicsEndpoints, string> getPresetValue,
                Func<string, CancellationToken, UniTask<EndpointHealthCheck.Status>> check)
            {
                Field = field;
                PreferenceKey = preferenceKey;
                Status = new StatusRow("");
                _getPresetValue = getPresetValue;
                _check = check;
            }

            public string GetPresetValue(ElympicsEndpoints endpoints) => _getPresetValue(endpoints);

            public void RunCheck()
            {
                var url = Field.value;
                var check = _check;
                Status.Run(ct => check(url, ct));
            }
        }

        /// <summary>A row aligned with the fields above it, showing the latest check's result.</summary>
        private sealed class StatusRow
        {
            public readonly VisualElement Root = new() { style = { flexDirection = FlexDirection.Row } };
            private readonly Label _status = new() { style = { whiteSpace = WhiteSpace.Normal, flexShrink = 1 } };
            private CancellationTokenSource? _cts;

            public StatusRow(string label)
            {
                Root.AddToClassList(BaseField<string>.ussClassName);
                var labelElement = new Label(label);
                labelElement.AddToClassList(BaseField<string>.labelUssClassName);
                Root.Add(labelElement);
                Root.Add(_status);
            }

            public void Run(Func<CancellationToken, UniTask<EndpointHealthCheck.Status>> check)
            {
                Cancel();
                _cts = new CancellationTokenSource();
                Show(EndpointHealthCheck.Checking);
                RunAsync(check, _cts.Token).Forget();
            }

            public void Cancel()
            {
                _cts?.Cancel();
                _cts = null;
            }

            private async UniTaskVoid RunAsync(Func<CancellationToken, UniTask<EndpointHealthCheck.Status>> check, CancellationToken ct)
            {
                EndpointHealthCheck.Status status;
                try
                {
                    status = await check(ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                if (!ct.IsCancellationRequested)
                    Show(status);
            }

            private void Show(EndpointHealthCheck.Status status)
            {
                _status.text = status.Text;
                _status.style.color = status.IsUp switch
                {
                    true => UpColor,
                    false => DownColor,
                    null => StyleKeyword.Null,
                };
            }
        }
    }
}
