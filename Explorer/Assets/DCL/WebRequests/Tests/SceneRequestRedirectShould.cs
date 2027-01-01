using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using NUnit.Framework;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace DCL.WebRequests.Tests
{
    /// <summary>
    ///     A reserved port stands in for an address outside of the rules: the server that listens on it expects no requests.
    /// </summary>
    public class SceneRequestRedirectShould
    {
        private const string BODY = "{\"value\":1}";

        private static readonly IWebRequestController CONTROLLER = IWebRequestController.TEST;

        private LocalHttpServer target = null!;
        private LocalHttpServer reserved = null!;

        [SetUp]
        public void SetUp()
        {
            target = new LocalHttpServer((request, response) => LocalHttpServer.Respond(response, $"target {request.Method}"));
            reserved = new LocalHttpServer((_, response) => LocalHttpServer.Respond(response, "reserved"));
            SceneUrlPolicy.ReservePorts(reserved.Port, 1);
        }

        [TearDown]
        public void TearDown()
        {
            target.Dispose();
            reserved.Dispose();
        }

        [Test]
        public async Task FollowGetRedirect([Values(300, 301, 302, 303, 307, 308)] int code)
        {
            // Arrange
            using LocalHttpServer origin = RedirectTo($"{target.Url}/next?a=b", code);

            // Act
            string text = await GetAsync($"{origin.Url}/start");

            // Assert
            Assert.That(text, Is.EqualTo("target GET"));
            Assert.That(origin.Requests, Is.EqualTo(new[] { "GET /start" }));
            Assert.That(target.Requests, Is.EqualTo(new[] { "GET /next?a=b" }));
        }

        [TestCase(301, "GET /next")]
        [TestCase(302, "GET /next")]
        [TestCase(303, "GET /next")]
        [TestCase(307, "POST /next " + BODY)]
        [TestCase(308, "POST /next " + BODY)]
        public async Task RepeatPostBodyOnlyWhenTheCodeRequiresIt(int code, string expected)
        {
            // Arrange
            using LocalHttpServer origin = RedirectTo($"{target.Url}/next", code);

            // Act
            await PostAsync($"{origin.Url}/start");

            // Assert
            Assert.That(origin.Requests, Is.EqualTo(new[] { $"POST /start {BODY}" }));
            Assert.That(target.Requests, Is.EqualTo(new[] { expected }));
        }

        [Test]
        public async Task RepeatOtherMethodsWithTheirBody([Values("PUT", "PATCH", "DELETE")] string method, [Values(301, 302, 307, 308)] int code)
        {
            // Arrange
            using LocalHttpServer origin = RedirectTo($"{target.Url}/next", code);

            // Act
            await SendAsync(method, $"{origin.Url}/start");

            // Assert
            Assert.That(origin.Requests, Has.Length.EqualTo(1));
            Assert.That(origin.Requests[0], Does.StartWith($"{method} /start"));
            Assert.That(target.Requests, Is.EqualTo(new[] { origin.Requests[0].Replace("/start", "/next") }));
        }

        [Test]
        public async Task TurnOtherMethodsIntoGetOnSeeOther([Values("PUT", "PATCH", "DELETE")] string method)
        {
            // Arrange
            using LocalHttpServer origin = RedirectTo($"{target.Url}/next", 303);

            // Act
            await SendAsync(method, $"{origin.Url}/start");

            // Assert
            Assert.That(target.Requests, Is.EqualTo(new[] { "GET /next" }));
        }

        [Test]
        public async Task KeepGetForLaterRedirects([Values(301, 302, 303)] int firstCode, [Values(301, 302, 303, 307, 308)] int secondCode)
        {
            // Arrange
            using LocalHttpServer second = RedirectTo($"{target.Url}/next", secondCode);
            using LocalHttpServer first = RedirectTo($"{second.Url}/second", firstCode);

            // Act
            await PostAsync($"{first.Url}/first");

            // Assert
            Assert.That(first.Requests, Is.EqualTo(new[] { $"POST /first {BODY}" }));
            Assert.That(second.Requests, Is.EqualTo(new[] { "GET /second" }));
            Assert.That(target.Requests, Is.EqualTo(new[] { "GET /next" }));
        }

        [TestCase("Authorization", false)]
        [TestCase("authorization", false)]
        [TestCase("Cookie", false)]
        [TestCase("X-Test", true)]
        public async Task RepeatHeaderAtAnotherOriginUnlessItIsBoundToTheFirst(string header, bool expected)
        {
            // Arrange
            const string VALUE = "name=value";
            using var other = new LocalHttpServer((request, response) => LocalHttpServer.Respond(response, $"[{request.Headers[header]}]"));
            using LocalHttpServer origin = RedirectTo($"{other.Url}/next", 302);

            // Act
            string text = await GetWithHeaderAsync($"{origin.Url}/start", header, VALUE);

            // Assert
            Assert.That(text, Is.EqualTo(expected ? $"[{VALUE}]" : "[]"));
        }

        [TestCase("Authorization")]
        [TestCase("Cookie")]
        public async Task RepeatEveryHeaderAtTheSameOrigin(string header)
        {
            // Arrange
            const string VALUE = "name=value";

            using var origin = new LocalHttpServer((request, response) =>
            {
                if (request.Path == "/start") LocalHttpServer.Redirect(response, 302, "/next");
                else LocalHttpServer.Respond(response, $"[{request.Headers[header]}]");
            });

            // Act
            string text = await GetWithHeaderAsync($"{origin.Url}/start", header, VALUE);

            // Assert
            Assert.That(text, Is.EqualTo($"[{VALUE}]"));
        }

        [TestCase("Authorization", "[]")]
        [TestCase("Cookie", "[]")]
        [TestCase("X-Test", "[name=value]")]
        public async Task NotRepeatOriginBoundHeaderAfterReturningFromAnotherOrigin(string header, string expected)
        {
            // Arrange
            const string START = "/start?";

            using var origin = new LocalHttpServer((request, response) =>
            {
                if (request.Path.StartsWith(START, StringComparison.Ordinal)) LocalHttpServer.Redirect(response, 302, request.Path.Substring(START.Length));
                else LocalHttpServer.Respond(response, $"[{request.Headers[header]}]");
            });

            using LocalHttpServer other = RedirectTo($"{origin.Url}/end", 302);

            // Act
            string text = await GetWithHeaderAsync($"{origin.Url}{START}{other.Url}/middle", header, "name=value");

            // Assert
            Assert.That(text, Is.EqualTo(expected));
            Assert.That(other.Requests, Is.EqualTo(new[] { "GET /middle" }));
        }

        [Test]
        public async Task ResolveRelativeLocation()
        {
            // Arrange
            using var origin = new LocalHttpServer(static (request, response) =>
            {
                if (request.Path == "/folder/start") LocalHttpServer.Redirect(response, 302, "next");
                else LocalHttpServer.Respond(response, request.Path);
            });

            // Act
            string text = await GetAsync($"{origin.Url}/folder/start");

            // Assert
            Assert.That(text, Is.EqualTo("/folder/next"));
        }

        [Test]
        public async Task StopGetBeforeDisallowedAddress([Values(301, 302, 303, 307, 308)] int code)
        {
            // Arrange
            using LocalHttpServer origin = RedirectTo($"{reserved.Url}/next", code);

            // Act
            InvalidOperationException? rejection = await CatchRejectionAsync(GetAsync($"{origin.Url}/start"));

            // Assert
            Assert.That(rejection?.Message, Does.Contain("redirect"));
            Assert.That(origin.Requests, Has.Length.EqualTo(1));
            Assert.That(reserved.Requests, Is.Empty);
        }

        [Test]
        public async Task StopPostBeforeDisallowedAddress([Values(301, 302, 303, 307, 308)] int code)
        {
            // Arrange
            using LocalHttpServer origin = RedirectTo($"{reserved.Url}/next", code);

            // Act
            InvalidOperationException? rejection = await CatchRejectionAsync(PostAsync($"{origin.Url}/start"));

            // Assert
            Assert.That(rejection?.Message, Does.Contain("redirect"));
            Assert.That(origin.Requests, Has.Length.EqualTo(1));
            Assert.That(reserved.Requests, Is.Empty);
        }

        [Test]
        public async Task StopBeforeDisallowedAddressAfterSeveralRedirects()
        {
            // Arrange
            using LocalHttpServer second = RedirectTo($"{reserved.Url}/next", 307);
            using LocalHttpServer first = RedirectTo($"{second.Url}/second", 307);

            // Act
            InvalidOperationException? rejection = await CatchRejectionAsync(PostAsync($"{first.Url}/first"));

            // Assert
            Assert.That(rejection, Is.Not.Null);
            Assert.That(second.Requests, Is.EqualTo(new[] { $"POST /second {BODY}" }));
            Assert.That(reserved.Requests, Is.Empty);
        }

        [TestCase("file:///unused")]
        [TestCase("ftp://example.com")]
        public async Task StopBeforeNonWebScheme(string location)
        {
            // Arrange
            using LocalHttpServer origin = RedirectTo(location, 302);

            // Act
            InvalidOperationException? rejection = await CatchRejectionAsync(GetAsync($"{origin.Url}/start"));

            // Assert
            Assert.That(rejection?.Message, Does.Contain("redirect"));
        }

        [Test]
        public async Task StopAtRedirectLimit()
        {
            // Arrange
            using var origin = new LocalHttpServer(static (_, response) => LocalHttpServer.Redirect(response, 302, "/again"));
            UnityWebRequestException? failure = null;

            // Act
            try { await GetAsync($"{origin.Url}/start"); }
            catch (UnityWebRequestException e) { failure = e; }

            // Assert
            Assert.That(failure, Is.Not.Null);
            Assert.That(origin.Requests, Has.Length.EqualTo(RequestRedirect.MAX_COUNT + 1));
        }

        [Test]
        public async Task SendNothingWhenOriginalAddressIsDisallowed()
        {
            // Act
            InvalidOperationException? rejection = await CatchRejectionAsync(GetAsync($"{reserved.Url}/start"));

            // Assert
            Assert.That(rejection, Is.Not.Null);
            Assert.That(reserved.Requests, Is.Empty);
        }

        [Test]
        public async Task LeaveUnrestrictedRequestsUnaffected()
        {
            // Arrange
            using LocalHttpServer origin = RedirectTo($"{reserved.Url}/next", 302);

            // Act
            string text = await GetAsync($"{origin.Url}/start", CommonArguments.SchemePolicy.Any);

            // Assert
            Assert.That(text, Is.EqualTo("reserved"));
            Assert.That(reserved.Requests, Is.EqualTo(new[] { "GET /next" }));
        }

        private static LocalHttpServer RedirectTo(string location, int code) =>
            new ((_, response) => LocalHttpServer.Redirect(response, code, location));

        private static CommonArguments Arguments(string url, CommonArguments.SchemePolicy policy) =>
            new (URLAddress.FromString(url), RetryPolicy.NONE, allowedSchemes: policy);

        private static async Task<string> GetAsync(string url, CommonArguments.SchemePolicy policy = CommonArguments.SchemePolicy.HttpOrHttps) =>
            await CONTROLLER.GetAsync(Arguments(url, policy), CancellationToken.None, ReportCategory.GENERIC_WEB_REQUEST, suppressErrors: true).StoreTextAsync();

        private static async Task<string> GetWithHeaderAsync(string url, string header, string value) =>
            await CONTROLLER.GetAsync(Arguments(url, CommonArguments.SchemePolicy.HttpOrHttps), CancellationToken.None, ReportCategory.GENERIC_WEB_REQUEST,
                                 new WebRequestHeadersInfo().Add(header, value))
                            .StoreTextAsync();

        private static async Task SendAsync(string method, string url)
        {
            CommonArguments arguments = Arguments(url, CommonArguments.SchemePolicy.HttpOrHttps);
            GenericPostArguments body = GenericPostArguments.CreateJson(BODY);

            switch (method)
            {
                case "PUT":
                    await CONTROLLER.PutAsync<WebRequestUtils.NoOp<GenericPutRequest>, WebRequestUtils.NoResult>(arguments, new WebRequestUtils.NoOp<GenericPutRequest>(), body,
                        CancellationToken.None, ReportCategory.GENERIC_WEB_REQUEST);
                    break;
                case "PATCH":
                    await CONTROLLER.PatchAsync<WebRequestUtils.NoOp<GenericPatchRequest>, WebRequestUtils.NoResult>(arguments, new WebRequestUtils.NoOp<GenericPatchRequest>(), body,
                        CancellationToken.None, ReportCategory.GENERIC_WEB_REQUEST);
                    break;
                case "DELETE":
                    await CONTROLLER.DeleteAsync<WebRequestUtils.NoOp<GenericDeleteRequest>, WebRequestUtils.NoResult>(arguments, new WebRequestUtils.NoOp<GenericDeleteRequest>(), body,
                        CancellationToken.None, ReportCategory.GENERIC_WEB_REQUEST);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(method), method, null);
            }
        }

        private static async Task<string> PostAsync(string url) =>
            await CONTROLLER.PostAsync(Arguments(url, CommonArguments.SchemePolicy.HttpOrHttps), GenericPostArguments.CreateJson(BODY), CancellationToken.None, ReportCategory.GENERIC_WEB_REQUEST)
                            .StoreTextAsync();

        private static async Task<InvalidOperationException?> CatchRejectionAsync(Task request)
        {
            try { await request; }
            catch (InvalidOperationException e) { return e; }

            return null;
        }
    }
}
