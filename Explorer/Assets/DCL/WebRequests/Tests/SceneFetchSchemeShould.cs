using CommunicationData.URLHelpers;
using DCL.Diagnostics;
using DCL.WebRequests.RequestsHub;
using NUnit.Framework;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DCL.WebRequests.Tests
{
    public class SceneFetchSchemeShould
    {
        private const string HTTPS_URL = "https://example.invalid/scene";

        [TestCase(true)]
        [TestCase(false)]
        public async Task RejectDisallowedFinalUrlInController(bool successfulResponse)
        {
            // Arrange
            IWebRequestController controller = IWebRequestController.TEST;
            InitializeRequest<GenericGetArguments, GenericGetRequest> initialize =
                controller.RequestHub.RequestDelegateFor<GenericGetArguments, GenericGetRequest>();
            string path = Path.GetTempFileName();
            InvalidOperationException? rejection = null;

            try
            {
                // A temporary file and a missing file simulate both outcomes offline.
                File.WriteAllText(path, "test");
                string finalUrl = new Uri(successfulResponse ? path : path + ".missing").AbsoluteUri;
                var envelope = new RequestEnvelope<GenericGetRequest, GenericGetArguments>(
                    (string _, ref GenericGetArguments args) => initialize(finalUrl, ref args),
                    new CommonArguments(URLAddress.FromString(HTTPS_URL), RetryPolicy.NONE, allowedSchemes: CommonArguments.SchemePolicy.HttpsOnly),
                    default,
                    CancellationToken.None,
                    new ReportData(ReportCategory.GENERIC_WEB_REQUEST),
                    default,
                    signInfo: null);

                // Act
                await controller.SendAsync<GenericGetRequest, GenericGetArguments, WebRequestUtils.NoOp<GenericGetRequest>, WebRequestUtils.NoResult>(
                    envelope, default);
            }
            catch (InvalidOperationException e) { rejection = e; }
            finally { File.Delete(path); }

            // Assert
            Assert.That(rejection?.Message, Does.Contain("redirect").And.Contain("permitted web scheme"));
        }

        [TestCase("HTTPS://example.invalid")]
        [TestCase("https://example.invalid/next")]
        public void AcceptHttpsAtBothEnds(string url)
        {
            // Arrange
            var arguments = new CommonArguments(URLAddress.FromString(url), allowedSchemes: CommonArguments.SchemePolicy.HttpsOnly);

            // Act and assert
            Assert.DoesNotThrow(() => arguments.ValidateUrl(HTTPS_URL));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("https://")]
        [TestCase("http://example.invalid")]
        [TestCase("HTTP://example.invalid")]
        [TestCase("other://example.invalid")]
        [TestCase("file:///unused")]
        public void RejectInvalidOrNonHttpsFinalUrl(string? url)
        {
            // Arrange
            var arguments = new CommonArguments(URLAddress.FromString(HTTPS_URL), allowedSchemes: CommonArguments.SchemePolicy.HttpsOnly);

            // Act
            InvalidOperationException rejection = Assert.Throws<InvalidOperationException>(() => arguments.ValidateUrl(url));

            // Assert
            Assert.That(rejection.Message, Does.Contain("redirect").And.Not.Contain(HTTPS_URL));
        }

        [Test]
        public void PermitOnlyWebSchemesWhenLocalHttpIsEnabled()
        {
            // Arrange
            var arguments = new CommonArguments(URLAddress.FromString("http://example.invalid"), allowedSchemes: CommonArguments.SchemePolicy.HttpOrHttps);

            // Act and assert
            Assert.DoesNotThrow(() => arguments.ValidateUrl(HTTPS_URL));
            Assert.DoesNotThrow(() => arguments.ValidateUrl("HTTP://example.invalid/next"));
            Assert.Throws<InvalidOperationException>(() => arguments.ValidateUrl("http://"));
            Assert.Throws<InvalidOperationException>(() => arguments.ValidateUrl("file:///unused"));
        }

        [Test]
        public void PreserveUnrestrictedRequestsOutsideTheScenePolicy()
        {
            // Arrange
            const string RESOURCE = "file:///unused";

            // Act
            CommonArguments arguments = RESOURCE;

            // Assert
            Assert.DoesNotThrow(() => arguments.ValidateUrl(RESOURCE));
        }
    }
}
