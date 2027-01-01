using Arch.Core;
using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Ipfs;
using DCL.SceneRunner.Scene;
using DCL.WebRequests;
using ECS;
using ECS.Prioritization.Components;
using ECS.SceneLifeCycle.Components;
using ECS.SceneLifeCycle.SceneDefinition;
using ECS.SceneLifeCycle.Systems;
using NSubstitute;
using NUnit.Framework;
using SceneRunner;
using SceneRunner.Scene;
using SceneRuntime.ScenePermissions;
using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace DCL.SceneLifeCycle.Tests
{
    public class LoadSceneSystemLogicShould
    {
        private const string LOCAL_REALM = "http://127.0.0.1:8000";
        private const string LOCAL_CONTENT = "http://127.0.0.1:8000/content/contents/";
        private const string REMOTE_REALM = "https://realm.example.com/main";
        private const string REMOTE_CONTENT = "https://realm.example.com/content/contents/";

        private World world = null!;
        private ISceneFactory sceneFactory = null!;
        private IWebRequestController webRequestController = null!;
        private ISceneData? createdSceneData;

        [SetUp]
        public void SetUp()
        {
            world = World.Create();
            webRequestController = Substitute.For<IWebRequestController>();
            createdSceneData = null;

            sceneFactory = Substitute.For<ISceneFactory>();

            sceneFactory.CreateSceneFromSceneDefinition(Arg.Do<ISceneData>(sceneData => createdSceneData = sceneData), Arg.Any<IJsApiPermissionsProvider>(), Arg.Any<IPartitionComponent>(), Arg.Any<CancellationToken>())
                        .Returns(_ => UniTask.FromResult(Substitute.For<ISceneFacade>()));
        }

        [TearDown]
        public void TearDown() =>
            world.Dispose();

        [TestCase(REMOTE_REALM, "file:///C:/unused/")]
        [TestCase(REMOTE_REALM, LOCAL_CONTENT)]
        [TestCase(REMOTE_REALM, "http://realm.example.com/content/contents/")]
        [TestCase(REMOTE_REALM, "https://192.168.1.10/contents/")]
        [TestCase(REMOTE_REALM, "https://realm.example.com")]
        [TestCase(REMOTE_REALM, "")]
        [TestCase(LOCAL_REALM, "file:///C:/unused/")]
        [TestCase(LOCAL_REALM, "http://127.0.0.1:8123/")]
        [TestCase(LOCAL_REALM, "http://192.168.1.10:8000/content/contents/")]
        public async Task RejectContentAddressUnavailableToTheRealm(string realm, string contentBase)
        {
            foreach (bool isLocalSceneDevelopment in new[] { false, true })
            {
                // Act
                InvalidOperationException? rejection = null;

                try { await LoadAsync(realm, contentBase, isLocalSceneDevelopment); }
                catch (InvalidOperationException e) { rejection = e; }

                // Assert
                Assert.That(rejection, Is.Not.Null);
                Assert.That(createdSceneData, Is.Null);
                Assert.That(webRequestController.ReceivedCalls(), Is.Empty);
            }
        }

        [TestCase(true, LOCAL_REALM, LOCAL_CONTENT, CommonArguments.SchemePolicy.HttpOrHttps, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase(false, LOCAL_REALM, LOCAL_CONTENT, CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase(true, LOCAL_REALM, REMOTE_CONTENT, CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase(true, REMOTE_REALM, REMOTE_CONTENT, CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(false, REMOTE_REALM, REMOTE_CONTENT, CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpsOnly)]
        public async Task ProvideSceneWithRulesOfTheRealm(bool isLocalSceneDevelopment, string realm, string contentBase, CommonArguments.SchemePolicy requestPolicy, CommonArguments.SchemePolicy contentPolicy)
        {
            // Act
            await LoadAsync(realm, contentBase, isLocalSceneDevelopment);

            // Assert
            Assert.That(createdSceneData, Is.Not.Null);
            Assert.That(createdSceneData!.RequestPolicy, Is.EqualTo(requestPolicy));
            Assert.That(createdSceneData.ContentPolicy, Is.EqualTo(contentPolicy));
        }

        [Test]
        public async Task LoadSceneWhileRealmIsNotConfigured()
        {
            // Act
            await LoadAsync(new RealmData(), REMOTE_CONTENT, false);

            // Assert
            Assert.That(createdSceneData, Is.Not.Null);
            Assert.That(createdSceneData!.RequestPolicy, Is.EqualTo(CommonArguments.SchemePolicy.HttpsOnly));
            Assert.That(createdSceneData.ContentPolicy, Is.EqualTo(CommonArguments.SchemePolicy.HttpsOnly));
        }

        private UniTask LoadAsync(string realm, string contentBase, bool isLocalSceneDevelopment)
        {
            IIpfsRealm ipfs = Substitute.For<IIpfsRealm>();
            ipfs.CatalystBaseUrl.Returns(URLDomain.FromString(realm));

            IRealmData realmData = Substitute.For<IRealmData>();
            realmData.Configured.Returns(true);
            realmData.Ipfs.Returns(ipfs);
            realmData.IsLocalSceneDevelopment.Returns(isLocalSceneDevelopment);

            return LoadAsync(realmData, contentBase, isLocalSceneDevelopment);
        }

        private async UniTask LoadAsync(IRealmData realmData, string contentBase, bool isLocalSceneDevelopment)
        {
            var definition = new SceneEntityDefinition("test-scene", new SceneMetadata
            {
                scene = new SceneMetadataScene { DecodedBase = Vector2Int.zero, DecodedParcels = new[] { Vector2Int.zero } },
            })
            {
                content = Array.Empty<ContentDefinition>(),
            };

            var intention = new GetSceneFacadeIntention(
                SceneDefinitionComponentFactory.CreateFromDefinition(definition, new IpfsPath(definition.id!, URLDomain.FromString(contentBase))),
                ISSDescriptor.NONE);

            var logic = new LoadSceneSystemLogic(webRequestController, realmData, URLDomain.EMPTY, isLocalSceneDevelopment);
            await logic.FlowAsync(world, sceneFactory, intention, ReportCategory.SCENE_LOADING, PartitionComponent.TOP_PRIORITY, CancellationToken.None);
        }
    }
}
