using CommunicationData.URLHelpers;
using DCL.Ipfs;
using NSubstitute;
using NUnit.Framework;
using System.Collections.Generic;
using Unity.Mathematics;

namespace ECS.Tests
{
    public class RealmDataShould
    {
        [TestCase(RealmKind.GenesisCity, true, true)]
        [TestCase(RealmKind.GenesisCity, false, false)]
        [TestCase(RealmKind.World, true, false)]
        [TestCase(RealmKind.LocalScene, true, false)]
        public void RequireGenesisAndAnActiveScenesRevisionForDiscoveredLayout(RealmKind kind, bool discovered, bool expected)
        {
            var ipfs = Substitute.For<IIpfsRealm>();
            var urns = new List<string>();
            if (kind == RealmKind.World) urns.Add("urn:decentraland:entity:bafyfirst");
            ipfs.SceneUrns.Returns(urns);
            using WorldManifest manifest = discovered
                ? WorldManifest.CreateFromActiveScenes(new[] { int2.zero }, "revision")
                : WorldManifest.Create(new[] { int2.zero });

            var realm = new RealmData();
            realm.Reconfigure(ipfs, URLDomain.EMPTY, "test", 1, string.Empty, string.Empty, string.Empty, kind == RealmKind.LocalScene, manifest);

            Assert.AreEqual(expected, realm.HasDiscoveredGenesisLayout());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DetermineSingleSceneFromListedWorldUrns(bool singleScene)
        {
            // Arrange
            var ipfs = Substitute.For<IIpfsRealm>();
            var urns = new List<string> { "urn:decentraland:entity:bafyfirst" };
            var first = new ListedScene("bafyfirst", new int2(1, 4));
            var scenes = new Dictionary<int2, ListedScene>
            {
                [first.BaseParcel] = first,
                [new int2(2, 4)] = first,
            };

            if (!singleScene)
            {
                urns.Add("urn:decentraland:entity:bafysecond");
                scenes.Add(new int2(4, 4), new ListedScene("bafysecond", new int2(4, 4)));
            }

            ipfs.SceneUrns.Returns(urns);
            using var manifest = WorldManifest.CreateListed(scenes, first.BaseParcel);
            var realm = new RealmData();

            // Act
            realm.Reconfigure(ipfs, URLDomain.EMPTY, "test-world", 1, string.Empty, string.Empty, string.Empty, false, manifest);

            // Assert
            Assert.AreEqual(singleScene, realm.SingleScene);
        }
    }
}
