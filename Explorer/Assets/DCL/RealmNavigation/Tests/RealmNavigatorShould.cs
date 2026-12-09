using Arch.Core;
using CommunicationData.URLHelpers;
using DCL.Diagnostics;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.PerformanceAndDiagnostics.Analytics;
using DCL.PrivateWorlds;
using DCL.RealmNavigation.LoadingOperation;
using DCL.RealmNavigation.TeleportOperations;
using DCL.SceneLoadingScreens.LoadingScreen;
using DCL.Utilities;
using ECS;
using ECS.Prioritization.Components;
using ECS.SceneLifeCycle;
using ECS.SceneLifeCycle.Realm;
using NSubstitute;
using NUnit.Framework;
using System;
using UnityEngine;

namespace DCL.RealmNavigation.Tests
{
    public class RealmNavigatorShould
    {
        private const string GATEWAYED_REALM = "https://gateway.decentraland.org/worlds-content-server/world/foo.dcl.eth";
        private const string PUBLIC_REALM = "https://worlds-content-server.decentraland.org/world/foo.dcl.eth";

        private World world = null!;
        private RealmNavigator navigator = null!;

        [SetUp]
        public void SetUp()
        {
            world = World.Create();

            IIpfsRealm ipfsRealm = Substitute.For<IIpfsRealm>();
            ipfsRealm.CatalystBaseUrl.Returns(URLDomain.FromString(GATEWAYED_REALM));

            IRealmData realmData = Substitute.For<IRealmData>();
            realmData.Configured.Returns(true);
            realmData.Ipfs.Returns(ipfsRealm);
            realmData.PublicBaseUrl.Returns(URLDomain.FromString(PUBLIC_REALM));

            IRealmController realmController = Substitute.For<IRealmController>();
            realmController.CurrentDomain.Returns(URLDomain.FromString(GATEWAYED_REALM));
            realmController.RealmData.Returns(realmData);

            ILoadingStatus loadingStatus = Substitute.For<ILoadingStatus>();
            var noOperations = new SequentialLoadingOperation<TeleportParams>(loadingStatus, Array.Empty<ILoadingOperation<TeleportParams>>(), ReportCategory.REALM);

            navigator = new RealmNavigator(
                Substitute.For<ILoadingScreen>(),
                realmController,
                Substitute.For<IDecentralandUrlsSource>(),
                world,
                new ObjectProxy<Entity>(),
                new CameraSamplingData(),
                loadingStatus,
                Substitute.For<ILandscape>(),
                Substitute.For<IAnalyticsController>(),
                noOperations,
                noOperations,
                Substitute.For<IWorldAccessGate>(),
                Substitute.For<IScenesCache>(),
                new StartParcel(Vector2Int.zero));
        }

        [TearDown]
        public void TearDown() =>
            world.Dispose();

        [TestCase(GATEWAYED_REALM)]
        [TestCase(PUBLIC_REALM)]
        public void RecogniseTheCurrentRealmByEitherOfItsUrls(string realm)
        {
            // Act
            bool isCurrent = navigator.IsAlreadyOnRealm(URLDomain.FromString(realm));

            // Assert
            Assert.IsTrue(isCurrent);
        }

        [Test]
        public void NotRecogniseAnotherRealm()
        {
            // Act
            bool isCurrent = navigator.IsAlreadyOnRealm(URLDomain.FromString("https://worlds-content-server.decentraland.org/world/bar.dcl.eth"));

            // Assert
            Assert.IsFalse(isCurrent);
        }
    }
}
