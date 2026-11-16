using NUnit.Framework;
using WebRtcWrapper;

namespace Elympics.Tests
{
    [TestFixture]
    internal class SdpLogRedactionTests
    {
        [Test]
        public void IceCredentialsInRawSdpShouldBeMasked()
        {
            const string sdp = "v=0\r\na=ice-ufrag:abcd\r\na=ice-pwd:secretpassword123\r\na=fingerprint:sha-256 AA:BB\r\n";

            var redacted = SdpLogRedaction.Redact(sdp);

            Assert.AreEqual("v=0\r\na=ice-ufrag:***\r\na=ice-pwd:***\r\na=fingerprint:sha-256 AA:BB\r\n", redacted);
        }

        [Test]
        public void IceCredentialsInJsonEscapedSdpShouldBeMasked()
        {
            const string json = "{\"type\":\"offer\",\"sdp\":\"v=0\\r\\na=ice-pwd:secretpassword123\\r\\na=ice-ufrag:abcd\"}";

            var redacted = SdpLogRedaction.Redact(json);

            Assert.AreEqual("{\"type\":\"offer\",\"sdp\":\"v=0\\r\\na=ice-pwd:***\\r\\na=ice-ufrag:***\"}", redacted);
        }

        [TestCase(null, "")]
        [TestCase("", "")]
        [TestCase("v=0\r\na=group:BUNDLE 0\r\n", "v=0\r\na=group:BUNDLE 0\r\n")]
        public void TextWithoutIceCredentialsShouldBeUnchanged(string input, string expected) =>
            Assert.AreEqual(expected, SdpLogRedaction.Redact(input));
    }
}
