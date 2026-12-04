using MessagePack;

namespace Elympics
{
    /// <summary>The server's reply to <see cref="ElympicsClientHelloMessage"/>, so the player can check its prefab registry too.</summary>
    [MessagePackObject]
    public class ElympicsServerHelloMessage : IFromServer
    {
        /// <summary>The server's prefab registry hash, as <see cref="UnityEngine.Hash128.ToString"/>.</summary>
        [Key(0)] public string PrefabRegistryHash;
    }
}
