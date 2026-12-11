using System;
using System.Collections.Generic;
using System.Threading;
using Elympics.Core.Logger;

#nullable enable

namespace Elympics
{
    /// <summary>
    /// Game callbacks raised off the tick (often on network threads), run in arrival order at the tick's dispatch point, like RPCs.
    /// </summary>
    internal sealed class TickCallbackQueue
    {
        private readonly object _lock = new();
        private List<Action> _pending = new();
        private List<Action> _dispatching = new();
        private bool _hasTerminal;

        /// <summary>True once a queued callback means no tick may follow (a failure, a disconnect or the match end).</summary>
        public bool HasTerminal
        {
            get
            {
                lock (_lock)
                    return _hasTerminal;
            }
        }

        public void Enqueue(Action callback, bool terminal = false)
        {
            lock (_lock)
            {
                _pending.Add(callback);
                _hasTerminal |= terminal;
            }
        }

        /// <summary>Runs the callbacks queued so far. Callbacks queued meanwhile wait for the next dispatch. A throwing callback doesn't stop the next one.</summary>
        public void Dispatch(CancellationToken token)
        {
            lock (_lock)
            {
                if (_pending.Count == 0)
                    return;
                (_pending, _dispatching) = (_dispatching, _pending);
                _hasTerminal = false;
            }

            try
            {
                foreach (var callback in _dispatching)
                {
                    if (token.IsCancellationRequested)
                        return;
                    try
                    {
                        callback();
                    }
                    catch (Exception e)
                    {
                        ElympicsLogger.LogException(e);
                    }
                }
            }
            finally
            {
                _dispatching.Clear();
            }
        }
    }
}
