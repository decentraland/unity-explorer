using CommunicationData.URLHelpers;
using NUnit.Framework;
using System;

namespace DCL.WebRequests.Tests
{
    public class SceneFetchSchemeShould
    {
        private const string HTTPS_URL = "https://example.invalid/scene";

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
        [TestCase("other://example.invalid")]
        [TestCase("file:///unused")]
        public void RejectInvalidOrNonHttpsFinalUrl(string? url)
        {
            // Arrange
            var arguments = new CommonArguments(URLAddress.FromString(HTTPS_URL), allowedSchemes: CommonArguments.SchemePolicy.HttpsOnly);

            // Act and assert
            Assert.Throws<InvalidOperationException>(() => arguments.ValidateUrl(url));
        }

        [Test]
        public void PermitOnlyWebSchemesWhenLocalHttpIsEnabled()
        {
            // Arrange
            var arguments = new CommonArguments(URLAddress.FromString("http://example.invalid"), allowedSchemes: CommonArguments.SchemePolicy.HttpOrHttps);

            // Act and assert
            Assert.DoesNotThrow(() => arguments.ValidateUrl(HTTPS_URL));
            Assert.Throws<InvalidOperationException>(() => arguments.ValidateUrl("file:///unused"));
        }

        [Test]
        public void PreserveUnrestrictedRequestsOutsideTheScenePolicy()
        {
            // Arrange
            const string resource = "file:///unused";

            // Act
            CommonArguments arguments = resource;

            // Assert
            Assert.DoesNotThrow(() => arguments.ValidateUrl(resource));
        }
    }
}
