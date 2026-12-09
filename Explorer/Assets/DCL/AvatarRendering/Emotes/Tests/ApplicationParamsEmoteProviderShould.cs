using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using ECS.StreamableLoading.Common.Components;
using Global.AppArgs;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DCL.AvatarRendering.Emotes.Tests
{
    [TestFixture]
    public class ApplicationParamsEmoteProviderShould
    {
        private const string COLLECTION_ID = "1a2b3c4d-5e6f-4a8b-9c0d-1e2f3a4b5c6d";
        private const string BUILDER_DTOS_URL = "https://builder-api.decentraland.zone/v1/collections/[COL-ID]/items";
        private const string EXPECTED_URL = "https://builder-api.decentraland.zone/v1/collections/" + COLLECTION_ID + "/items";

        private IAppArgs appArgs = null!;
        private IEmoteProvider source = null!;
        private ApplicationParamsEmoteProvider provider = null!;

        [SetUp]
        public void SetUp()
        {
            appArgs = Substitute.For<IAppArgs>();
            source = Substitute.For<IEmoteProvider>();
            provider = new ApplicationParamsEmoteProvider(appArgs, source, BUILDER_DTOS_URL);
        }

        [Test]
        public async Task RequestBuilderCollectionWhenIdIsAGuid()
        {
            // Arrange
            GivenBuilderCollections(COLLECTION_ID);

            // Act
            await provider.GetTrimmedByParamsAsync(default(IEmoteProvider.OwnedEmotesRequestOptions), CancellationToken.None);

            // Assert
            _ = source.Received(1)
                      .GetTrimmedByParamsAsync(Arg.Any<IEmoteProvider.OwnedEmotesRequestOptions>(), Arg.Any<CancellationToken>(),
                          Arg.Any<List<ITrimmedEmote>?>(),
                          Arg.Is<CommonLoadingArguments?>(args => args.HasValue && args.Value.URL.Value == EXPECTED_URL),
                          true);
        }

        [TestCase("../../lands")]
        [TestCase("collections?id=1")]
        [TestCase(COLLECTION_ID + "#/items")]
        [TestCase("not-a-guid")]
        public async Task SkipBuilderCollectionWhenIdIsNotAGuid(string collectionId)
        {
            // Arrange
            GivenBuilderCollections(collectionId);

            // Act
            await provider.GetTrimmedByParamsAsync(default(IEmoteProvider.OwnedEmotesRequestOptions), CancellationToken.None);

            // Assert
            _ = source.DidNotReceive()
                      .GetTrimmedByParamsAsync(Arg.Any<IEmoteProvider.OwnedEmotesRequestOptions>(), Arg.Any<CancellationToken>(),
                          Arg.Any<List<ITrimmedEmote>?>(), Arg.Any<CommonLoadingArguments?>(), Arg.Any<bool>());
        }

        [Test]
        public async Task RequestOnlyTheValidCollectionsOfTheList()
        {
            // Arrange
            GivenBuilderCollections($"../../lands,{COLLECTION_ID},collections?id=1");

            // Act
            await provider.GetTrimmedByParamsAsync(default(IEmoteProvider.OwnedEmotesRequestOptions), CancellationToken.None);

            // Assert
            _ = source.Received(1)
                      .GetTrimmedByParamsAsync(Arg.Any<IEmoteProvider.OwnedEmotesRequestOptions>(), Arg.Any<CancellationToken>(),
                          Arg.Any<List<ITrimmedEmote>?>(), Arg.Any<CommonLoadingArguments?>(), true);
        }

        [TestCase(2, 1, 1, 1)]
        [TestCase(0, 1, 0, 1)]
        [TestCase(1, -1, 0, 0)]
        [TestCase(int.MaxValue, 2, 0, 0)]
        [TestCase(null, 1, 0, 2)]
        [TestCase(2, null, 0, 2)]
        public async Task PageThroughSelfPreviewMetadataWithoutLoadingBothBodyShapes(int? pageNum, int? pageSize, int expectedStart, int expectedCount)
        {
            appArgs.TryGetValue(AppArgsFlags.SELF_PREVIEW_EMOTES, out Arg.Any<string?>())
                   .Returns(call =>
                    {
                        call[1] = "wave,clap";
                        return true;
                    });

            IEmote[] emotes = { new Emote(), new Emote() };
            source.GetMetadataByPointersAsync(Arg.Any<IReadOnlyCollection<URN>>(), Arg.Any<CancellationToken>(), Arg.Any<List<IEmote>>())
                  .Returns(call =>
                   {
                       call.Arg<List<IEmote>>().AddRange(emotes);
                       return UniTask.CompletedTask;
                   });

            var options = new IEmoteProvider.OwnedEmotesRequestOptions(pageNum, pageSize, null, null, null);
            var page = await provider.GetTrimmedByParamsAsync(options, CancellationToken.None);
            Assert.That(page.totalAmount, Is.EqualTo(2));
            Assert.That(page.results, Is.EqualTo(new ArraySegment<IEmote>(emotes, expectedStart, expectedCount)));
        }

        private void GivenBuilderCollections(string collectionsCsv)
        {
            appArgs.TryGetValue(AppArgsFlags.SELF_PREVIEW_BUILDER_COLLECTIONS, out Arg.Any<string?>())
                   .Returns(call =>
                    {
                        call[1] = collectionsCsv;
                        return true;
                    });
        }
    }
}
