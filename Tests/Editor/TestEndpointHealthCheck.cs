#nullable enable

using System.Collections;
using System.Linq;
using System.Threading;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Editor.Config;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Elympics.Editor.Tests
{
    public class TestEndpointHealthCheck
    {
        private const string Api = "https://api.test/v2";
        private const string GameServers = "https://gs.test";
        private const string Regions = "{\"Regions\":[{\"Name\":\"warsaw\"},{\"Name\":\"ashburn\"}]}";

        private FakeTransport _transport = null!;
        private EditorApiScope _scope = null!;

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _scope = new EditorApiScope(_transport);
        }

        [TearDown]
        public void TearDown() => _scope.Dispose();

        [UnityTest]
        public IEnumerator ApiIsUpWhenItListsTheRegions() => UniTask.ToCoroutine(async () =>
        {
            var status = await EndpointHealthCheck.CheckApiAsync(Api, CancellationToken.None);

            Assert.That(status.IsUp, Is.True);
            Assert.That(_transport.Requests.Single().Url, Is.EqualTo($"{Api}/Regions/unity-format"));
        });

        [UnityTest]
        public IEnumerator HttpErrorShowsItsCode() => UniTask.ToCoroutine(async () =>
        {
            _transport.Respond = _ => FakeTransport.Status(530, "");

            var status = await EndpointHealthCheck.CheckPlatformAsync("https://platform.test/v2/platform", CancellationToken.None);

            Assert.That((status.IsUp, status.Text), Is.EqualTo(((bool?)false, "HTTP 530")));
            Assert.That(_transport.Requests.Single().Url, Is.EqualTo("https://platform.test/v2/platform/health"));
        });

        [UnityTest]
        public IEnumerator LobbyIsUpWhenItAnswersBelow500() => UniTask.ToCoroutine(async () =>
        {
            _transport.Respond = _ => FakeTransport.Status(404, "");
            Assert.That((await EndpointHealthCheck.CheckLobbyAsync("https://lobby.test", CancellationToken.None)).IsUp, Is.True);

            _transport.Respond = _ => FakeTransport.Status(502, "");
            Assert.That((await EndpointHealthCheck.CheckLobbyAsync("https://lobby.test", CancellationToken.None)).IsUp, Is.False);

            _transport.Respond = _ => FakeTransport.ConnectionError("Cannot resolve destination host");
            Assert.That((await EndpointHealthCheck.CheckLobbyAsync("https://lobby.test", CancellationToken.None)).Text, Is.EqualTo("Didn't connect"));
        });

        [UnityTest]
        public IEnumerator WrongUrlIsNotRequested() => UniTask.ToCoroutine(async () =>
        {
            Assert.That((await EndpointHealthCheck.CheckApiAsync("api.test", CancellationToken.None)).Text, Is.EqualTo("Wrong URL"));
            Assert.That((await EndpointHealthCheck.CheckLobbyAsync("ftp://lobby.test", CancellationToken.None)).Text, Is.EqualTo("Wrong URL"));
            Assert.That(_transport.Requests, Is.Empty);
        });

        [UnityTest]
        public IEnumerator GameServersAreCheckedPerRegionHost() => UniTask.ToCoroutine(async () =>
        {
            _transport.Respond = request => request.Url.Contains("ashburn")
                ? FakeTransport.ConnectionError("timeout")
                : FakeTransport.Ok(Regions);

            var status = await EndpointHealthCheck.CheckGameServersAsync(GameServers, Api, CancellationToken.None);

            Assert.That((status.IsUp, status.Text), Is.EqualTo(((bool?)false, "warsaw up, ashburn down")));
            Assert.That(_transport.Requests.Select(request => request.Url).Skip(1),
                Is.EquivalentTo(new[] { "https://warsaw-gs.test/health", "https://ashburn-gs.test/health" }));
        });

        [UnityTest]
        public IEnumerator RegionThatIsNoHostLabelIsDown() => UniTask.ToCoroutine(async () =>
        {
            _transport.Respond = _ => FakeTransport.Ok("{\"Regions\":[{\"Name\":\"warsaw\"},{\"Name\":\"us east\"},{\"Name\":\"us/east\"},{\"Name\":\"a@b\"}]}");

            var status = await EndpointHealthCheck.CheckGameServersAsync(GameServers, Api, CancellationToken.None);

            Assert.That((status.IsUp, status.Text), Is.EqualTo(((bool?)false, "warsaw up, us east down, us/east down, a@b down")));
            Assert.That(_transport.Requests.Select(request => request.Url).Skip(1), Is.EqualTo(new[] { "https://warsaw-gs.test/health" }));
        });

        [UnityTest]
        public IEnumerator GameServersNeedTheRegionsFromTheApi() => UniTask.ToCoroutine(async () =>
        {
            _transport.Respond = _ => FakeTransport.ConnectionError("timeout");

            var status = await EndpointHealthCheck.CheckGameServersAsync(GameServers, Api, CancellationToken.None);

            Assert.That(status.IsUp, Is.False);
            Assert.That(_transport.Requests, Has.Count.EqualTo(1));
        });
    }
}
