using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Elympics.Tests.Parameters
{
    [Category("Parameters")]
    [TestFixture]
    internal class TestApplicationParameters
    {
        private Parameter[] _parameters;

        [OneTimeSetUp]
        public void ScanParameters()
        {
            _parameters = typeof(ParameterList).GetFields(BindingFlags.Instance | BindingFlags.Public)
                .Select(x => x.GetValue(ApplicationParameters.Parameters) as Parameter)
                .Where(p => p is not null)
                .ToArray();
        }

        [Test]
        public void ParametersShouldHaveNoValueAndZeroPriorityAfterProvidingEmptyInput()
        {
            var envVariables = new Dictionary<string, string>();
            var arguments = Array.Empty<string>();
            var urlQuery = new NameValueCollection();
            var elympicsUrlQuery = new NameValueCollection();

            var initializationResult = ApplicationParameters.Parameters.Initialize(envVariables, arguments, urlQuery, elympicsUrlQuery);

            Assert.IsTrue(initializationResult);
            Assert.IsTrue(ApplicationParameters.Parameters.Initialized);
            foreach (var parameter in _parameters)
            {
                Assert.IsNull(parameter.GetRawValue());
                Assert.IsNull(parameter.GetValueAsString());
                Assert.Zero(parameter.Priority);
            }
        }

        [Test]
        public void PlayPadLobbyParametersAreReadFromEnvironmentVariables()
        {
            var envVariables = new Dictionary<string, string>
            {
                { "ELYMPICS_LOBBY", "https://lobby.example/v2/lobby" },
            };

            Assert.IsTrue(ApplicationParameters.Parameters.Initialize(envVariables, Array.Empty<string>(), new NameValueCollection(), new NameValueCollection()));

            Assert.That(ApplicationParameters.Parameters.LobbyEndpoint.GetValue(), Is.EqualTo(new Uri("https://lobby.example/v2/lobby")));
        }

        [Test]
        public void EndpointFromUrlQueryIsAcceptedForElympicsHosts()
        {
            var urlQuery = new NameValueCollection { { "elympicsLobby", "https://lobby.stg.elympics.ai" } };

            Assert.IsTrue(ApplicationParameters.Parameters.Initialize(new Dictionary<string, string>(), Array.Empty<string>(), urlQuery, new NameValueCollection()));

            Assert.That(ApplicationParameters.Parameters.LobbyEndpoint.GetValue(), Is.EqualTo(new Uri("https://lobby.stg.elympics.ai")));
        }

        [TestCase("https://evil.example")]
        [TestCase("http://lobby.elympics.ai")]
        [TestCase("https://elympics.ai.evil.com")]
        [TestCase("https://x@evil.com")]
        [TestCase("https://elympics.ai")]
        [TestCase("https://x.elympics.ai:443@evil.com")]
        [TestCase("https://x.elympics.ai%5C@evil.com")]
        [TestCase("https://evil.com#@x.elympics.ai")]
        [TestCase("https://evil.com?@x.elympics.ai")]
        [TestCase("https://evil.com/\\@x.elympics.ai")]
        public void EndpointFromUrlQueryIsRejectedForOtherHosts(string value)
        {
            var urlQuery = new NameValueCollection { { "elympicsLobby", value } };

            LogAssert.Expect(LogType.Exception, new Regex("Error parsing the value of application parameter"));

            Assert.IsFalse(ApplicationParameters.Parameters.Initialize(new Dictionary<string, string>(), Array.Empty<string>(), urlQuery, new NameValueCollection()));
        }

        [Test]
        public void EndpointFromElympicsUrlQueryIsRejectedForOtherHosts()
        {
            var elympicsUrlQuery = new NameValueCollection { { "elympicsApi", "https://evil.example" } };

            LogAssert.Expect(LogType.Exception, new Regex("Error parsing the value of application parameter"));

            Assert.IsFalse(ApplicationParameters.Parameters.Initialize(new Dictionary<string, string>(), Array.Empty<string>(), new NameValueCollection(), elympicsUrlQuery));
        }

        [Test]
        public void PlatformEndpointFromUrlQueryIsAcceptedForJoyflickHosts()
        {
            var urlQuery = new NameValueCollection { { "elympicsPlatform", "https://api-eu-stg.joyflick.com/v2/platform" } };

            Assert.IsTrue(ApplicationParameters.Parameters.Initialize(new Dictionary<string, string>(), Array.Empty<string>(), urlQuery, new NameValueCollection()));

            Assert.That(ApplicationParameters.Parameters.PlatformEndpoint.GetValue(), Is.EqualTo(new Uri("https://api-eu-stg.joyflick.com/v2/platform")));
        }

        [Test]
        public void ApiEndpointFromUrlQueryIsRejectedForJoyflickHosts()
        {
            var urlQuery = new NameValueCollection { { "elympicsApi", "https://api-eu-stg.joyflick.com" } };

            LogAssert.Expect(LogType.Exception, new Regex("Error parsing the value of application parameter"));

            Assert.IsFalse(ApplicationParameters.Parameters.Initialize(new Dictionary<string, string>(), Array.Empty<string>(), urlQuery, new NameValueCollection()));
        }

        [TestCase("https://evil.example")]
        [TestCase("http://localhost:8080")]
        public void EndpointFromEnvironmentVariableOrCommandLineIsNotRestricted(string value)
        {
            var envVariables = new Dictionary<string, string> { { "ELYMPICS_LOBBY", value } };
            Assert.IsTrue(ApplicationParameters.Parameters.Initialize(envVariables, Array.Empty<string>(), new NameValueCollection(), new NameValueCollection()));
            Assert.That(ApplicationParameters.Parameters.LobbyEndpoint.GetValue(), Is.EqualTo(new Uri(value)));

            Assert.IsTrue(ApplicationParameters.Parameters.Initialize(new Dictionary<string, string>(), new[] { "--elympics-lobby=" + value }, new NameValueCollection(), new NameValueCollection()));
            Assert.That(ApplicationParameters.Parameters.LobbyEndpoint.GetValue(), Is.EqualTo(new Uri(value)));
        }

        public record OnlineModeTestCase(string[] EnvKeys, bool ShouldBeServer);
        private static List<OnlineModeTestCase> OnlineModeTestCases => new()
        {
            new OnlineModeTestCase(new[] { "ELYMPICS" }, true),
            new OnlineModeTestCase(Array.Empty<string>(), false),
        };

        [Test]
        public void ElympicsOnlineModeShouldBeChosenCorrectlyBasedOnProvidedEnvironmentVariables([ValueSource(nameof(OnlineModeTestCases))] OnlineModeTestCase testCase)
        {
            var envVariables = testCase.EnvKeys.ToDictionary(envKey => envKey, _ => "");
            var arguments = Array.Empty<string>();
            var urlQuery = new NameValueCollection();
            var elympicsUrlQuery = new NameValueCollection();

            var initializationResult = ApplicationParameters.Parameters.Initialize(envVariables, arguments, urlQuery, elympicsUrlQuery);

            Assert.IsTrue(initializationResult);
            Assert.IsTrue(ApplicationParameters.Parameters.Initialized);
            Assert.AreEqual(testCase.ShouldBeServer, ApplicationParameters.ShouldLoadElympicsOnlineServer);
        }
    }
}
