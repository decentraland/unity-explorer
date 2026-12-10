using CommunicationData.URLHelpers;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.WebRequests;
using Global.Dynamic;
using NSubstitute;
using NUnit.Framework;
using System.Threading;
using System.Threading.Tasks;

namespace Global.Tests.EditMode
{
    public class WorldManifestProviderShould
    {
        private static readonly URLDomain REALM = URLDomain.FromString("https://example.org");

        /// <summary>
        ///     The genesis manifest is decentraland's own static artifact. A --base-domain deployment's realm can carry
        ///     one of Genesis City's realm names without being that city, so the fetch must not happen at all — issuing
        ///     it would describe the wrong world rather than merely waste a request.
        /// </summary>
        [TestCase("main")]
        [TestCase("baldr")]
        public async Task SkipTheGenesisFetchEntirelyForACustomDeployment(string realmName)
        {
            // Arrange
            IWebRequestController webRequestController = Substitute.For<IWebRequestController>();
            var provider = new WorldManifestProvider(webRequestController, Substitute.For<IDecentralandUrlsSource>(), discoverGenesisLayout: true);
            var about = new ServerAbout();
            about.configurations.realmName = realmName;

            // Act
            var result = await provider.FetchWorldManifestAsync(REALM, about, DecentralandEnvironment.Custom, false, CancellationToken.None);

            // Assert
            Assert.IsTrue(result.Manifest.IsEmpty, "a custom deployment has no genesis manifest");
            CollectionAssert.IsEmpty(webRequestController.ReceivedCalls(), "no request may be issued for it");
        }

        /// <summary>
        ///     A realm that is neither a genesis realm nor a world has no manifest in any environment, so this pins the
        ///     no-request outcome as the shared baseline rather than something specific to a custom deployment.
        /// </summary>
        [Test]
        public async Task SkipTheFetchForARealmThatIsNeitherGenesisNorAWorld()
        {
            // Arrange
            IWebRequestController webRequestController = Substitute.For<IWebRequestController>();
            var provider = new WorldManifestProvider(webRequestController, Substitute.For<IDecentralandUrlsSource>(), discoverGenesisLayout: true);
            var about = new ServerAbout();
            about.configurations.realmName = "some-private-catalyst";

            // Act
            var result = await provider.FetchWorldManifestAsync(REALM, about, DecentralandEnvironment.Org, false, CancellationToken.None);

            // Assert
            Assert.IsTrue(result.Manifest.IsEmpty);
            CollectionAssert.IsEmpty(webRequestController.ReceivedCalls());
        }
    }
}
