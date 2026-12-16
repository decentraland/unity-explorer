using Arch.Core;
using Cysharp.Threading.Tasks;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Utilities;
using ECS;
using ECS.Prioritization.Components;
using ECS.SceneLifeCycle.Components;
using ECS.SceneLifeCycle.SceneDefinition;
using ECS.SceneLifeCycle.Systems;
using ECS.StreamableLoading.Common;
using ECS.StreamableLoading.Common.Components;
using ECS.TestSuite;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine.Networking;

namespace DCL.SceneLifeCycle.Tests
{
    public class LoadFixedPointersShould : UnitySystemTestBase<LoadFixedPointersSystem>
    {
        private static readonly string[] URNs =
        {
            "urn:decentraland:entity:bafkreibjkvobh26w7quie46edcwgpngs2lctfgvq26twinfh4aepeehno4?=&baseUrl=https://sdk-team-cdn.decentraland.org/ipfs/",
            "urn:decentraland:entity:bafkreihh3b5zjpb252blfa6b2n5lpr63pl5tdwhcxjidxx6vpytjjhbxou?=&baseUrl=https://sdk-team-cdn.decentraland.org/ipfs/",
            "urn:decentraland:entity:bafkreidnrsziglqgwwdsvtyrdfltiobpymk3png56xieemixlprqbw5gru?=&baseUrl=https://sdk-team-cdn.decentraland.org/ipfs/",
            "urn:decentraland:entity:bafkreibk3kvp2mtujcfciothfbft6hf3kaveenzlef7xlwvqcr5udtk3be?=&baseUrl=https://sdk-team-cdn.decentraland.org/ipfs/",
            "urn:decentraland:entity:bafkreidvur64pwmywtjobkfdr6xl6chgh2tdgbutclkyb4hcvwtk2lizii?=&baseUrl=https://sdk-team-cdn.decentraland.org/ipfs/",
            "urn:decentraland:entity:bafkreiff5m4wv2pm6n4muiyy7p6yrohsqqnaggwhvcb2lzbbwiogpgkl2i?=&baseUrl=https://sdk-team-cdn.decentraland.org/ipfs/",
        };

        private IRealmData realmData;

        [SetUp]
        public void SetUp()
        {
            realmData = Substitute.For<IRealmData>();
            realmData.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.World));

            var urlsSource = Substitute.For<IDecentralandUrlsSource>();
            urlsSource.Url(Arg.Any<DecentralandUrl>()).Returns("https://test.decentraland.org/");

