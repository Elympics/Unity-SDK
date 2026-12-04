#nullable enable

using System;
using System.Collections;
using System.Text.RegularExpressions;
using Elympics.Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Elympics.Editor.Tests
{
    public class TestInsecureHttpNotAllowed
    {
        private InsecureHttpOption _previousOption;

        [SetUp]
        public void SetUp() => _previousOption = PlayerSettings.insecureHttpOption;

        [TearDown]
        public void TearDown() => PlayerSettings.insecureHttpOption = _previousOption;

        [UnityTest]
        public IEnumerator SignalingToAnotherHostOverRefusedHttpFailsWithTheFix() => UniTask.ToCoroutine(async () =>
        {
            PlayerSettings.insecureHttpOption = InsecureHttpOption.NotAllowed;
            // 192.0.2.0/24 is reserved for documentation, so nothing answers if the request does go out.
            var client = new HttpSignalingClient(new Uri("http://192.0.2.1:9102/v2"), Guid.Empty, default);
            LogAssert.Expect(LogType.Exception, new Regex(nameof(InsecureHttpNotAllowedException)));

            InsecureHttpNotAllowedException? caught = null;
            try
            {
                _ = await client.PostOfferAsync(default, TimeSpan.FromSeconds(2));
            }
            catch (InsecureHttpNotAllowedException e)
            {
                caught = e;
            }

            Assert.That(caught, Is.Not.Null);
            Assert.That(caught!.Message, Does.Contain("Allow downloads over HTTP").And.Contain("Fix:"));
        });
    }
}
