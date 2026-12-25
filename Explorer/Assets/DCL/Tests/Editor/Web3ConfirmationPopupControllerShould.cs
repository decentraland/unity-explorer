using Cysharp.Threading.Tasks;
using DCL.AuthenticationScreenFlow;
using DCL.Donations;
using DCL.Profiles;
using DCL.Web3;
using DCL.Web3.Authenticators;
using DCL.Web3.Identities;
using NSubstitute;
using NUnit.Framework;
using System.Threading;
using System.Threading.Tasks;

namespace DCL.EditModeTests
{
    [TestFixture]
    public class Web3ConfirmationPopupControllerShould
    {
        private const string USER = "0x430637b3f9c6d36e25f8221b6531390f777e433f";
        private const string USER_WORD = "000000000000000000000000430637b3f9c6d36e25f8221b6531390f777e433f";
        private const string FIVE_TOKENS_WORD = "0000000000000000000000000000000000000000000000004563918244f40000";
        private const string MANA_CONTRACT = "0xa1c57f48f0deb89f569dfbe6e2b7f46d33606fd4";
        private const string OWN_WALLET_DESCRIPTION = "Are you sure you want to send 5 <sprite name=\"Mana\"> to your own wallet?";

        private Web3ConfirmationPopupController controller = null!;

        [SetUp]
        public void SetUp()
        {
            IWeb3Identity identity = Substitute.For<IWeb3Identity>();
            identity.Address.Returns(new Web3Address(USER));

            // The review does not touch the view.
            controller = new Web3ConfirmationPopupController(null!, Substitute.For<IProfileRepository>(), Substitute.For<IDonationsService>(), new IWeb3IdentityCache.Fake(identity));
        }

        [Test]
        public async Task DescribeTransferToTheOwnWallet()
        {
            (string? description, string? rawPayload) = await ReviewAsync(TransferToUser());

            Assert.AreEqual(OWN_WALLET_DESCRIPTION, description);
            Assert.IsNull(rawPayload);
        }

        [Test]
        public async Task ShowTheRawPayloadOfOtherTypedData()
        {
            var request = new TransactionConfirmationRequest
            {
                Method = "eth_signTypedData_v4",
                ChainId = 137,
                TypedData = "{\"types\":{\"MetaTransaction\":[{\"name\":\"functionData\",\"type\":\"bytes\"}]},\"primaryType\":\"MetaTransaction\","
                            + "\"domain\":{\"verifyingContract\":\"" + MANA_CONTRACT + "\"},"
                            + "\"message\":{\"functionData\":\"0x12345678\"}}",
            };

            (string? description, string? rawPayload) = await ReviewAsync(request);

            Assert.AreEqual(TransactionRecipientUtils.UNKNOWN_REQUEST_DESCRIPTION, description);
            StringAssert.Contains("0x12345678", rawPayload);
        }

        [Test]
        public async Task ShowTheMessageOfAPersonalSignature()
        {
            (string? description, string? rawPayload) = await ReviewAsync(PersonalSignature());

            Assert.IsNull(description);
            StringAssert.Contains("Message\nVote for red", rawPayload);
        }

        [Test]
        public async Task LeaveInternalRequestsWithoutReview()
        {
            foreach (TransactionConfirmationRequest request in new[] { TransferToUser(), PersonalSignature() })
            {
                request.HideDetailsPanel = true;

                (string? description, string? rawPayload) = await ReviewAsync(request);

                Assert.IsNull(description);
                Assert.IsNull(rawPayload);
            }
        }

        private UniTask<(string? description, string? rawPayload)> ReviewAsync(TransactionConfirmationRequest request) =>
            controller.ReviewAsync(request, CancellationToken.None);

        private static TransactionConfirmationRequest TransferToUser() =>
            new ()
            {
                Method = "eth_sendTransaction",
                ChainId = 137,
                To = MANA_CONTRACT,
                Data = "0xa9059cbb" + USER_WORD + FIVE_TOKENS_WORD,
            };

        private static TransactionConfirmationRequest PersonalSignature() =>
            new ()
            {
                Method = "personal_sign",
                ChainId = 137,
                Message = "Vote for red",
            };
    }
}
