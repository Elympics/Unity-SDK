using MessagePack;

namespace Elympics
{
    /// <summary>Sent by a player to confirm a successful launch. See <see cref="IElympics.MarkReady"/>.</summary>
    [MessagePackObject]
    public class ElympicsReadyMessage : IToServer
    {
        /// <summary>
        /// The client's prediction tick when the message was sent, or null from older SDK versions.
        /// For the last player's message, the server counts the start delay from it, unless it arrives late or too far ahead.
        /// </summary>
        [Key(0)] public long? Tick { get; set; }
    }
}
