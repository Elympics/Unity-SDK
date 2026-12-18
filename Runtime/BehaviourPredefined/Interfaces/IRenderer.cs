namespace Elympics
{
    public interface IRenderer
    {
        /// <summary>
        /// Called every Unity frame while the client is ticking, after any ElympicsUpdate of that frame (<see cref="RenderData.FirstFrame"/> marks the frame after a tick). Called on <see cref="ElympicsClient"/> only.
        /// </summary>
        /// <param name="renderData">Current render frame data <see cref="RenderData"/>></param>
        void Render(in RenderData renderData);
    }

    public readonly struct RenderData
    {
        /// <summary>Normalized time value between when current tick should have started and when next tick should start.</summary>
        /// <remarks>
        /// When <see cref="FirstFrame"/> is true, this value will usually be close to 0.
        /// It will then grow larger with each call to <see cref="IRenderer.Render"/> until it approaches 1,
        /// at which point new tick is processed, and the process starts over.
        /// </remarks>

        public float Alpha { get; init; }

        /// <summary>
        /// True if it is the first callback after ElympicsUpdate.
        /// </summary>
        public bool FirstFrame { get; init; }

        /// <summary>
        /// True on the first render after the state jumped (first snapshot, a reconcile that corrected a misprediction or re-anchored the client, reconnect, a replay seek other than to the current tick or the next one): draw the new state without interpolating.
        /// </summary>
        public bool Snap { get; init; }
    }
}
