using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.AvatarRendering.Emotes;
using DCL.Backpack.BackpackBus;
using DCL.UI;
using ECS.StreamableLoading.Common.Components;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading;

namespace DCL.Tests.Editor
{
    public class BackpackBusControllerShould
    {
        private const string ITEM = "urn:decentraland:matic:collections-v2:0x123:1";
        private const string LEGACY_ITEM = "urn:decentraland:off-chain:base-emotes:wave";

        [TestCase(ITEM, ITEM, false, true)]
        [TestCase(ITEM, ITEM, true, false)]
        [TestCase(ITEM, null, false, false)]
        [TestCase(ITEM, "urn:decentraland:matic:collections-v2:0x123:2", false, false)]
        [TestCase(ITEM + ":27", ITEM, false, true)]
        [TestCase(ITEM, ITEM + ":27", false, true)]
        public void SettleAnUncachedCardWhenMetadataCompletes(string requested, string? returned, bool leaveEmotes, bool shouldSelect) =>
            AssertSelection(requested, returned, leaveEmotes, shouldSelect);

        [TestCase("wave", LEGACY_ITEM)]
        [TestCase(LEGACY_ITEM, "wave")]
        public void SelectTheSameBaseEmoteAcrossLegacyAndFullUrns(string requested, string returned)
        {
            EmoteComponentsUtils.InitializeLegacyToOnChainEmoteMapping(new URN[] { LEGACY_ITEM });
            try { AssertSelection(requested, returned, leaveEmotes: false, shouldSelect: true); }
            finally { EmoteComponentsUtils.InitializeLegacyToOnChainEmoteMapping(Array.Empty<URN>()); }
        }

        private static void AssertSelection(string requested, string? returned, bool leaveEmotes, bool shouldSelect)
        {
            // Arrange
            IEmoteProvider provider = Substitute.For<IEmoteProvider>();
            IEmote? emote = returned == null ? null : new Emote
            {
                Model = new StreamableLoadingResult<EmoteDTO>(new EmoteDTO { metadata = new EmoteDTO.EmoteMetadataDto { id = returned } }),
            };
            var ready = new UniTaskCompletionSource();
            provider.GetMetadataByPointersAsync(Arg.Any<IReadOnlyCollection<URN>>(), Arg.Any<CancellationToken>(), Arg.Any<List<IEmote>>())
                    .Returns(call =>
                     {
                         Assert.That(call.Arg<IReadOnlyCollection<URN>>(), Is.EquivalentTo(new URN[] { requested }));
                         if (emote != null)
                             call.Arg<List<IEmote>>().Add(emote);

                         return ready.Task;
                     });

            var commands = new BackpackCommandBus();
            var events = new BackpackEventBus();
            using var controller = new BackpackBusController(null!, events, commands, null!, null!, new MemoryEmotesStorage(), null!, provider, null!);
            IEmote? selected = null;
            int ended = 0;
            events.SelectEmoteEvent += item => selected = item;

            // Act
            commands.SendCommand(new BackpackSelectEmoteCommand(requested, () => ended++));
            Assert.That(ended, Is.Zero);
            if (leaveEmotes)
                events.SendChangedBackpackSectionEvent(BackpackSections.Avatar);

            ready.TrySetResult();

            // Assert
            Assert.That(ended, Is.EqualTo(1));
            Assert.That(selected, Is.SameAs(shouldSelect ? emote : null));
        }
    }
}
