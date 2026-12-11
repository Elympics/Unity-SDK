using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class TickCallbackQueueTests
    {
        private TickCallbackQueue _queue;
        private List<string> _calls;

        [SetUp]
        public void SetUp()
        {
            _queue = new TickCallbackQueue();
            _calls = new List<string>();
        }

        [Test]
        public void CallbacksRunOnlyAtDispatchInArrivalOrder()
        {
            _queue.Enqueue(() => _calls.Add("a"));
            _queue.Enqueue(() => _calls.Add("b"));

            Assert.That(_calls, Is.Empty);
            _queue.Dispatch(CancellationToken.None);

            Assert.That(_calls, Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void EachCallbackRunsOnce()
        {
            _queue.Enqueue(() => _calls.Add("a"));

            _queue.Dispatch(CancellationToken.None);
            _queue.Dispatch(CancellationToken.None);

            Assert.That(_calls, Is.EqualTo(new[] { "a" }));
        }

        [Test]
        public void CallbackQueuedDuringDispatchWaitsForTheNextDispatch()
        {
            _queue.Enqueue(() =>
            {
                _calls.Add("a");
                _queue.Enqueue(() => _calls.Add("b"));
            });

            _queue.Dispatch(CancellationToken.None);
            Assert.That(_calls, Is.EqualTo(new[] { "a" }));

            _queue.Dispatch(CancellationToken.None);
            Assert.That(_calls, Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void ThrowingCallbackDoesNotStopTheNextOne()
        {
            _queue.Enqueue(() => throw new InvalidOperationException("test"));
            _queue.Enqueue(() => _calls.Add("b"));

            LogAssert.Expect(LogType.Exception, new Regex("test"));
            _queue.Dispatch(CancellationToken.None);

            Assert.That(_calls, Is.EqualTo(new[] { "b" }));
        }

        [Test]
        public void TerminalFlagIsSetByATerminalCallbackAndClearedByDispatch()
        {
            _queue.Enqueue(() => _calls.Add("a"));
            Assert.That(_queue.HasTerminal, Is.False);

            _queue.Enqueue(() => _calls.Add("b"), terminal: true);
            Assert.That(_queue.HasTerminal, Is.True);

            _queue.Dispatch(CancellationToken.None);
            Assert.That(_queue.HasTerminal, Is.False);
        }

        [Test]
        public void CancelledTokenDropsTheCallbacks()
        {
            using var cts = new CancellationTokenSource();
            _queue.Enqueue(() => _calls.Add("a"));
            cts.Cancel();

            _queue.Dispatch(cts.Token);
            _queue.Dispatch(CancellationToken.None);

            Assert.That(_calls, Is.Empty);
        }
    }
}
