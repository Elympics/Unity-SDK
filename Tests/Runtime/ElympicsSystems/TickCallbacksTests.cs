using System;
using System.Collections.Concurrent;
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
    public class TickCallbacksTests
    {
        private ConcurrentQueue<Action> _queue;
        private List<string> _calls;

        [SetUp]
        public void SetUp()
        {
            _queue = new ConcurrentQueue<Action>();
            _calls = new List<string>();
        }

        private void Dispatch(CancellationToken token) => ElympicsBase.RunQueuedCallbacks(_queue, token);

        [Test]
        public void CallbacksRunOnlyAtDispatchInArrivalOrder()
        {
            _queue.Enqueue(() => _calls.Add("a"));
            _queue.Enqueue(() => _calls.Add("b"));

            Assert.That(_calls, Is.Empty);
            Dispatch(CancellationToken.None);

            Assert.That(_calls, Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void EachCallbackRunsOnce()
        {
            _queue.Enqueue(() => _calls.Add("a"));

            Dispatch(CancellationToken.None);
            Dispatch(CancellationToken.None);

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

            Dispatch(CancellationToken.None);
            Assert.That(_calls, Is.EqualTo(new[] { "a" }));

            Dispatch(CancellationToken.None);
            Assert.That(_calls, Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void ThrowingCallbackDoesNotStopTheNextOne()
        {
            _queue.Enqueue(() => throw new InvalidOperationException("test"));
            _queue.Enqueue(() => _calls.Add("b"));

            LogAssert.Expect(LogType.Exception, new Regex("test"));
            Dispatch(CancellationToken.None);

            Assert.That(_calls, Is.EqualTo(new[] { "b" }));
        }

        [Test]
        public void CancelledTokenDropsTheCallbacks()
        {
            using var cts = new CancellationTokenSource();
            _queue.Enqueue(() => _calls.Add("a"));
            cts.Cancel();

            Dispatch(cts.Token);
            Dispatch(CancellationToken.None);

            Assert.That(_calls, Is.Empty);
        }
    }
}
