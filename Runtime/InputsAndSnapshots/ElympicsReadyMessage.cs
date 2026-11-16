using MessagePack;

namespace Elympics
{
    /// <summary>Sent by a player to confirm a successful launch. See <see cref="IElympics.MarkReady"/>.</summary>
    [MessagePackObject]
    public class ElympicsReadyMessage : IToServer
    {
        /// <summary>The client's prediction tick when the message was sent. The server starts the game counting from it.</summary>
        [Key(0)] public long Tick { get; set; }
    }
}
