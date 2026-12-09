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
