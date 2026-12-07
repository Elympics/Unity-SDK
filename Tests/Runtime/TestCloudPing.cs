using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Elympics.Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Elympics.Tests
{
    [TestFixture]
    public class TestCloudPing
    {
        private const string WarsawUrl = "https://warsaw.test/health";
        private const string AshburnUrl = "https://ashburn.test/health";

        private FakeClock _clock;
        private FakeTransport _transport;
        private IRegionPingTransport _originalTransport;
        private IRegionPingClock _originalClock;

        [SetUp]
        public void SetUp()
        {
            _originalTransport = ElympicsCloudPing.Transport;
            _originalClock = ElympicsCloudPing.Clock;
            _clock = new FakeClock();
            _transport = new FakeTransport(_clock);
            ElympicsCloudPing.Transport = _transport;
            ElympicsCloudPing.Clock = _clock;
        }

        [TearDown]
        public void TearDown()
        {
            ElympicsCloudPing.Transport = _originalTransport;
            ElympicsCloudPing.Clock = _originalClock;
        }

        [UnityTest]
        public IEnumerator ClosestRegionIsTheOneWithTheLowestLatency() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateSuccess(100), CreateSuccess(60), CreateSuccess(60), CreateSuccess(60));
            _transport.Script(AshburnUrl, CreateSuccess(100), CreateSuccess(20), CreateSuccess(20), CreateSuccess(20));

            var result = await ElympicsCloudPing.ChooseClosestRegion(CreateRegions(("warsaw", WarsawUrl), ("ashburn", AshburnUrl)));

            Assert.AreEqual("ashburn", result.Region);
            Assert.AreEqual(20f, result.LatencyMs, 0.01f);
        });

        [UnityTest]
        public IEnumerator RegionsWithoutPingUrlAreSkipped() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateSuccess(50), CreateSuccess(50), CreateSuccess(50), CreateSuccess(50));

            var data = await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("warsaw", WarsawUrl), ("tokyo", null), ("dallas", "")));

            CollectionAssert.AreEqual(new[] { "warsaw" }, data.Keys);
            Assert.AreEqual(4, _transport.Requests.Count);
            Assert.IsTrue(_transport.Requests.All(x => x.StartsWith(WarsawUrl)));
        });

        [UnityTest]
        public IEnumerator ThrowsWhenNoRegionHasPingUrl() => UniTask.ToCoroutine(async () =>
        {
            var thrown = await CatchAsync(async () => await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("tokyo", null))));

            Assert.IsInstanceOf<ElympicsException>(thrown);
            Assert.AreEqual(0, _transport.Requests.Count);
        });

        [UnityTest]
        public IEnumerator ColdRequestIsDiscarded() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateSuccess(5), CreateSuccess(40), CreateSuccess(45), CreateSuccess(50));

            var data = await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("warsaw", WarsawUrl)));

            Assert.AreEqual(40, data["warsaw"].TotalMilliseconds, 0.01);
            Assert.AreEqual(4, _transport.Requests.Count);
        });

        [UnityTest]
        public IEnumerator MinimumOfWarmRequestsIsTaken() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateSuccess(500), CreateSuccess(80), CreateSuccess(30), CreateSuccess(70));

            var data = await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("warsaw", WarsawUrl)));

            Assert.AreEqual(30, data["warsaw"].TotalMilliseconds, 0.01);
        });

        [UnityTest]
        public IEnumerator FailedWarmRequestsDoNotCount() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateSuccess(500), CreateFailure(1), CreateSuccess(80), CreateFailure(1));

            var data = await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("warsaw", WarsawUrl)));

            Assert.AreEqual(80, data["warsaw"].TotalMilliseconds, 0.01);
        });

        [UnityTest]
        public IEnumerator RegionFailingTheColdRequestIsDroppedWithoutWarmRequests() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateFailure(2000), CreateFailure(2000));
            _transport.Script(AshburnUrl, CreateSuccess(100), CreateSuccess(20), CreateSuccess(20), CreateSuccess(20));

            var data = await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("warsaw", WarsawUrl), ("ashburn", AshburnUrl)));

            CollectionAssert.AreEqual(new[] { "ashburn" }, data.Keys);
            Assert.AreEqual(2, _transport.Requests.Count(x => x.StartsWith(WarsawUrl)));
        });

        [UnityTest]
        public IEnumerator RegionFailingTheColdRequestOnceIsKeptAfterRetry() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateFailure(2000), CreateSuccess(100), CreateSuccess(60), CreateSuccess(70), CreateSuccess(80));

            var data = await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("warsaw", WarsawUrl)));

            Assert.AreEqual(60, data["warsaw"].TotalMilliseconds, 0.01);
            Assert.AreEqual(5, _transport.Requests.Count);
        });

        [UnityTest]
        public IEnumerator ThrowsWhenEveryRegionFails() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateFailure(2000), CreateFailure(2000));
            _transport.Script(AshburnUrl, CreateFailure(2000), CreateFailure(2000));

            var thrown = await CatchAsync(async () => await ElympicsCloudPing.ChooseClosestRegion(CreateRegions(("warsaw", WarsawUrl), ("ashburn", AshburnUrl))));

            Assert.IsInstanceOf<ElympicsException>(thrown);
        });

        [UnityTest]
        public IEnumerator RequestsCarryCacheBustingQuery() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateSuccess(1), CreateSuccess(1), CreateSuccess(1), CreateSuccess(1));
            _transport.Script("https://q.test/health?a=1", CreateSuccess(1), CreateSuccess(1), CreateSuccess(1), CreateSuccess(1));

            _ = await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("warsaw", WarsawUrl), ("q", "https://q.test/health?a=1")));

            Assert.IsTrue(_transport.Requests.Where(x => x.StartsWith(WarsawUrl)).All(x => x.StartsWith(WarsawUrl + "?t=")));
            Assert.IsTrue(_transport.Requests.Where(x => x.StartsWith("https://q.test")).All(x => x.StartsWith("https://q.test/health?a=1&t=")));
        });

        [UnityTest]
        public IEnumerator SameRegionListedTwiceIsPingedOnce() => UniTask.ToCoroutine(async () =>
        {
            _transport.Script(WarsawUrl, CreateSuccess(1), CreateSuccess(1), CreateSuccess(1), CreateSuccess(1));

            var data = await ElympicsCloudPing.GetLatencyDataForRegions(CreateRegions(("warsaw", WarsawUrl), ("warsaw", WarsawUrl)));

            Assert.AreEqual(1, data.Count);
            Assert.AreEqual(4, _transport.Requests.Count);
        });

        [UnityTest]
        public IEnumerator EmptyAndNullRegionListsThrow() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsInstanceOf<ArgumentException>(await CatchAsync(async () => await ElympicsCloudPing.ChooseClosestRegion(new List<RegionResponseModel>())));
            Assert.IsInstanceOf<ArgumentNullException>(await CatchAsync(async () => await ElympicsCloudPing.ChooseClosestRegion((IList<RegionResponseModel>)null)));
            Assert.IsInstanceOf<ArgumentException>(await CatchAsync(async () => await ElympicsCloudPing.ChooseClosestRegion(Array.Empty<string>())));
            Assert.IsInstanceOf<ArgumentNullException>(await CatchAsync(async () => await ElympicsCloudPing.ChooseClosestRegion((IList<string>)null)));
        });

        private static (double DurationMs, bool Success) CreateSuccess(double durationMs) => (durationMs, true);
        private static (double DurationMs, bool Success) CreateFailure(double durationMs) => (durationMs, false);

        private static List<RegionResponseModel> CreateRegions(params (string Name, string UrlPing)[] regions) =>
            regions.Select(x => new RegionResponseModel { Name = x.Name, UrlPing = x.UrlPing }).ToList();

        private static async UniTask<Exception> CatchAsync(Func<UniTask> action)
        {
            try
            {
                await action();
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        private class FakeClock : IRegionPingClock
        {
            public double NowMs;
            public double GetTimestampMs() => NowMs;
        }

        private class FakeTransport : IRegionPingTransport
        {
            private readonly FakeClock _clock;
            private readonly Dictionary<string, Queue<(double DurationMs, bool Success)>> _scripts = new();

            public List<string> Requests { get; } = new();

            public FakeTransport(FakeClock clock) => _clock = clock;

            public void Script(string baseUrl, params (double DurationMs, bool Success)[] responses) =>
                _scripts[baseUrl] = new Queue<(double, bool)>(responses);

            public UniTask<bool> SendGet(string url)
            {
                Requests.Add(url);
                var script = _scripts.First(x => url.StartsWith(x.Key)).Value;
                var (durationMs, success) = script.Dequeue();
                _clock.NowMs += durationMs;
                return UniTask.FromResult(success);
            }
        }
    }
}
