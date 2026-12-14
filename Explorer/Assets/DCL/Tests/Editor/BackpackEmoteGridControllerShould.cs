using Arch.Core;
using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.AvatarRendering.Emotes;
using DCL.AvatarRendering.Emotes.Equipped;
using DCL.AvatarRendering.Loading.Components;
using DCL.AvatarRendering.Thumbnails.Systems;
using DCL.AvatarRendering.Thumbnails.Utils;
using DCL.AvatarRendering.Wearables;
using DCL.Backpack;
using DCL.Backpack.BackpackBus;
using DCL.Backpack.EmotesSection;
using DCL.Backpack.Gifting.Services.PendingTransfers;
using DCL.Browser;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.UI;
using ECS.StreamableLoading.Common.Components;
using ECS.StreamableLoading.Textures;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Pool;
using Object = UnityEngine.Object;
using TexturePromise = ECS.StreamableLoading.Common.AssetPromise<ECS.StreamableLoading.Textures.TextureData, ECS.StreamableLoading.Textures.GetTextureIntention>;

namespace DCL.Tests.Editor
{
    public class BackpackEmoteGridControllerShould
    {
        private GameObject host = null!;
        private Sprite sprite = null!;
        private UniTaskCompletionSource<Sprite> firstPageArtwork = null!;
        private UniTaskCompletionSource<Sprite> secondPageArtwork = null!;
        private BackpackEventBus eventBus = null!;
        private BackpackSortDropdownView sort = null!;
        private BackpackEmoteGridController grid = null!;
        private EmotesView section = null!;
        private List<IEmote> emotes = null!;
        private IThumbnailProvider thumbnails = null!;
        private int availableBaseCount;
        private bool ownedUnavailable;
        private readonly List<ITrimmedEmote> ownedEmotes = new ();
        private MemoryEmotesStorage storage = null!;
        private UniTaskCompletionSource? ownedGate;
        private UniTaskCompletionSource? baseGate;

        [SetUp]
        public void SetUp()
        {
            availableBaseCount = 0;
            ownedUnavailable = false;
            ownedEmotes.Clear();
            ownedGate = null;
            baseGate = null;
            eventBus = new BackpackEventBus();
            host = new GameObject();
            host.SetActive(false);
            firstPageArtwork = new UniTaskCompletionSource<Sprite>();
            secondPageArtwork = new UniTaskCompletionSource<Sprite>();
            sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.zero);

            GameObject backpack = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/DCL/Backpack/Assets/Backpack.prefab"), host.transform);
            section = backpack.GetComponentInChildren<EmotesView>(true);
            var itemPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/DCL/Backpack/Assets/BackpackEmoteGridItem.prefab").GetComponent<BackpackEmoteGridItemView>();
            var pageButton = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/DCL/UI/Assets/PageButton.prefab").GetComponent<PageButtonView>();
            var pool = new ObjectPool<BackpackEmoteGridItemView>(() => Object.Instantiate(itemPrefab, section.GridView.transform));

            emotes = Enumerable.Range(1, 17).Select(index => CreateEmote($"urn:decentraland:off-chain:base-emotes:{index}", $"Emote {index}")).ToList();
            storage = new MemoryEmotesStorage();
            storage.SetBaseEmotesUrns(emotes.Select(emote => emote.GetUrn()).ToList());

            var provider = Substitute.For<IEmoteProvider>();
            provider.GetTrimmedByParamsAsync(Arg.Any<IEmoteProvider.OwnedEmotesRequestOptions>(), Arg.Any<CancellationToken>(), Arg.Any<List<ITrimmedEmote>>())
                    .Returns(call => GetOwnedAsync(call.Arg<IEmoteProvider.OwnedEmotesRequestOptions>(), call.Arg<List<ITrimmedEmote>>()));
            provider.GetMetadataByPointersAsync(Arg.Any<IReadOnlyCollection<URN>>(), Arg.Any<CancellationToken>(), Arg.Any<List<IEmote>>())
                    .Returns(call => GetBaseAsync(call.Arg<List<IEmote>>()));

