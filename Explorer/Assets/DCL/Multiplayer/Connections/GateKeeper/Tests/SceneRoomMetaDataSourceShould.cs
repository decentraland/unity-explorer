using Arch.Core;
using Cysharp.Threading.Tasks;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Multiplayer.Connections.GateKeeper.Meta;
using DCL.Utility.Types;
using DCL.Web3.Identities;
using ECS;
using NSubstitute;
using NUnit.Framework;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;
using Utility;

namespace DCL.Multiplayer.Connections.GateKeeper.Tests
{
    public class SceneRoomMetaDataSourceShould
    {
        [TestCase(2, "bafyfirst", 1, 4)]
        [TestCase(3, null, 0, 0)]
        public async Task ResolveListedWorldParcelsLocally(int x, string? expectedId, int baseX, int baseY)
        {
            // Arrange
            using var world = World.Create();
            var scene = new ListedScene("bafyfirst", new int2(1, 4));
            using var manifest = WorldManifest.CreateListed(new Dictionary<int2, ListedScene>
            {
                [scene.BaseParcel] = scene,
                [new int2(2, 4)] = scene,
                [new int2(4, 4)] = new ListedScene("bafysecond", new int2(4, 4)),
            }, scene.BaseParcel);

            var realm = Substitute.For<IRealmData>();
            realm.WorldManifest.Returns(manifest);
            var source = new SceneRoomMetaDataSource(realm, Substitute.For<IExposedTransform>(), world, false,
                Substitute.For<IDecentralandUrlsSource>(), Substitute.For<IWeb3IdentityCache>());
            var input = new MetaData.Input("test-world", new Vector2Int(x, 4));

            // Act
            UniTask<Result<MetaData>> request = source.MetaDataAsync(input, CancellationToken.None);

            // Assert
            Assert.AreEqual(UniTaskStatus.Succeeded, request.Status);
            Result<MetaData> result = await request;
            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual(expectedId, result.Value.sceneId);
            Assert.AreEqual(new Vector2Int(baseX, baseY), result.Value.BaseParcel);
            Assert.AreEqual($"{x},4", result.Value.parcel);
        }
    }
}
