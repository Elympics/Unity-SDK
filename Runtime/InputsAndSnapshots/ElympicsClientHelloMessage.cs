using MessagePack;

namespace Elympics
{
    /// <summary>Sent by a player after each connect, so the server can check that both sides can spawn the same prefabs.</summary>
    [MessagePackObject]
    public class ElympicsClientHelloMessage : IToServer
    {
        /// <summary>The player's prefab registry hash, as <see cref="UnityEngine.Hash128.ToString"/>.</summary>
        [Key(0)] public string PrefabRegistryHash;
    }
}
