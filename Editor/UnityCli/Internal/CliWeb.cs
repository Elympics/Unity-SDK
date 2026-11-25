#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Editor.Communication;

namespace Elympics.Editor.UnityCli
{
    internal static class CliWeb
    {
        public const int DefaultTimeoutSeconds = 20;
        public const string TimeoutDescription = "Seconds to wait for the backend.";
        public const string GameIdDescription = "Elympics game ID. Defaults to the active game config's ID.";
        public const string ConfigGameIdDescription = "Elympics game ID of a game config in ElympicsConfig. Defaults to the active game.";

        private const string TimeoutFix = "check the Internet connection and retry with a larger --timeout_seconds (and the CLI's --timeout).";

        public static Task<object> RunAsync(int timeoutSeconds, Func<CancellationToken, UniTask<object>> body) =>
            CliRun.RunAsync(async () =>
            {
                RequirePositiveTimeout(timeoutSeconds);

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                try
                {
                    return await body(timeout.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    throw new ElympicsCliException(ElympicsCliErrors.NetworkTimeout, $"The Elympics backend didn't answer within {timeoutSeconds} s.", TimeoutFix);
                }
                catch (ElympicsEditorApiException e)
                {
                    throw Map(e);
                }
            });

        public static void RequirePositiveTimeout(int timeoutSeconds)
        {
            if (timeoutSeconds <= 0)
                throw ElympicsCliErrors.InvalidArgumentException("--timeout_seconds must be positive.", "pass e.g. --timeout_seconds 20.");
        }

        public static ElympicsCliException Map(ElympicsEditorApiException exception)
        {
            var (code, fix) = exception.Kind switch
            {
                EditorApiErrorKind.NotFound => (ElympicsCliErrors.RequestFailed, "check the game ID, or pass the ID of a game the Elympics cloud knows."),
                EditorApiErrorKind.Timeout => (ElympicsCliErrors.NetworkTimeout, "check the Internet connection and retry."),
                EditorApiErrorKind.Network => (ElympicsCliErrors.RequestFailed, "check the Internet connection and the endpoints reported by elympics_status, then retry."),
                _ => (ElympicsCliErrors.RequestFailed, "read the backend's message above, correct the arguments and retry."),
            };
            return new ElympicsCliException(code, exception.Message, fix, exception);
        }
    }
}
