using Cysharp.Threading.Tasks;
using DCL.WebRequests;
using NSubstitute;
using NUnit.Framework;
using SceneRunner.Scene.ExceptionsHandling;
using SceneRuntime.Apis.Modules;
using System;
using System.Threading;

namespace SceneRuntime.Tests
{
    public class WebSocketApiWrapperShould
    {
        private const int SOCKET_ID = 1;

        private IWebSocketApi api = null!;
        private CancellationTokenSource disposeCts = null!;

        [SetUp]
        public void SetUp()
        {
            api = Substitute.For<IWebSocketApi>();
            api.ConnectAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(UniTask.CompletedTask);
            disposeCts = new CancellationTokenSource();
        }

        [TearDown]
        public void TearDown() =>
            disposeCts.Dispose();

        [TestCase("wss://example.com/socket", CommonArguments.SchemePolicy.HttpsOnly, true)]
        [TestCase("wss://example.com/socket", CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase("ws://example.com/socket", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("ws://localhost:3000/socket", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("wss://127.0.0.1:3000/socket", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("ws://localhost:3000/socket", CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase("ws://127.0.0.1:3000/socket", CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase("ws://localhost:8123/socket", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("ws://127.0.0.1:1473/socket", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("file:///unused", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("https://example.com", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        public void ConnectOnlyToAddressesAvailableToScene(string url, CommonArguments.SchemePolicy policy, bool expected)
        {
            // Arrange
            var wrapper = new WebSocketApiWrapper(api, Substitute.For<IJavaScriptApiExceptionsHandler>(), disposeCts, policy);

            // Act
            try { wrapper.ConnectAsync(SOCKET_ID, url); }
            catch (ArgumentNullException)
            {
                // A promise can't be created without a script engine
            }

            // Assert
            _ = api.Received(expected ? 1 : 0).ConnectAsync(SOCKET_ID, url, Arg.Any<CancellationToken>());
            Assert.That(api.ReceivedCalls(), expected ? Is.Not.Empty : Is.Empty);
        }
    }
}
