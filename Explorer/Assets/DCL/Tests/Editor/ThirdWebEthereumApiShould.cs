using Cysharp.Threading.Tasks;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Web3;
using DCL.Web3.Authenticators;
using DCL.Web3.Chains;
using NSubstitute;
using NUnit.Framework;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Thirdweb;

namespace DCL.EditModeTests
{
    [TestFixture]
    public class ThirdWebEthereumApiShould
    {
        private const string ADDRESS = "0x430637b3f9c6d36e25f8221b6531390f777e433f";
        private const string MESSAGE = "Vote for red";
        private const string MESSAGE_HEX = "0x566f746520666f7220726564";
        private const string SIGNATURE = "0x01";

        private IThirdwebWallet wallet = null!;
        private ThirdWebEthereumApi api = null!;
        private TransactionConfirmationRequest? confirmation;

        [SetUp]
        public void SetUp()
        {
            wallet = Substitute.For<IThirdwebWallet>();
            wallet.PersonalSign(Arg.Any<byte[]>()).Returns(Task.FromResult(SIGNATURE));
            wallet.PersonalSign(Arg.Any<string>()).Returns(Task.FromResult(SIGNATURE));

            IDecentralandUrlsSource urls = Substitute.For<IDecentralandUrlsSource>();
            urls.Url(Arg.Any<DecentralandUrl>()).Returns("https://example.com");

            confirmation = null;

            // Signing a message does not use the client.
            api = new ThirdWebEthereumApi(null!, new HashSet<string> { "personal_sign" }, new HashSet<string>(), urls, EthereumNetwork.Sepolia, new Dictionary<BigInteger, string>())
            {
                TransactionConfirmationCallback = (request, _) =>
                {
                    confirmation = request;
                    return UniTask.FromResult(true);
                },
            };
        }

        [Test]
        public async Task SignTheBytesOfAHexMessage()
        {
            EthApiResponse response = await SignAsync(MESSAGE_HEX);

            await wallet.Received(1).PersonalSign(Arg.Is<byte[]>(bytes => Encoding.UTF8.GetString(bytes) == MESSAGE));
            await wallet.DidNotReceive().PersonalSign(Arg.Any<string>());
            Assert.AreEqual(SIGNATURE, response.result);
        }

        [Test]
        public async Task SignPlainTextAsItIs()
        {
            await SignAsync(MESSAGE);

            await wallet.Received(1).PersonalSign(MESSAGE);
            await wallet.DidNotReceive().PersonalSign(Arg.Any<byte[]>());
        }

        [Test]
        public async Task ConfirmTheMessage()
        {
            await SignAsync(MESSAGE_HEX);

            Assert.AreEqual(MESSAGE_HEX, confirmation?.Message);
        }

        private UniTask<EthApiResponse> SignAsync(string message) =>
            api.SendAsync(wallet, new EthApiRequest { id = 1, method = "personal_sign", @params = new object[] { message, ADDRESS } }, Web3RequestSource.SdkScene, CancellationToken.None);
    }
}