            system = new LoadFixedPointersSystem(world, realmData, urlsSource);
        }

        [Test]
        public void CreateCatalystPromises()
        {
            Entity e = world.Create(new RealmComponent(new RealmData(new TestIpfsRealm(URNs))));
            realmData.WorldManifest.Returns(WorldManifest.Empty);

            system.Update(0);

            // all promises should exist

            Assert.That(world.TryGet(e, out FixedScenePointers fixedPointers), Is.True);

            Assert.That(fixedPointers.Promises.Length, Is.EqualTo(URNs.Length));
            Assert.That(fixedPointers.Promises.Any(p => p.LoadingIntention.IpfsPath.EntityId == "bafkreibjkvobh26w7quie46edcwgpngs2lctfgvq26twinfh4aepeehno4"), Is.True);
            Assert.That(fixedPointers.Promises.Any(p => p.LoadingIntention.IpfsPath.EntityId == "bafkreihh3b5zjpb252blfa6b2n5lpr63pl5tdwhcxjidxx6vpytjjhbxou"), Is.True);
            Assert.That(fixedPointers.Promises.Any(p => p.LoadingIntention.IpfsPath.EntityId == "bafkreidnrsziglqgwwdsvtyrdfltiobpymk3png56xieemixlprqbw5gru"), Is.True);
            Assert.That(fixedPointers.Promises.Any(p => p.LoadingIntention.IpfsPath.EntityId == "bafkreibk3kvp2mtujcfciothfbft6hf3kaveenzlef7xlwvqcr5udtk3be"), Is.True);
            Assert.That(fixedPointers.Promises.Any(p => p.LoadingIntention.IpfsPath.EntityId == "bafkreidvur64pwmywtjobkfdr6xl6chgh2tdgbutclkyb4hcvwtk2lizii"), Is.True);
            Assert.That(fixedPointers.Promises.Any(p => p.LoadingIntention.IpfsPath.EntityId == "bafkreiff5m4wv2pm6n4muiyy7p6yrohsqqnaggwhvcb2lzbbwiogpgkl2i"), Is.True);
        }

        [Test]
        public void LoadListedWorldEntitiesByIdEvenWhenTerrainHasOccupiedParcels()
        {
            // Arrange
            var first = new ListedScene("bafyfirst", new int2(1, 2));
            using var manifest = WorldManifest.CreateListed(new Dictionary<int2, ListedScene>
            {
                [first.BaseParcel] = first,
                [new int2(1, 3)] = first,
                [new int2(2, 2)] = new ListedScene("bafysecond", new int2(2, 2)),
            }, first.BaseParcel);
            var urns = new[] { "urn:decentraland:entity:bafyfirst", "urn:decentraland:entity:bafysecond" };
            realmData.Ipfs.Returns(new TestIpfsRealm(urns));
            realmData.ScenesAreFixed.Returns(true);
            realmData.WorldManifest.Returns(manifest);
            Entity entity = world.Create(new RealmComponent(realmData));

            // Act
            system.Update(0);

            // Assert
            Assert.IsTrue(world.TryGet(entity, out FixedScenePointers pointers));
            Assert.IsFalse(pointers.ListPromise.HasValue);
            Assert.AreEqual(2, pointers.Promises.Length);
            Assert.AreEqual("bafyfirst", pointers.Promises[0].LoadingIntention.IpfsPath.EntityId);
            Assert.AreEqual("bafysecond", pointers.Promises[1].LoadingIntention.IpfsPath.EntityId);
        }

        [Test]
        public void CreateWorldPromises()
        {
            // Arrange
            var occupiedParcels = new[] { new int2(0, 0), new int2(1, 0), new int2(0, 1) };

            Entity e = world.Create(new RealmComponent(new RealmData(new TestIpfsRealm(URNs))));
            using var manifest = WorldManifest.Create(occupiedParcels);
            realmData.WorldManifest.Returns(manifest);
            realmData.RealmName.Returns("test-world");

            // Act
            system.Update(0);

            // Assert - FixedScenePointers with a list promise should exist
            Assert.That(world.TryGet(e, out FixedScenePointers fixedPointers), Is.True);
            Assert.That(fixedPointers.ListPromise, Is.Not.Null);

            // The pointer list should contain all occupied parcels from the manifest
            IReadOnlyList<int2> pointers = fixedPointers.ListPromise!.Value.LoadingIntention.Pointers;
            Assert.That(pointers.Count, Is.EqualTo(occupiedParcels.Length));

            foreach (int2 parcel in occupiedParcels)
                Assert.That(pointers.Contains(parcel), Is.True);

            // FixedPointerRegistryPromise flag should be present
            Assert.That(world.TryGet(e, out LoadFixedPointersSystem.FixedPointerRegistryPromise _), Is.True);
        }


        [Test]
        public async Task CreateSceneEntityFromLoadedPromises()
        {
            var ipfsRealm = new TestIpfsRealm();

            // create promises
            UniTask<AssetPromise<SceneEntityDefinition, GetSceneDefinition>>[] promises = URNs.Take(2)
                                                                                              .Select(async urn =>
                                                                                               {
                                                                                                   IpfsPath path = IpfsHelper.ParseUrn(urn);

                                                                                                   var promise = AssetPromise<SceneEntityDefinition, GetSceneDefinition>
                                                                                                      .Create(world, new GetSceneDefinition(new CommonLoadingArguments(), path), PartitionComponent.TOP_PRIORITY);

                                                                                                   // resolve it
                                                                                                   UnityWebRequestAsyncOperation request = UnityWebRequest.Get(ipfsRealm.ContentBaseUrl + path.EntityId).SendWebRequest();
                                                                                                   await request;

                                                                                                   world.Add(promise.Entity, StreamableLoadingState.Create(), new StreamableLoadingResult<SceneEntityDefinition>(
                                                                                                       JsonConvert.DeserializeObject<SceneEntityDefinition>(request.webRequest.downloadHandler.text)));

                                                                                                   return promise;
                                                                                               })
                                                                                              .ToArray();

            AssetPromise<SceneEntityDefinition, GetSceneDefinition>[] results = await promises;

            // Create realm + fixed pointers
            var processedScenePointers = ProcessedScenePointers.Create();
            using var _ = processedScenePointers.Value;
            world.Create(new RealmComponent(new RealmData(ipfsRealm)), new FixedScenePointers(results), processedScenePointers);

            system.Update(0);

            QueryDescription q = new QueryDescription().WithAll<SceneDefinitionComponent>();

            AssertAsSpan();

            void AssertAsSpan()
            {
                Span<Entity> entities = stackalloc Entity[2];
                world.GetEntities(in q, entities);

                var definitions = entities.ToArray().Select(e => world.Get<SceneDefinitionComponent>(e)).ToList();
                Assert.That(definitions.Any(d => d.IpfsPath.EntityId == "bafkreibjkvobh26w7quie46edcwgpngs2lctfgvq26twinfh4aepeehno4"), Is.True);
                Assert.That(definitions.Any(d => d.IpfsPath.EntityId == "bafkreihh3b5zjpb252blfa6b2n5lpr63pl5tdwhcxjidxx6vpytjjhbxou"), Is.True);
            }
        }
    }
}
