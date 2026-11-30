using MessagePack;

namespace Elympics
{
    /// <summary>Sent reliably by the server to every connected human player once the game start is scheduled, and again after a reconnect.</summary>
    [MessagePackObject]
    public class ElympicsGameStartMessage : IFromServer
    {
        /// <summary>The tick the game starts at. See <see cref="IElympics.GameStartTick"/>.</summary>
        [Key(0)] public long StartTick { get; set; }
    }
}
