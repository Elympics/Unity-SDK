namespace Elympics
{
    /// <summary>Receives the game start on the server and on player clients, for visuals only. See <see cref="IElympics.MarkReady"/>.</summary>
    public interface IGameStartHandler : IObservable
    {
        /// <summary>
        /// Called once, on the first tick from <see cref="IElympics.GameStartTick"/> on, before <see cref="IUpdatable.ElympicsUpdate"/>.
        /// </summary>
        /// <remarks>
        /// Use it for visuals only. Start gameplay by checking <see cref="IElympics.IsGameStarted"/> in <see cref="IUpdatable.ElympicsUpdate"/>:
        /// this call isn't repeated when a client resimulates across the start, and isn't made for objects spawned after the start.
        /// The server calls it exactly at <paramref name="startTick"/>. A client that learns about the start late calls it on its first predicted tick after that.
        /// A client that predicts the start (see <see cref="IElympics.MarkReady"/>) calls it at its predicted start, which the server may move later.
        /// A replay client (<see cref="IElympics.IsReplay"/>) calls it again after a seek to a tick before the start.
        /// Inputs, <see cref="ElympicsMonoBehaviour.ElympicsInstantiate"/> and <see cref="ElympicsMonoBehaviour.ElympicsDestroy"/> aren't available here.
        /// </remarks>
        /// <param name="startTick">The tick the game started at.</param>
        void OnGameStarted(long startTick);

        /// <summary>
        /// Called on a client, once, when the server's start differs from the one the client predicted (see <see cref="IElympics.MarkReady"/>).
        /// <see cref="IElympics.GameStartTick"/> is already the server's value then, and <see cref="OnGameStarted"/> may have run at the predicted tick.
        /// </summary>
        /// <remarks>Optional: the default does nothing.</remarks>
        /// <param name="predictedStartTick">The tick this client predicted.</param>
        /// <param name="actualStartTick">The tick the server scheduled.</param>
        void OnGameStartMoved(long predictedStartTick, long actualStartTick)
        { }
    }
}
