using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Profiles;
using DCL.WebRequests;
using DCL.WebRequests.Tests;
using NSubstitute;
using NUnit.Framework;
using SceneRuntime.Apis.Modules.FetchApi;
using SceneRuntime.ScenePermissions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace CrdtEcsBridge.JsModulesImplementation.Tests
{
    public class SimpleFetchApiSchemeGuardShould
    {
        private const string BODY = "{\"value\":1}";

        private static readonly Dictionary<string, object> NO_HEADERS = new ();

        private LocalHttpServer backend = null!;
        private LocalHttpServer reserved = null!;
        private SimpleFetchApiImplementation fetchApi = null!;

        [SetUp]
        public void SetUp()
        {
            backend = new LocalHttpServer((request, response) =>
            {
                if (request.Path == "/redirect") LocalHttpServer.Redirect(response, 307, $"{reserved.Url}/next");
                else LocalHttpServer.Respond(response, $"{request.Method} {request.Body}".TrimEnd());
            });

            reserved = new LocalHttpServer(static (_, response) => LocalHttpServer.Respond(response, "reserved"));
            SceneUrlPolicy.ReservePorts(reserved.Port, 1);

            fetchApi = new SimpleFetchApiImplementation(new SceneShortInfo(Vector2Int.zero, "test"), new AllowEverythingJsApiPermissionsProvider(), Substitute.For<IProfileRepository>());
        }

        [TearDown]
        public void TearDown()
        {
            backend.Dispose();
            reserved.Dispose();
        }

        [Test]
        public async Task RejectUnsupportedAddressesInEveryMode(
            [Values("file://server/share/unused.txt", "file:////server/share/unused.txt", "ftp://example.com", "relative", "")] string url,
            [Values(CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpOrHttps)] CommonArguments.SchemePolicy policy)
        {
            // Arrange
            IWebRequestController controller = Substitute.For<IWebRequestController>();

            // Act
            bool isRejected = await IsRejectedBeforeDispatchAsync(FetchAsync("GET", url, policy, controller));

            // Assert
            Assert.That(isRejected, Is.True);
            Assert.That(controller.ReceivedCalls(), Is.Empty);
        }

        [TestCase("file:///C:/unused.txt")]
        [TestCase("http://example.com")]
        [TestCase("http://localhost:3000")]
        [TestCase("https://localhost:3000")]
        [TestCase("https://127.0.0.1")]
        public async Task RejectLocalAndPlainAddressesOutsideLocalPreview(string url)
        {
            // Arrange
            IWebRequestController controller = Substitute.For<IWebRequestController>();

            // Act
            bool isRejected = await IsRejectedBeforeDispatchAsync(FetchAsync("POST", url, CommonArguments.SchemePolicy.HttpsOnly, controller));

            // Assert
            Assert.That(isRejected, Is.True);
            Assert.That(controller.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task DispatchPublicHttpsWithTheRulesOfTheScene(
            [Values(CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpOrHttps)] CommonArguments.SchemePolicy policy)
        {
            // Arrange
            const string URL = "https://example.invalid/api";
            IWebRequestController controller = Substitute.For<IWebRequestController>();

            // Act
            await FetchAsync("GET", URL, policy, controller);

            // Assert
            _ = controller.Received(1)
                          .SendAsync<GenericGetRequest, GenericGetArguments, SimpleFetchAdHoc.GenerateResponseOp<GenericGetRequest>, ISimpleFetchApi.Response>(
                               Arg.Is<RequestEnvelope<GenericGetRequest, GenericGetArguments>>(e => e.CommonArguments.AllowedSchemes == policy && e.CommonArguments.URL.Value == URL),
                               Arg.Any<SimpleFetchAdHoc.GenerateResponseOp<GenericGetRequest>>(),
                               Arg.Any<long>(),
                               Arg.Any<IProgress<float>?>());
        }

        [TestCase("GET", "GET")]
        [TestCase("POST", "POST " + BODY)]
        public async Task ReachOwnBackendInLocalPreview(string method, string expected)
        {
            // Act
            ISimpleFetchApi.Response response = await FetchAsync(method, $"{backend.Url}/api", CommonArguments.SchemePolicy.HttpOrHttps, IWebRequestController.TEST);

            // Assert
            Assert.That(response.Ok, Is.True);
            Assert.That(response.Status, Is.EqualTo(200));
            Assert.That(response.Data, Is.EqualTo(expected));
        }

        [Test]
        public async Task ReadLocalFileInLocalPreview()
        {
            // Arrange
            string path = Path.GetTempFileName();

            try
            {
                File.WriteAllText(path, BODY);

                // Act
                ISimpleFetchApi.Response response = await FetchAsync("GET", new Uri(path).AbsoluteUri, CommonArguments.SchemePolicy.HttpOrHttps, IWebRequestController.TEST);

                // Assert
                Assert.That(response.Ok, Is.True);
                Assert.That(response.Status, Is.EqualTo(200));
                Assert.That(response.Data, Is.EqualTo(BODY));
            }
            finally { File.Delete(path); }
        }

        [TestCase("POST")]
        [TestCase("PUT")]
        [TestCase("DELETE")]
        [TestCase("PATCH")]
        public async Task RequestLocalFileOnlyWithGet(string method)
        {
            // Arrange
            IWebRequestController controller = Substitute.For<IWebRequestController>();
            ArgumentException? rejection = null;

            // Act
            try { await FetchAsync(method, "file:///C:/unused.txt", CommonArguments.SchemePolicy.HttpOrHttps, controller); }
            catch (ArgumentException e) { rejection = e; }

            // Assert
            Assert.That(rejection?.Message, Does.Contain("only with GET"));
            Assert.That(controller.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task RejectReservedPortInLocalPreview()
        {
            // Act
            bool isRejected = await IsRejectedBeforeDispatchAsync(FetchAsync("POST", $"{reserved.Url}/api", CommonArguments.SchemePolicy.HttpOrHttps, IWebRequestController.TEST));

            // Assert
            Assert.That(isRejected, Is.True);
            Assert.That(reserved.Requests, Is.Empty);
        }

        [TestCase("GET")]
        [TestCase("POST")]
        public async Task ReturnErrorResponseInsteadOfFollowingRedirectToDisallowedAddress(string method)
        {
            // Act
            ISimpleFetchApi.Response response = await FetchAsync(method, $"{backend.Url}/redirect", CommonArguments.SchemePolicy.HttpOrHttps, IWebRequestController.TEST);

            // Assert
            Assert.That(response.Ok, Is.False);
            Assert.That(response.Status, Is.EqualTo(0));
            Assert.That(response.Data, Is.Empty);
            Assert.That(response.Headers, Is.Null);
            Assert.That(response.Type, Is.EqualTo("error"));
            Assert.That(backend.Requests, Has.Length.EqualTo(1));
            Assert.That(reserved.Requests, Is.Empty);
        }

        private async Task<ISimpleFetchApi.Response> FetchAsync(string method, string url, CommonArguments.SchemePolicy policy, IWebRequestController controller) =>
            await fetchApi.FetchAsync(method, url, NO_HEADERS, method != "GET", BODY, "follow", 0, controller, CancellationToken.None, policy);

        private static async Task<bool> IsRejectedBeforeDispatchAsync(Task<ISimpleFetchApi.Response> request)
        {
            try { await request; }
            catch (Exception e) { return e.Message.Contains("Can't make a request to this address"); }

            return false;
        }
    }
}
