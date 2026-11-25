#nullable enable

using System.Collections;
using System.Linq;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Editor.Communication;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Elympics.Editor.Tests
{
    public class TestElympicsEditorApi
    {
        private const string Api = "https://api.test/v2/api";

        private FakeTransport _transport = null!;
        private EditorApiScope _scope = null!;

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _scope = new EditorApiScope(_transport, Api);
        }

        [TearDown]
        public void TearDown() => _scope.Dispose();

        [UnityTest]
        public IEnumerator RegionsRoutesAreNotEscaped() => UniTask.ToCoroutine(async () =>
        {
            _transport.Respond = _ => FakeTransport.Ok("{\"Regions\":[]}");

            _ = await ElympicsEditorApi.GetRegionsAsync(string.Empty);
            _ = await ElympicsEditorApi.GetRegionsAsync("g1");

            Assert.That(_transport.Requests.Select(request => request.Url), Is.EqualTo(new[] { $"{Api}/Regions/unity-format", $"{Api}/Regions/game/g1/unity-format" }));
        });

        [UnityTest]
        public IEnumerator RegionsAreReadFromTheResponse() => UniTask.ToCoroutine(async () =>
        {
            _transport.Respond = _ => FakeTransport.Ok("{\"Regions\":[{\"Id\":\"r1\",\"Name\":\"Warsaw\"}]}");

            var regions = await ElympicsEditorApi.GetRegionsAsync(string.Empty);

            Assert.That(regions.Select(region => region.Name), Is.EqualTo(new[] { "Warsaw" }));
        });

        [UnityTest]
        public IEnumerator RegionsFailWithAKindOfTheError() => UniTask.ToCoroutine(async () =>
        {
            _transport.Respond = _ => FakeTransport.Status(404, "no such game");
            var notFound = Assert.ThrowsAsync<ElympicsEditorApiException>(async () => await ElympicsEditorApi.GetRegionsAsync("g1"));
            Assert.That(notFound!.Kind, Is.EqualTo(EditorApiErrorKind.NotFound));

            _transport.Respond = _ => FakeTransport.Status(500, "boom");
            var failed = Assert.ThrowsAsync<ElympicsEditorApiException>(async () => await ElympicsEditorApi.GetRegionsAsync("g1"));
            Assert.That(failed!.Kind, Is.EqualTo(EditorApiErrorKind.RequestFailed));

            _transport.Respond = _ => FakeTransport.ConnectionError("Request timeout");
            var timeout = Assert.ThrowsAsync<ElympicsEditorApiException>(async () => await ElympicsEditorApi.GetRegionsAsync("g1"));
            Assert.That(timeout!.Kind, Is.EqualTo(EditorApiErrorKind.Timeout));

            _transport.Respond = _ => FakeTransport.Ok("not json");
            var invalid = Assert.ThrowsAsync<ElympicsEditorApiException>(async () => await ElympicsEditorApi.GetRegionsAsync("g1"));
            Assert.That(invalid!.Kind, Is.EqualTo(EditorApiErrorKind.InvalidResponse));
        });

        [Test]
        public void BackendErrorTextHasNoControlCharactersAndIsTruncated()
        {
            var sanitized = ElympicsEditorApi.Sanitize("a\u001b[31mb" + new string('x', 600))!;

            Assert.That(sanitized, Does.StartWith("a [31mb"));
            Assert.That(sanitized, Does.EndWith("(truncated)"));
            Assert.That(sanitized.Any(char.IsControl), Is.False);
        }
    }
}
