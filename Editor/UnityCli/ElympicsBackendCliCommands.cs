#nullable enable

using System.Linq;
using System.Threading.Tasks;
using Elympics.Editor.Communication;
using Unity.Pipeline.Commands;

namespace Elympics.Editor.UnityCli
{
    public static class ElympicsBackendCliCommands
    {
        [CliCommand(ElympicsCliNames.Group, "list_regions", "List the regions an Elympics game can run in, or every region of the Elympics cloud with --all true.",
            Tags = new[] { "elympics/backend" })]
        public static Task<object> ListRegions(
            [CliArg("game_id", CliWeb.GameIdDescription)] string gameId = "",
            [CliArg("all", "List every region of the Elympics cloud instead of the game's.")] bool all = false,
            [CliArg("timeout_seconds", CliWeb.TimeoutDescription)] int timeoutSeconds = CliWeb.DefaultTimeoutSeconds) =>
            CliWeb.RunAsync(timeoutSeconds, async ct =>
            {
                var resolvedGameId = all ? null : CliGames.ResolveGameId(gameId);
                var regions = await ElympicsEditorApi.GetRegionsAsync(resolvedGameId, timeoutSeconds, ct);
                return new { status = "ok", gameId = resolvedGameId, regions = regions.Select(region => new { id = region.Id, name = region.Name }).ToArray() };
            });
    }
}
