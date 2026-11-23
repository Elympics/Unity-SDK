using NUnit.Framework;
using WebRtcWrapper;

namespace Elympics.Tests
{
    [TestFixture]
    internal class SdpLogRedactionTests
    {
        [Test]
        public void IcePasswordInRawSdpShouldBeMasked()
        {
            const string sdp = "v=0\r\na=ice-ufrag:abcd\r\na=ice-pwd:secretpassword123\r\na=fingerprint:sha-256 AA:BB\r\n";

            var redacted = SdpLogRedaction.Redact(sdp);

            Assert.AreEqual("v=0\r\na=ice-ufrag:abcd\r\na=ice-pwd:***\r\na=fingerprint:sha-256 AA:BB\r\n", redacted);
        }

        [Test]
        public void IcePasswordInJsonEscapedSdpShouldBeMasked()
        {
            const string json = "{\"type\":\"offer\",\"sdp\":\"v=0\\r\\na=ice-pwd:secretpassword123\\r\\na=ice-ufrag:abcd\"}";

            var redacted = SdpLogRedaction.Redact(json);

            Assert.AreEqual("{\"type\":\"offer\",\"sdp\":\"v=0\\r\\na=ice-pwd:***\\r\\na=ice-ufrag:abcd\"}", redacted);
        }

        [Test]
        public void EveryIcePasswordInDoubleEscapedSdpShouldBeMasked()
        {
            const string json = "{\"answer\":\"{\\\"sdp\\\":\\\"a=ice-pwd:session123\\\\r\\\\nm=application\\\\r\\\\na=ice-pwd:media456\\\\r\\\\n\\\"}\"}";

            var redacted = SdpLogRedaction.Redact(json);

            Assert.AreEqual("{\"answer\":\"{\\\"sdp\\\":\\\"a=ice-pwd:***\\\\r\\\\nm=application\\\\r\\\\na=ice-pwd:***\\\\r\\\\n\\\"}\"}", redacted);
        }

        [TestCase(null, "")]
        [TestCase("", "")]
        [TestCase("v=0\r\na=group:BUNDLE 0\r\n", "v=0\r\na=group:BUNDLE 0\r\n")]
        [TestCase("v=0\r\na=ice-ufrag:abcd\r\n", "v=0\r\na=ice-ufrag:abcd\r\n")]
        public void TextWithoutIcePasswordShouldBeUnchanged(string input, string expected) =>
            Assert.AreEqual(expected, SdpLogRedaction.Redact(input));
    }
}
