using Arch.Core;
using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.AvatarRendering.Emotes;
using DCL.AvatarRendering.Emotes.Equipped;
using DCL.Backpack.BackpackBus;
using DCL.CharacterPreview;
using DCL.CharacterPreview.Tests;
using DG.Tweening;
using NSubstitute;
using NUnit.Framework;
using System.Collections.Generic;
using System.Threading;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace DCL.Backpack.CharacterPreview.Tests
{
    [TestFixture]
    public class BackpackCharacterPreviewControllerShould
    {
        private static readonly URN EMOTE_URN = new ("urn:decentraland:off-chain:base-avatars:wave");
        private static readonly URN FIRST_SELECTION = new ("urn:decentraland:off-chain:base-avatars:dab");
        private static readonly URN SECOND_SELECTION = new ("urn:decentraland:off-chain:base-avatars:fistpump");

        private readonly List<Object> created = new ();

        private BackpackEventBus backpackEventBus = null!;
        private TestPreview preview = null!;
        private CharacterPreviewView view = null!;
        private World world = null!;

        [SetUp]
        public void SetUp()
        {
            world = World.Create();
            backpackEventBus = new BackpackEventBus();

            view = CharacterPreviewTestViews.Create(created);
            preview = new TestPreview(view, Substitute.For<ICharacterPreviewFactory>(),
                backpackEventBus, world, Substitute.For<IEquippedEmotes>(), new CharacterPreviewEventBus());
        }

        [TearDown]
        public void TearDown()
        {
            preview.Dispose();
            DOTween.Kill(view.RawImage);
            World.Destroy(world);

            foreach (Object obj in created)
                Object.DestroyImmediate(obj);

            created.Clear();
        }

        [Test]
        public void PreviewASelectedEmoteWhenNoEmoteIsEquipped()
        {
            // Act
            var load = SelectEmote(EMOTE_URN);
            load.Completion.TrySetResult();

            // Assert
            CollectionAssert.AreEquivalent(new[] { EMOTE_URN }, load.Model.Emotes);
            Assert.IsNotNull(preview.Emotes);
            CollectionAssert.IsEmpty(preview.Emotes);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void KeepTheAvatarHiddenWhenAnOlderSelectionFinishesWhileTheNewestIsLoading()
        {
            // Arrange
            var older = SelectEmote(FIRST_SELECTION);
            var newest = SelectEmote(SECOND_SELECTION);

            // Act
            older.Completion.TrySetResult();

            // Assert
            Assert.IsTrue(view.Spinner.activeSelf);
            Assert.IsFalse(DOTween.IsTweening(view.RawImage));
            Assert.AreEqual(0f, view.RawImage.color.a);

            newest.Completion.TrySetResult();
            Assert.IsFalse(view.Spinner.activeSelf);
            DOTween.Complete(view.RawImage);
            Assert.AreEqual(1f, view.RawImage.color.a);
        }

        [Test]
        public void KeepTheNewestPreviewVisibleWhenAnOlderSelectionFinishesLast()
        {
            // Arrange
            backpackEventBus.SendEquipEmote(0, CreateEmote(EMOTE_URN), false);
            preview.LastLoad.Completion.TrySetResult();
            var older = SelectEmote(FIRST_SELECTION);
            var newest = SelectEmote(SECOND_SELECTION);
            CollectionAssert.AreEquivalent(new[] { EMOTE_URN, FIRST_SELECTION }, older.Model.Emotes);
            CollectionAssert.AreEquivalent(new[] { EMOTE_URN, SECOND_SELECTION }, newest.Model.Emotes);
            CollectionAssert.AreEquivalent(new[] { EMOTE_URN }, preview.Emotes);

            newest.Completion.TrySetResult();
            Assert.IsFalse(view.Spinner.activeSelf);
            DOTween.Complete(view.RawImage);
            Assert.AreEqual(1f, view.RawImage.color.a);

            // Act
            older.Completion.TrySetResult();

            // Assert
            Assert.IsFalse(view.Spinner.activeSelf);
            Assert.IsFalse(DOTween.IsTweening(view.RawImage));
            Assert.AreEqual(1f, view.RawImage.color.a);
            CollectionAssert.AreEquivalent(new[] { EMOTE_URN }, preview.Emotes);
        }

        private (CharacterPreviewAvatarModel Model, UniTaskCompletionSource Completion) SelectEmote(URN urn)
        {
            backpackEventBus.SendEmoteSelect(CreateEmote(urn));
            return preview.LastLoad;
        }

        private static IEmote CreateEmote(URN urn)
        {
            IEmote emote = Substitute.For<IEmote>();
            emote.GetUrn().Returns(urn);
            return emote;
        }

        private class TestPreview : BackpackCharacterPreviewController
        {
            public TestPreview(CharacterPreviewView view, ICharacterPreviewFactory previewFactory, IBackpackEventBus backpackEventBus,
                World world, IEquippedEmotes equippedEmotes, CharacterPreviewEventBus characterPreviewEventBus)
                : base(view, previewFactory, backpackEventBus, world, equippedEmotes, characterPreviewEventBus) { }

            public HashSet<URN>? Emotes => previewAvatarModel.Emotes;

            public (CharacterPreviewAvatarModel Model, UniTaskCompletionSource Completion) LastLoad { get; private set; }

            protected override UniTask UpdateAvatarAsync(CharacterPreviewAvatarModel model, CancellationToken ct)
            {
                LastLoad = (model, new UniTaskCompletionSource());
                return LastLoad.Completion.Task;
            }
        }
    }
}
