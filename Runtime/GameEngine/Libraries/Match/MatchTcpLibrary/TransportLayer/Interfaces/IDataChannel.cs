#nullable enable
using System;

namespace MatchTcpLibrary.TransportLayer.Interfaces
{
    internal interface IDataChannel : IDisposable
    {
        string Label { get; }

        bool IsConnected { get; }
        event Action? Disconnected;
        event Action<byte[]>? DataReceived;
        event Action<string>? Error;

        void CreateAndBind();
        void Send(byte[] payload);
        void Disconnect();
    }
}
