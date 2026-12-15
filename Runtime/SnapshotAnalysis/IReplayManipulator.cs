namespace Elympics.SnapshotAnalysis
{
    public interface IReplayManipulator
    {
        void LoadReplay(IReplayManipulatorClient replayClient, SnapshotReplayData replay);
        /// <summary>Called when the match is torn down. The manipulator must not keep the client given to <see cref="LoadReplay"/>.</summary>
        void UnloadReplay();
        void SetCurrentTick(long tick);
    }

    public interface IReplayManipulatorClient
    {
        void SetIsPlaying(bool isPlaying);
        void JumpToTick(long tick);
    }
}