            thumbnails = Substitute.For<IThumbnailProvider>();
            thumbnails.GetAsync(Arg.Any<IThumbnailAttachment>(), Arg.Any<CancellationToken>(), Arg.Any<int>())
                      .Returns(call => call.Arg<IThumbnailAttachment>().GetUrn().Equals(emotes[16].GetUrn()) ? secondPageArtwork.Task : firstPageArtwork.Task);

            var icons = AssetDatabase.LoadAssetAtPath<NftTypeIconSO>("Assets/DCL/ScriptableObjectsConfigurations/NftRarityBackgrounds.asset");
            var colors = AssetDatabase.LoadAssetAtPath<NFTColorsSO>("Assets/DCL/ScriptableObjectsConfigurations/NftRarityColors.asset");
            sort = backpack.GetComponentInChildren<BackpackSortDropdownView>(true);
            grid = new BackpackEmoteGridController(section, new BackpackCommandBus(), eventBus, icons, colors, icons,
                Substitute.For<IEquippedEmotes>(), new BackpackSortController(sort),
                pageButton, pool, provider, thumbnails, new UnityAppWebBrowser(Substitute.For<IDecentralandUrlsSource>()), Substitute.For<IShopOpener>(), storage, Substitute.For<IPendingTransferService>());
        }

        [TearDown]
        public void TearDown()
        {
            grid.Deactivate();
            ownedGate?.TrySetCanceled();
            baseGate?.TrySetCanceled();
            grid.Dispose();
            firstPageArtwork.TrySetCanceled();
            secondPageArtwork.TrySetCanceled();
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(sprite);
        }

        [Test]
        public void RecoverTheFirstPageWhenMissingCatalogMetadataBecomesAvailable()
        {
            // Arrange
            grid.Activate();
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.True);
            Assert.That(section.GridView.RegularResults.activeSelf, Is.False);

            // Act
            availableBaseCount = emotes.Count;
            section.CatalogRetryButton.onClick.Invoke();

