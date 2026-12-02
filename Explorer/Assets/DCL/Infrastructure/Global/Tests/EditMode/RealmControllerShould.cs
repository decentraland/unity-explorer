using CommunicationData.URLHelpers;
using DCL.Browser;
using DCL.FeatureFlags;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Utility;
using NUnit.Framework;
using System.Collections.Generic;

namespace Global.Dynamic.Tests
{
    public class RealmControllerShould
    {
        [SetUp]
        public void SetUp() =>
            FeatureFlagsConfiguration.Reset();

        [TearDown]
        public void TearDown() =>
            FeatureFlagsConfiguration.Reset();

        [TestCase("https://gateway.decentraland.org/realm-provider-ea/main", "main", "realm-provider-ea.decentraland.org")]
        [TestCase("https://gateway.decentraland.org/worlds-content-server/world/foo.dcl.eth", "foo.dcl.eth", "worlds-content-server.decentraland.org/world/foo.dcl.eth")]
        public void ResolveTheRealmsOwnHostnameWhenItIsReachedThroughTheGateway(string gatewayedRealm, string realmName, string expectedHostname)
        {
            // Arrange
            InitializeGatewayFlag();
            GatewayUrlsSource urlsSource = GatewayUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);
            var publicRealm = URLDomain.FromString(urlsSource.GetOriginalUrl(gatewayedRealm));

            var about = new ServerAbout(
                new ServerConfiguration { realmName = realmName, scenesUrn = new List<string>(), localSceneParcels = new List<string>() },
                comms: new CommsInfo());

            // Act
            string hostname = RealmController.ResolveHostname(publicRealm, about, DecentralandEnvironment.Org, urlsSource.BaseDomain);

            // Assert
            Assert.AreEqual(expectedHostname, hostname);
        }

        private static void InitializeGatewayFlag()
        {
            var dto = new FeatureFlagsResultDto
            {
                flags = new Dictionary<string, bool> { [FeatureFlagsStrings.USE_GATEWAY] = true },
                variants = new Dictionary<string, FeatureFlagVariantDto>(),
            };

            FeatureFlagsConfiguration.Initialize(new FeatureFlagsConfiguration(dto));
        }
    }
}
