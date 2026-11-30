using MessagePack;

namespace Elympics
{
    /// <summary>
    /// Sent reliably by the server to the one human player who isn't ready, until the start is scheduled, and again after a reconnect.
    /// That player's client adds the delay to its ready tick to predict the game start.
    /// </summary>
    [MessagePackObject]
    public class ElympicsStartDelayMessage : IFromServer
    {
        /// <summary>The number of ticks from the tick of the player's ready message to the game start.</summary>
        [Key(0)] public long DelayTicks { get; set; }
    }
}
