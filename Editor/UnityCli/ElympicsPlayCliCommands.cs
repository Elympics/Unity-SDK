#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Editor.Launcher;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Elympics.Editor.UnityCli
{
    public static class ElympicsPlayCliCommands
    {
        internal enum LaunchMode
        {
            SinglePlayer,
            HalfRemoteServer,
            HalfRemoteClient,
        }

        private const string MppmPackage = "com.unity.multiplayer.playmode";
        private const string NotLaunched = "NotLaunched";
        private const string Launched = "Launched";
        private const string TagsFix = "pass e.g. --tags '{\"2\":[\"Elympics:halfRemoteServer\"],\"3\":[]}' (an empty list removes the Elympics: tags).";

        [CliCommand(ElympicsCliNames.Group, "launch",
            "Launch a match in the Editor like the Match Launcher window: single_player, half_remote_server (virtual players from elympics set_virtual_players "
            + "join as clients) or half_remote_client. Returns before Play mode starts (the domain reload drops the connection): "
            + "poll elympics get_match_state until lastLaunch.result is running, failed or timed_out.",
            Tags = new[] { "elympics/play" })]
        public static object Launch(
            [CliArg("mode", "single_player, half_remote_server or half_remote_client.", Required = true)] string mode,
            [CliArg("game_id", CliWeb.ConfigGameIdDescription)] string gameId = "",
            [CliArg("launch_timeout_seconds", "Seconds the launch may take before it fails with a timeout; -1 for none.")] int launchTimeoutSeconds = ElympicsLaunchDefaults.LaunchTimeoutSeconds,
            [CliArg("post_match_timeout_seconds", "Seconds to wait after the match ends before returning to boot; -1 for none.")] int postMatchTimeoutSeconds = ElympicsLaunchDefaults.PostMatchTimeoutSeconds,
            [CliArg("save_scenes", "Save modified open scenes instead of refusing (Play mode replaces the open scenes with the boot scene).")] bool saveScenes = false,
            [CliArg("player_index", "half_remote_client only: the index in the game config's Test players list to join as; -1 uses the config's half-remote player index.")]
            int playerIndex = -1,
            [CliArg("custom_matchmaking_data", "half_remote_server and half_remote_client only: a non-empty JSON object of strings, e.g. '{\":pub:seed\":\"42\"}', "
                + "replacing the game config's custom matchmaking data. Use the same value for the server and its clients (virtual players: "
                + "the Elympics:elympics-custom-matchmaking-data=<key=value;...> tag).")]
            string customMatchmakingData = "") =>
            CliRun.Run(() =>
            {
                if (launchTimeoutSeconds < -1 || postMatchTimeoutSeconds < -1)
                    throw ElympicsCliErrors.InvalidArgumentException("--launch_timeout_seconds and --post_match_timeout_seconds must be -1 or more.",
                        "pass a number of seconds, or -1 for no timeout.");
                var launchMode = CliArgs.ParseEnum<LaunchMode>(mode, "mode");
                var kind = launchMode switch
                {
                    LaunchMode.HalfRemoteServer => ElympicsHostLaunchKind.HalfRemoteServer,
                    LaunchMode.HalfRemoteClient => ElympicsHostLaunchKind.HalfRemoteClient,
                    _ => ElympicsHostLaunchKind.SinglePlayer,
                };
                if (playerIndex != -1 && kind != ElympicsHostLaunchKind.HalfRemoteClient)
                    throw ElympicsCliErrors.InvalidArgumentException("--player_index applies only to --mode half_remote_client.", "leave --player_index out for this mode.");
                if (playerIndex < -1)
                    throw ElympicsCliErrors.InvalidArgumentException("--player_index must be -1 or more.",
                        "pass an index in the game config's Test players list, or -1 for the config's half-remote player index.");
                var customData = ParseCustomMatchmakingData(customMatchmakingData);
                if (customData != null && kind == ElympicsHostLaunchKind.SinglePlayer)
                    throw ElympicsCliErrors.InvalidArgumentException("--custom_matchmaking_data applies only to the half_remote_server and half_remote_client modes.",
                        "leave --custom_matchmaking_data out for this mode.");
                var playing = EditorApplication.isPlaying;
                if (playing)
                {
                    var launcher = ElympicsMatchLauncher.Current;
                    if (launcher != null && launcher.State != MatchLauncherState.Idle)
                        throw new ElympicsCliException(ElympicsCliErrors.LauncherBusy, $"The match launcher is {launcher.State}, not Idle.",
                            "wait for the match to end and elympics get_match_state to report an Idle launcher, or stop Play mode (editor_stop).");
                }
                else
                {
                    var dirty = EditorMatchLaunchQueue.GetDirtyScenes();
                    if (dirty.Length > 0 && !saveScenes)
                        throw new ElympicsCliException(ElympicsCliErrors.UnsavedScenes,
                            $"These open scenes have unsaved changes: {string.Join(", ", dirty.Select(EditorMatchLaunchQueue.DescribeScene))}.",
                            "save them (editor save_all), or repeat with --save_scenes true to save them before launching.");
                    if (EditorApplication.isCompiling)
                        throw new ElympicsCliException(ElympicsCliErrors.Compiling, "Scripts are compiling.", "wait until script recompile_status reports completion, then retry.");
                    CliRun.RequireNoCompileErrors();
                }

                var game = CliGames.ResolveGame(gameId);
                var requestId = "cli-" + Guid.NewGuid().ToString("N")[..12];
                var data = ElympicsLaunchDtos.Create(kind);
                if (data is HalfRemoteClientLaunchDataDto clientData)
                {
                    RequireTestPlayer(game, playerIndex);
                    clientData.playerIndex = playerIndex;
                    clientData.customMatchmakingData = CreateKeyValueDtos(customData);
                }
                else if (data is HalfRemoteServerLaunchDataDto serverData)
                    serverData.customMatchmakingData = CreateKeyValueDtos(customData);
                var dataJson = JsonUtility.ToJson(data);
                var optionsJson = JsonUtility.ToJson(new ElympicsLaunchOptionsDto
                {
                    requestId = requestId,
                    launchTimeoutSeconds = launchTimeoutSeconds,
                    postMatchTimeoutSeconds = postMatchTimeoutSeconds,
                });
                var modeName = ToSnakeCase(launchMode.ToString());
                EditorLaunchRecord.Start(requestId, modeName, game.GameId);
                if (EditorMatchLaunchQueue.Launch(kind, game.GameId, dataJson, optionsJson, EditorMatchLaunchQueue.UnsavedScenePolicy.Save) is { } refusal)
                {
                    EditorLaunchRecord.Fail(requestId, $"The launch was refused: {refusal}");
                    throw new ElympicsCliException(ElympicsCliErrors.LaunchRefused, $"The launch was refused: {refusal}",
                        "resolve the reason above (compile errors, unsaved untitled scenes), then retry.");
                }

                return new { status = "launch_queued", requestId, mode = modeName, gameId = game.GameId, enteringPlayMode = !playing };
            });

        private const string CustomMatchmakingDataFix = "pass e.g. --custom_matchmaking_data '{\":pub:seed\":\"42\"}' (string values only).";

        internal static Dictionary<string, string>? ParseCustomMatchmakingData(string json)
        {
            var parsed = CliArgs.ParseJsonObject(json, "custom_matchmaking_data", "a JSON object", CustomMatchmakingDataFix, ParseStrictObject);
            if (parsed == null)
                return null;
            // An empty array means unset on the wire, so an empty object couldn't replace the game config's data.
            if (!parsed.HasValues)
                throw ElympicsCliErrors.InvalidArgumentException("--custom_matchmaking_data is an empty object.",
                    "leave --custom_matchmaking_data out to use the game config's custom matchmaking data.");
            var result = new Dictionary<string, string>();
            foreach (var property in parsed.Properties())
            {
                if (property.Name.Length == 0)
                    throw ElympicsCliErrors.InvalidArgumentException("--custom_matchmaking_data has an empty key.", CustomMatchmakingDataFix);
                if (property.Value.Type != JTokenType.String)
                    throw ElympicsCliErrors.InvalidArgumentException(
                        $"--custom_matchmaking_data has a {property.Value.Type} value for \"{property.Name}\"; values must be strings.", CustomMatchmakingDataFix);
                result[property.Name] = (string)property.Value!;
            }
            return result;
        }

        // Unlike JObject.Parse, keeps date-like strings as strings and rejects duplicate keys.
        private static JObject ParseStrictObject(string json)
        {
            using var reader = new JsonTextReader(new System.IO.StringReader(json)) { DateParseHandling = DateParseHandling.None };
            var parsed = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read())
                throw new JsonReaderException("Additional text found after the JSON object.");
            return parsed;
        }

        private static KeyValueDto[] CreateKeyValueDtos(Dictionary<string, string>? data) =>
            data?.Select(pair => new KeyValueDto { key = pair.Key, value = pair.Value }).ToArray() ?? Array.Empty<KeyValueDto>();

        // Fails fast: a missing Test players entry otherwise surfaces only when the gameplay scene loads.
        private static void RequireTestPlayer(ElympicsGameConfig game, int playerIndex)
        {
            var effective = playerIndex >= 0 ? playerIndex : game.PlayerIndexForHalfRemoteMode;
            var count = game.TestPlayers.Count;
            if (effective < count)
                return;
            var source = playerIndex >= 0 ? "--player_index" : "The config's half-remote player index";
            throw ElympicsCliErrors.InvalidArgumentException($"{source} {effective} has no entry in the Test players list of {game.GameName}, which has {count}.",
                count > 0
                    ? $"pass --player_index from 0 to {count - 1}, or add Test players to the game config (Elympics config Inspector)."
                    : "add Test players to the game config (Elympics config Inspector), then pass --player_index.");
        }

        private static string ToSnakeCase(string name) => string.Concat(name.Select((character, index) =>
            char.IsUpper(character) ? (index > 0 ? "_" : "") + char.ToLowerInvariant(character) : character.ToString()));

        [CliCommand(ElympicsCliNames.Group, "get_match_state",
            "Report Play mode, the match launcher, the last elympics launch outcome (survives the Play mode reload), the live match "
            + "(tick, role, player) and client connection diagnostics (RTT, prediction, reconciliations). Never fails; poll it after elympics launch. "
            + "connection.recentReconciliations lists the latest client reconciliations with their cause (state_mismatch, factory_mismatch, client_behind "
            + "or every_snapshot) and, for a mismatch, the first differing network ID and field (only the first difference per reconciliation is known; "
            + "no detail in ELYMPICS_PRODUCTION builds). "
            + "A match.secondsSinceTickAdvanced well above the tick duration means the tick loop is stalled (check the Console for repeated exceptions), "
            + "unless the Editor is paused or the match hasn't started ticking (e.g. it's waiting for players).",
            Tags = new[] { "elympics/play" })]
        public static object GetMatchState() => CliRun.Run(() =>
        {
            var launcher = ElympicsMatchLauncher.Current;
            var record = EditorLaunchRecord.Last;
            var elympics = EditorApplication.isPlaying
                ? UnityEngine.Object.FindObjectsByType<ElympicsBase>(FindObjectsSortMode.None).FirstOrDefault(candidate => candidate.isActiveAndEnabled && candidate.Initialized)
                : null;
            var client = elympics as ElympicsClient;
            return new
            {
                status = "ok",
                inPlayMode = EditorApplication.isPlaying,
                willChangePlayMode = EditorApplication.isPlayingOrWillChangePlaymode != EditorApplication.isPlaying,
                EditorApplication.isCompiling,
                launcher = launcher == null
                    ? (object)new { exists = false }
                    : new { exists = true, state = launcher.State.ToString(), isInMatch = launcher.IsCurrentlyInMatch },
                lastLaunch = record == null
                    ? null
                    : new
                    {
                        record.requestId,
                        record.mode,
                        record.gameId,
                        record.result,
                        error = FormatLaunchError(record),
                        message = record.result == EditorLaunchRecord.Ended && !string.IsNullOrEmpty(record.message) ? record.message : null,
                        matchId = string.IsNullOrEmpty(record.matchId) ? null : record.matchId,
                        record.updatedAt,
                    },
                match = elympics == null
                    ? null
                    : new
                    {
                        tick = elympics.Tick,
                        secondsSinceTickAdvanced = elympics.TickLastAdvancedUtc == default
                            ? (double?)null
                            : Math.Round((DateTime.UtcNow - elympics.TickLastAdvancedUtc).TotalSeconds, 2),
                        ticksPerSecond = elympics.TicksPerSecond,
                        tickDuration = elympics.TickDuration,
                        isServer = elympics.IsServer,
                        isClient = elympics.IsClient,
                        isBot = elympics.IsBot,
                        player = (int)elympics.Player,
                        scene = elympics.gameObject.scene.path,
                    },
                connection = client == null ? null : DescribeDiagnostics(client.Diagnostics),
                virtualPlayers = TryDescribeVirtualPlayers(),
            };
        });

        private static string? FormatLaunchError(EditorLaunchRecord.Record record)
        {
            if (record.result is not (EditorLaunchRecord.Failed or EditorLaunchRecord.TimedOut)
                || (string.IsNullOrEmpty(record.code) && string.IsNullOrEmpty(record.message)))
                return null;
            var code = record.result == EditorLaunchRecord.TimedOut ? ElympicsCliErrors.LaunchTimeout : ElympicsCliErrors.LaunchFailed;
            return ElympicsCliErrors.Format(code, $"{record.code} {record.message}".Trim(), LaunchFailureFix(record.code));
        }

        private static string LaunchFailureFix(string code) => code switch
        {
            nameof(ElympicsLaunchErrorCode.Timeout) => "check the Console (console get --level error) for why the gameplay scene didn't start the match, "
                + "then launch again, with a larger --launch_timeout_seconds if it is just slow.",
            nameof(ElympicsLaunchErrorCode.UnknownGame) => "check the game config and its gameplay scene with elympics status and elympics validate_scene.",
            nameof(ElympicsLaunchErrorCode.SceneLoadFailed) => "add the gameplay scene to Build Settings and fix the errors elympics validate_scene reports.",
            nameof(ElympicsLaunchErrorCode.ConnectionFailed) => "for half-remote, start the half_remote_server first and check the half-remote IP and port in the game config.",
            _ => "read the message and the Console (console get --level error), fix the cause and launch again.",
        };

        private static object DescribeDiagnostics(ClientDiagnostics diagnostics) => new
        {
            rttTicks = diagnostics.RttTicks,
            rttMs = diagnostics.RttMs,
            canPredict = diagnostics.CanPredict,
            lastSnapshotTick = diagnostics.LastSnapshotTick,
            ticksAheadOfServer = diagnostics.TicksAheadOfServer,
            reanchoredReconciliations = diagnostics.ReanchoredCount,
            replayedReconciliations = diagnostics.ReplayedCount,
            recentReconciliations = diagnostics.RecentReconciliations.Select(record => new
            {
                clientTick = record.ClientTick,
                snapshotTick = record.SnapshotTick,
                outcome = ToSnakeCase(record.Kind.ToString()),
                cause = ToSnakeCase(record.Mismatch.Cause.ToString()),
                networkId = record.Mismatch.NetworkId,
                detail = record.Mismatch.Detail,
            }).ToArray(),
        };

        private static object? TryDescribeVirtualPlayers()
        {
            if (MppmReflection.TryResolve(out _) == null || PackageInfo.FindForPackageName(MppmPackage) == null)
                return null;
            try
            {
                var players = MppmReflection.GetPlayers().Where(player => player.number > 1).ToList();
                return new { active = players.Count(player => player.state != NotLaunched), launched = players.Count(player => player.state == Launched) };
            }
            catch (Exception)
            {
                return null;
            }
        }

        [CliCommand(ElympicsCliNames.Group, "get_virtual_players",
            "List Multiplayer Play Mode's players (1 is the main Editor) with their state and tags, and the defines that turn off their automatic half-remote launch.",
            Tags = new[] { "elympics/play" })]
        public static object GetVirtualPlayers() => CliRun.Run(() => new
        {
            status = "ok",
            mppmPackageVersion = PackageInfo.FindForPackageName(MppmPackage)?.version,
            players = MppmReflection.GetPlayers(),
            autoLaunch = new
            {
                defaultHalfRemoteClient = !ScriptingSymbols.MppmAutoLaunchDisabled,
                gameplaySceneLoad = !ScriptingSymbols.LaunchModeSceneLoadDisabled,
            },
            defines = new
            {
                ELYMPICS_DISABLE_MPPM_AUTO_LAUNCH = ScriptingSymbols.MppmAutoLaunchDisabled,
                ELYMPICS_DISABLE_LAUNCH_MODE_SCENE_LOAD = ScriptingSymbols.LaunchModeSceneLoadDisabled,
            },
        });

        [CliCommand(ElympicsCliNames.Group, "set_virtual_players",
            "Activate the first --count Multiplayer Play Mode virtual players (0-3) and deactivate the others, optionally replacing their Elympics: tags "
            + "(e.g. Elympics:halfRemoteServer, Elympics:PlayerIndex=1, Elympics:manual). By default virtual players join a half_remote_server launch as clients.",
            Tags = new[] { "elympics/play" })]
        public static object SetVirtualPlayers(
            [CliArg("count", "How many virtual players (Player 2, 3, ...) to activate.", Required = true)] int count,
            [CliArg("tags", "JSON object from player number to its Elympics: tags, e.g. '{\"2\":[\"Elympics:PlayerIndex=1\"]}'. "
                + "Replaces only the Elympics: tags of the listed players.")]
            string tags = "") => CliRun.Run(() =>
        {
            CliRun.RequireNotPlaying("Virtual players can't be changed in Play mode.");
            var tagsByPlayer = ParseTags(tags);
            var players = MppmReflection.GetPlayers();
            var virtualCount = players.Count - 1;
            if (count < 0 || count > virtualCount)
                throw ElympicsCliErrors.InvalidArgumentException($"--count must be from 0 to {virtualCount}.", "pass e.g. --count 1.");
            var highestTagged = tagsByPlayer.Select(entry => entry.number).DefaultIfEmpty(0).Max();
            if (highestTagged > players.Count)
                throw ElympicsCliErrors.InvalidArgumentException($"--tags lists player {highestTagged}, but there are only {players.Count} players.", TagsFix);

            foreach (var (number, playerTags) in tagsByPlayer)
                MppmReflection.ReplaceTags(number, PlayModeArguments.TagPrefix, playerTags);
            for (var number = 2; number <= players.Count; number++)
            {
                var wanted = number - 1 <= count;
                if (wanted != (players[number - 1].state != NotLaunched))
                    MppmReflection.SetActive(number, wanted);
            }

            var updated = MppmReflection.GetPlayers();
            var restartRequired = FindPlayersNeedingRestart(players, updated, count);
            return new
            {
                status = "updated",
                count,
                players = updated,
                restartRequired,
                hint = restartRequired.Count == 0
                    ? null
                    : "Running players apply new tags only after a restart: lower --count, wait until elympics get_virtual_players "
                    + $"shows them NotLaunched, then call elympics set_virtual_players --count {count} again.",
            };
        });

        /// <summary>Numbers of players that stay active (within <paramref name="count"/>), were already running, and had their Elympics: tags changed.</summary>
        /// <remarks>Deactivation is asynchronous, so a player being deactivated may still look running in <paramref name="after"/>.</remarks>
        internal static List<int> FindPlayersNeedingRestart(IReadOnlyList<MppmReflection.VirtualPlayer> before, IReadOnlyList<MppmReflection.VirtualPlayer> after, int count) =>
            after.Where(player => player.number >= 2 && player.number - 1 <= count)
                .Where(player => before.FirstOrDefault(old => old.number == player.number) is { } old
                    && old.state != NotLaunched
                    && !GetElympicsTags(old).ToHashSet(StringComparer.Ordinal).SetEquals(GetElympicsTags(player)))
                .Select(player => player.number)
                .ToList();

        private static IEnumerable<string> GetElympicsTags(MppmReflection.VirtualPlayer player) =>
            player.tags.Where(tag => tag.StartsWith(PlayModeArguments.TagPrefix, StringComparison.OrdinalIgnoreCase));

        private static List<(int number, List<string> tags)> ParseTags(string json)
        {
            var parsed = CliArgs.ParseJsonObject(json, "tags", "a JSON object", TagsFix, JObject.Parse);
            if (parsed == null)
                return new List<(int, List<string>)>();

            var result = new List<(int, List<string>)>();
            foreach (var property in parsed.Properties())
            {
                if (!int.TryParse(property.Name, out var number) || number < 2 || property.Value is not JArray array)
                    throw ElympicsCliErrors.InvalidArgumentException($"--tags has an invalid entry \"{property.Name}\".", TagsFix);
                var foreign = array.FirstOrDefault(tag => tag.Type != JTokenType.String || !((string)tag!).StartsWith(PlayModeArguments.TagPrefix, StringComparison.OrdinalIgnoreCase));
                if (foreign != null)
                    throw ElympicsCliErrors.InvalidArgumentException($"The tag {foreign.ToString(Formatting.None)} isn't a string that starts with {PlayModeArguments.TagPrefix}.", TagsFix);
                result.Add((number, array.Select(tag => (string)tag!).ToList()));
            }
            return result;
        }
    }
}
