using MessagePack;

namespace Elympics
{
    [Union(0, typeof(ElympicsSnapshot))]
    [Union(1, typeof(ElympicsRpcMessageList))]
    // Union 2 is taken by ElympicsServerHelloMessage (!632).
    [Union(3, typeof(ElympicsGameStartMessage))]
    [Union(4, typeof(ElympicsStartDelayMessage))]
    public interface IFromServer
    { }
}