            // Assert
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
            Assert.That(VisibleItems().Count(item => item.ThumbnailName.gameObject.activeSelf), Is.EqualTo(16));
            Assert.That(section.GridView.PageSelectorView.gameObject.activeSelf, Is.True);
        }

        [Test]
        public void BindOnlyTheCurrentPagesArtworkAfterNavigation()
        {
            // Arrange
            availableBaseCount = emotes.Count;
            grid.Activate();

            // Act
            section.GridView.PageSelectorView.NextPage.onClick.Invoke();
            firstPageArtwork.TrySetResult(sprite);

            // Assert
            BackpackEmoteGridItemView last = VisibleItems().Single();
            Assert.That(last.ThumbnailName.text, Is.EqualTo("Emote 17"));
            Assert.That(last.WearableThumbnail.sprite, Is.Null);
            secondPageArtwork.TrySetResult(sprite);
            Assert.That(last.WearableThumbnail.sprite, Is.EqualTo(sprite));
        }

        [Test]
        public void RetryAnOwnedOnlyRequestAndAcceptAnEmptySuccessfulCatalog()
        {
            // Arrange
            ownedUnavailable = true;
            grid.Activate();
            sort.collectiblesOnly.onValueChanged.Invoke(true);
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.True);

            // Act
            ownedUnavailable = false;
            section.CatalogRetryButton.onClick.Invoke();

            // Assert
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
            Assert.That(section.GridView.RegularResults.activeSelf, Is.True);
            Assert.That(VisibleItems(), Is.Empty);

            ownedEmotes.Add(emotes[0]);
            sort.collectiblesOnly.onValueChanged.Invoke(true);
            Assert.That(VisibleItems().Single().ThumbnailName.text, Is.EqualTo("Emote 1"));
        }

        [Test]
        public void OfferRetryForAMissingSearchMatchOnlyWhileBaseMetadataIsIncomplete()
        {
            // Arrange
            availableBaseCount = 1;
            grid.Activate();
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
            Assert.That(VisibleItems().Single().ThumbnailName.text, Is.EqualTo("Emote 1"));

            // Act
            eventBus.SendFilter(null, null, "Emote 17");

            // Assert
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.True);
            Assert.That(section.GridView.NoSearchResults.activeSelf, Is.False);

            availableBaseCount = emotes.Count;
            section.CatalogRetryButton.onClick.Invoke();
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
            Assert.That(VisibleItems().Single().ThumbnailName.text, Is.EqualTo("Emote 17"));

            eventBus.SendFilter(null, null, "No matching emote");
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
            Assert.That(section.GridView.NoSearchResults.activeSelf, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ShowBaseCardsWhenTheOwnedRequestReturnsNoRows(bool ownedRequestFails)
        {
            // Arrange
            availableBaseCount = emotes.Count;
            ownedUnavailable = ownedRequestFails;
            ownedGate = new UniTaskCompletionSource();
            grid.Activate();

            Assert.That(VisibleItems(), Is.Empty);
            Assert.That(section.GridView.PageSelectorView.gameObject.activeSelf, Is.False);

            // Act
            ownedGate.TrySetResult();

            // Assert
            Assert.That(VisibleItems().OrderBy(item => item.Slot).Select(item => item.ThumbnailName.text), Is.EqualTo(emotes.Take(16).Select(emote => emote.GetName())));
            Assert.That(section.GridView.PageSelectorView.gameObject.activeSelf, Is.True);
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
            _ = thumbnails.Received(16).GetAsync(Arg.Any<IThumbnailAttachment>(), Arg.Any<CancellationToken>(), Arg.Any<int>());
        }

        [Test]
        public void MatchCachedAndFetchedTokenMetadataToConfiguredItemUrns()
        {
            // Arrange
            const string CACHED = "urn:decentraland:matic:collections-v2:0x123:1";
            const string FETCHED = "urn:decentraland:matic:collections-v2:0x123:2";
            storage.SetBaseEmotesUrns(new URN[] { CACHED, FETCHED });
            storage.Set(CACHED, CreateEmote(CACHED + ":11", "Cached"));
            emotes[0] = CreateEmote(FETCHED + ":22", "Fetched");
            availableBaseCount = 1;

            // Act
            grid.Activate();

            // Assert
            Assert.That(VisibleItems().Select(item => item.ThumbnailName.text), Is.EquivalentTo(new[] { "Cached", "Fetched" }));
        }

        [Test]
        public void KeepCachedBaseCardsWhenTheBaseRequestReturnsPartialMetadata()
        {
            // Arrange
            storage.Set(emotes[5].GetUrn(), emotes[5]);
            storage.Set(emotes[2].GetUrn(), emotes[2]);
            ownedGate = new UniTaskCompletionSource();
            baseGate = new UniTaskCompletionSource();
            ownedUnavailable = true;
            grid.Activate();

            Assert.That(VisibleItems(), Is.Empty);
            ownedGate.TrySetResult();
            Assert.That(VisibleItems().OrderBy(item => item.Slot).Select(item => item.ThumbnailName.text), Is.EqualTo(new[] { "Emote 3", "Emote 6" }));

            // Act
            availableBaseCount = 1;
            baseGate.TrySetResult();

            // Assert
            Assert.That(VisibleItems().OrderBy(item => item.Slot).Select(item => item.ThumbnailName.text), Is.EqualTo(new[] { "Emote 1", "Emote 3", "Emote 6" }));
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
        }

        [Test]
        public void ShowOwnedCardsWhileBaseMetadataIsPending()
        {
            // Arrange
            availableBaseCount = 16;
            ownedEmotes.Add(emotes[16]);
            baseGate = new UniTaskCompletionSource();
            grid.Activate();

            Assert.That(VisibleItems().Single().ThumbnailName.text, Is.EqualTo("Emote 17"));

            // Act
            baseGate.TrySetResult();

            // Assert
            var after = VisibleItems().OrderBy(item => item.Slot).ToArray();
            Assert.That(after.Select(item => item.ThumbnailName.text), Is.EqualTo(new[] { "Emote 17" }.Concat(emotes.Take(15).Select(emote => emote.GetName()))));
            firstPageArtwork.TrySetResult(sprite);
            Assert.That(after[0].WearableThumbnail.sprite, Is.Null);
            secondPageArtwork.TrySetResult(sprite);
            Assert.That(after[0].WearableThumbnail.sprite, Is.SameAs(sprite));
        }

        [Test]
        public void WaitForOwnedEmotesBeforeShowingBaseCardsAfterASortChange()
        {
            // Arrange
            availableBaseCount = emotes.Count;
            storage.Set(emotes[0].GetUrn(), emotes[0]);
            AddOwnedEmotes(16);
            grid.Activate();
            ownedGate = new UniTaskCompletionSource();
            baseGate = new UniTaskCompletionSource();

            // Act
            sort.sortNameAz.onValueChanged.Invoke(true);

            // Assert
            Assert.That(VisibleItems(), Is.Empty, "Cached base emotes must wait for the owned request.");
            baseGate.TrySetResult();
            Assert.That(VisibleItems(), Is.Empty, "Fetched base emotes must also wait for the owned request.");
            ownedGate.TrySetResult();
            Assert.That(VisibleItems().OrderBy(item => item.Slot).Select(item => item.ItemId), Is.EqualTo(ownedEmotes.Select(emote => emote.GetUrn().ToString())));
        }

        [Test]
        public void WaitForTheOwnedTotalBeforeShowingBaseCardsOnTheSecondPage()
        {
            // Arrange
            availableBaseCount = emotes.Count;
            AddOwnedEmotes(30);

            grid.Activate();
            ownedGate = new UniTaskCompletionSource();
            section.GridView.PageSelectorView.NextPage.onClick.Invoke();
            Assert.That(VisibleItems(), Is.Empty);
            Assert.That(SelectedPage(), Is.EqualTo(2));
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);

            // Act
            ownedGate.TrySetResult();

            // Assert
            var expected = Enumerable.Range(17, 14).Select(i => $"Owned {i}").Concat(new[] { "Emote 1", "Emote 2" });
            Assert.That(VisibleItems().OrderBy(item => item.Slot).Select(item => item.ThumbnailName.text), Is.EqualTo(expected));
            Assert.That(SelectedPage(), Is.EqualTo(2));
        }

        [Test]
        public void RetryTheSecondPageWhenItsOwnedTotalFailsAndAcceptZeroOwnedEmotes()
        {
            // Arrange
            availableBaseCount = emotes.Count;
            grid.Activate();
            ownedGate = new UniTaskCompletionSource();
            section.GridView.PageSelectorView.NextPage.onClick.Invoke();
            ownedUnavailable = true;
            ownedGate.TrySetResult();

            Assert.That(VisibleItems(), Is.Empty);
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.True);
            Assert.That(section.GridView.NoSearchResults.activeSelf, Is.False);
            Assert.That(SelectedPage(), Is.EqualTo(2));

            // Act
            ownedUnavailable = false;
            section.CatalogRetryButton.onClick.Invoke();

            // Assert
            Assert.That(VisibleItems().Single().ThumbnailName.text, Is.EqualTo("Emote 17"));
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
            Assert.That(SelectedPage(), Is.EqualTo(2));
        }

        [Test]
        public void LoadTheLastValidPageWhenTheOwnedCatalogShrinks()
        {
            // Arrange
            availableBaseCount = emotes.Count;
            AddOwnedEmotes(17);
            grid.Activate();

            ownedEmotes.Clear();
            baseGate = new UniTaskCompletionSource();
            section.GridView.PageSelectorView.PreviousPage.onClick.Invoke();
            Assert.That(SelectedPage(), Is.EqualTo(3));
            Assert.That(VisibleItems(), Is.Empty);

            // Act
            baseGate.TrySetResult();

            // Assert
            Assert.That(SelectedPage(), Is.EqualTo(2));
            Assert.That(VisibleItems().Single().ThumbnailName.text, Is.EqualTo("Emote 17"));
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.False);
        }

        [Test]
        public void KeepTheSelectedPageWhenIncompleteBaseMetadataMakesItAppearEmpty()
        {
            // Arrange
            availableBaseCount = emotes.Count;
            grid.Activate();

            availableBaseCount = 1;
            section.GridView.PageSelectorView.NextPage.onClick.Invoke();
            Assert.That(SelectedPage(), Is.EqualTo(2));
            Assert.That(VisibleItems(), Is.Empty);
            Assert.That(section.CatalogRetryButton.gameObject.activeSelf, Is.True);

            // Act
            availableBaseCount = emotes.Count;
            section.CatalogRetryButton.onClick.Invoke();

            // Assert
            Assert.That(SelectedPage(), Is.EqualTo(2));
            Assert.That(VisibleItems().Single().ThumbnailName.text, Is.EqualTo("Emote 17"));
        }

        [Test]
        public void IgnoreALateOwnedResponseAfterNavigatingBackToTheFirstPage()
        {
            // Arrange
            availableBaseCount = emotes.Count;
            grid.Activate();
            var secondPageOwned = new UniTaskCompletionSource();
            ownedGate = secondPageOwned;
            section.GridView.PageSelectorView.NextPage.onClick.Invoke();
            ownedGate = null;
            section.GridView.PageSelectorView.PreviousPage.onClick.Invoke();
            var firstPage = VisibleItems().OrderBy(item => item.Slot).ToArray();

            // Act
            secondPageOwned.TrySetResult();

            // Assert
            Assert.That(VisibleItems().OrderBy(item => item.Slot), Is.EqualTo(firstPage));
            Assert.That(firstPage.Select(item => item.ThumbnailName.text), Is.EqualTo(emotes.Take(16).Select(emote => emote.GetName())));
            Assert.That(SelectedPage(), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task LoadArtworkWhenANewBindingInheritsACanceledThumbnail(bool owned)
        {
            // Arrange
            using var world = World.Create();
            var urls = Substitute.For<IDecentralandUrlsSource>();
            urls.Url(Arg.Any<DecentralandUrl>()).Returns("https://peer.decentraland.test/content");
            var thumbnailProvider = new ECSThumbnailProvider(urls, world);
            using var resolver = new ResolveAvatarAttachmentThumbnailSystem(world);
            var promises = new QueryDescription().WithAll<IThumbnailAttachment, TexturePromise>();
            emotes[0].DTO.Metadata.thumbnail = "emote-thumbnail";
            emotes[0].PopulateTrimmedModel();
            ITrimmedEmote attachment = owned ? new TrimmedEmote(emotes[0].TrimmedDTO) : emotes[0];
            if (owned)
                ownedEmotes.Add(attachment);
            else
                availableBaseCount = 1;
            thumbnails.GetAsync(Arg.Any<IThumbnailAttachment>(), Arg.Any<CancellationToken>(), Arg.Any<int>())
                      .Returns(call => thumbnailProvider.GetAsync(call.Arg<IThumbnailAttachment>(), call.Arg<CancellationToken>()));

            try
            {
                grid.Activate();
                Assert.That(world.CountEntities(in promises), Is.EqualTo(1));

                // Act
                eventBus.SendFilter(null, null, null);
                resolver.Update(0);
                Assert.That(attachment.ThumbnailAssetResult is { Cancelled: true }, Is.True);
                await UniTask.DelayFrame(3, PlayerLoopTiming.LastPostLateUpdate);

                // Assert
                Assert.That(world.CountEntities(in promises), Is.EqualTo(1), "The current binding needs a new thumbnail promise.");
                Assert.That(attachment.ThumbnailAssetResult is { IsInitialized: false }, Is.True);
                attachment.ThumbnailAssetResult = new StreamableLoadingResult<SpriteData>.WithFallback(new SpriteData(new TextureData(sprite.texture), sprite));
                await UniTask.DelayFrame(2, PlayerLoopTiming.LastPostLateUpdate);
                Assert.That(VisibleItems().Single().WearableThumbnail.sprite, Is.SameAs(sprite));
            }
            finally { grid.Deactivate(); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task RetryATimedOutThumbnailOnceWhileItsNamedCardRemainsVisible(bool retrySucceeds)
        {
            // Arrange
            availableBaseCount = 1;
            int attempts = 0;
            thumbnails.GetAsync(Arg.Any<IThumbnailAttachment>(), Arg.Any<CancellationToken>(), Arg.Any<int>())
                      .Returns(_ => ++attempts == 1 ? firstPageArtwork.Task : secondPageArtwork.Task);
            grid.Activate();
            var item = VisibleItems().Single();

            // Act
            emotes[0].ThumbnailAssetResult = StreamableLoadingResult<SpriteData>.WithFallback.Failed(LoadThumbnailsUtils.DEFAULT_THUMBNAIL);
            firstPageArtwork.TrySetResult(LoadThumbnailsUtils.DEFAULT_THUMBNAIL.Sprite);

            Assert.That(attempts, Is.EqualTo(1));
            Assert.That(item.ThumbnailName.text, Is.EqualTo("Emote 1"));
            Assert.That(item.ThumbnailName.gameObject.activeSelf, Is.True);
            Assert.That(item.FullBackpackItem.activeSelf, Is.True);
            await UniTask.DelayFrame(2, PlayerLoopTiming.LastPostLateUpdate);
            Assert.That(attempts, Is.EqualTo(2));
            if (retrySucceeds)
                emotes[0].ThumbnailAssetResult = new StreamableLoadingResult<SpriteData>.WithFallback(new SpriteData(new TextureData(sprite.texture), sprite));
            secondPageArtwork.TrySetResult(retrySucceeds ? sprite : LoadThumbnailsUtils.DEFAULT_THUMBNAIL.Sprite);
            await UniTask.DelayFrame(2, PlayerLoopTiming.LastPostLateUpdate);

            // Assert
            Assert.That(VisibleItems().Single(), Is.SameAs(item));
            Assert.That(item.WearableThumbnail.sprite, Is.EqualTo(retrySucceeds ? sprite : null));
            Assert.That(item.ThumbnailName.gameObject.activeSelf, Is.EqualTo(!retrySucceeds));
            Assert.That(attempts, Is.EqualTo(2));
        }

        [Test]
        public async Task KeepTheNameWithoutRetryWhenTheProviderSuccessfullyResolvesDefaultArtwork()
        {
            // Arrange
            availableBaseCount = 1;
            grid.Activate();

            // Act
            emotes[0].ThumbnailAssetResult = new StreamableLoadingResult<SpriteData>.WithFallback(LoadThumbnailsUtils.DEFAULT_THUMBNAIL);
            firstPageArtwork.TrySetResult(LoadThumbnailsUtils.DEFAULT_THUMBNAIL.Sprite);
            await UniTask.DelayFrame(2, PlayerLoopTiming.LastPostLateUpdate);

            // Assert
            var item = VisibleItems().Single();
            Assert.That(item.WearableThumbnail.sprite, Is.Null);
            Assert.That(item.ThumbnailName.gameObject.activeSelf, Is.True);
            _ = thumbnails.Received(1).GetAsync(Arg.Any<IThumbnailAttachment>(), Arg.Any<CancellationToken>(), Arg.Any<int>());
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task KeepARecycledCardIndependentOfThePreviousPagesRetry(bool retryAlreadyStarted)
        {
            // Arrange
            availableBaseCount = emotes.Count;
            var retryArtwork = new UniTaskCompletionSource<Sprite>();
            int firstPageAttempts = 0;
            thumbnails.GetAsync(Arg.Any<IThumbnailAttachment>(), Arg.Any<CancellationToken>(), Arg.Any<int>())
                      .Returns(call =>
                       {
                           var item = call.Arg<IThumbnailAttachment>();
                           if (item.GetUrn().Equals(emotes[16].GetUrn()))
                               return secondPageArtwork.Task;
                           firstPageAttempts++;
                           return item.ThumbnailAssetResult.HasValue ? retryArtwork.Task : firstPageArtwork.Task;
                       });
            try
            {
                grid.Activate();
                var previousPage = VisibleItems().ToArray();
                foreach (IEmote emote in emotes.Take(16))
                    emote.ThumbnailAssetResult = StreamableLoadingResult<SpriteData>.WithFallback.Failed(LoadThumbnailsUtils.DEFAULT_THUMBNAIL);
                firstPageArtwork.TrySetResult(LoadThumbnailsUtils.DEFAULT_THUMBNAIL.Sprite);
                if (retryAlreadyStarted)
                    await UniTask.DelayFrame(2, PlayerLoopTiming.LastPostLateUpdate);
                int expectedAttempts = retryAlreadyStarted ? 32 : 16;
                Assert.That(firstPageAttempts, Is.EqualTo(expectedAttempts));

                // Act
                section.GridView.PageSelectorView.NextPage.onClick.Invoke();
                var reused = VisibleItems().Single();
                Assert.That(previousPage, Does.Contain(reused));
                retryArtwork.TrySetResult(sprite);
                await UniTask.DelayFrame(2, PlayerLoopTiming.LastPostLateUpdate);

                // Assert
                Assert.That(firstPageAttempts, Is.EqualTo(expectedAttempts));
                Assert.That(reused.ThumbnailName.text, Is.EqualTo("Emote 17"));
                Assert.That(reused.ThumbnailName.gameObject.activeSelf, Is.True);
                Assert.That(reused.WearableThumbnail.sprite, Is.Null);
                secondPageArtwork.TrySetResult(sprite);
                Assert.That(reused.WearableThumbnail.sprite, Is.EqualTo(sprite));
            }
            finally { retryArtwork.TrySetCanceled(); }
        }

        private async UniTask<(IReadOnlyList<ITrimmedEmote>, int)> GetOwnedAsync(IEmoteProvider.OwnedEmotesRequestOptions options, List<ITrimmedEmote> results)
        {
            if (ownedGate != null) await ownedGate.Task;
            if (ownedUnavailable) throw new OperationCanceledException("Owned request timed out");
            int pageSize = options.PageSize ?? ownedEmotes.Count;
            int pageNum = options.PageNum ?? 1;
            results.AddRange(ownedEmotes.Skip((pageNum - 1) * pageSize).Take(pageSize));
            return (results, ownedEmotes.Count);
        }

        private async UniTask GetBaseAsync(List<IEmote> results)
        {
            if (baseGate != null) await baseGate.Task;
            results.AddRange(emotes.Take(availableBaseCount));
        }

        private static IEmote CreateEmote(string urn, string name) =>
            new Emote(new StreamableLoadingResult<EmoteDTO>(new EmoteDTO
            {
                metadata = new EmoteDTO.EmoteMetadataDto { id = urn, name = name },
            }), isLoading: false);

        private void AddOwnedEmotes(int count)
        {
            for (int i = 1; i <= count; i++)
                ownedEmotes.Add(new TrimmedEmote(new TrimmedEmoteDTO
                {
                    metadata = new TrimmedEmoteDTO.EmoteMetadataDto { id = $"urn:decentraland:matic:collections-v2:0x1234:{i}", name = $"Owned {i}" },
                }));
        }

        private int SelectedPage() =>
            section.GridView.PageSelectorView.GetComponentsInChildren<PageButtonView>(true)
                   .Single(button => button.gameObject.activeSelf && button.SelectedBackground.activeSelf).PageIndex;

        private IEnumerable<BackpackEmoteGridItemView> VisibleItems() =>
            section.GridView.GetComponentsInChildren<BackpackEmoteGridItemView>(true).Where(item => item.FullBackpackItem.activeSelf);
    }
}
