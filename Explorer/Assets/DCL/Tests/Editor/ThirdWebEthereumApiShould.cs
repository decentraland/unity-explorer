using Cysharp.Threading.Tasks;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Web3;
using DCL.Web3.Authenticators;
using DCL.Web3.Chains;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Net.Http;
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
        private const string RECIPIENT = "0x2222222222222222222222222222222222222222";
        private const string ONE_ETH = "0xde0b6b3a7640000";
        private const string TRANSACTION_HASH = "0x02";

        private IThirdwebWallet wallet = null!;
        private IActiveWalletOwner walletOwner = null!;
        private IThirdwebHttpClient httpClient = null!;
        private ThirdwebClient client = null!;
        private ThirdWebEthereumApi api = null!;
        private CancellationTokenSource cts = null!;
        private TransactionConfirmationRequest? confirmation;

        [SetUp]
        public void SetUp()
        {
            wallet = Substitute.For<IThirdwebWallet>();
            wallet.PersonalSign(Arg.Any<byte[]>()).Returns(Task.FromResult(SIGNATURE));
            wallet.PersonalSign(Arg.Any<string>()).Returns(Task.FromResult(SIGNATURE));
            wallet.SignTypedDataV4(Arg.Any<string>()).Returns(Task.FromResult(SIGNATURE));
            wallet.GetAddress().Returns(Task.FromResult(ADDRESS));

            walletOwner = Substitute.For<IActiveWalletOwner>();
            walletOwner.ActiveWallet.Returns(wallet);
            httpClient = Substitute.For<IThirdwebHttpClient>();

            // The library keeps a connection per client ID, together with the HTTP client it was made with.
            client = ThirdwebClient.Create(Guid.NewGuid().ToString(), httpClient: httpClient);

            IDecentralandUrlsSource urls = Substitute.For<IDecentralandUrlsSource>();
            urls.Url(Arg.Any<DecentralandUrl>()).Returns("https://example.com");

            cts = new CancellationTokenSource();
            confirmation = null;

            api = new ThirdWebEthereumApi(
                client,
                walletOwner,
                new HashSet<string> { "personal_sign", "eth_signTypedData_v4", "eth_sendTransaction", "eth_call" },
                new HashSet<string> { "eth_call" },
                urls,
                EthereumNetwork.Sepolia,
                new Dictionary<BigInteger, string> { [ChainUtils.GetChainIdAsInt(EthereumNetwork.Sepolia)] = "https://example.com/rpc" })
            {
                TransactionConfirmationCallback = (request, _) =>
                {
                    confirmation = request;
                    return UniTask.FromResult(true);
                },
            };
        }

        [TearDown]
        public void TearDown() =>
            cts.Dispose();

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

        [TestCase("personal_sign", Web3RequestSource.SdkScene)]
        [TestCase("personal_sign", Web3RequestSource.Internal)]
        [TestCase("eth_signTypedData_v4", Web3RequestSource.SdkScene)]
        [TestCase("eth_signTypedData_v4", Web3RequestSource.Internal)]
        [TestCase("eth_sendTransaction", Web3RequestSource.SdkScene)]
        [TestCase("eth_sendTransaction", Web3RequestSource.Internal)]
        public async Task ThrowWhenNoConfirmationCallbackIsSet(string method, Web3RequestSource source)
        {
            // Arrange
            api.TransactionConfirmationCallback = null;

            // Act
            Web3Exception? exception = await SendExpectingExceptionAsync(CreateRequest(method), source);

            // Assert
            Assert.That(exception?.Message, Does.Contain("no confirmation callback"));
            Assert.That(wallet.ReceivedCalls(), Is.Empty, "no call reaches the wallet");
        }

        [TestCase("personal_sign")]
        [TestCase("eth_signTypedData_v4")]
        [TestCase("eth_sendTransaction")]
        public async Task ThrowWhenTheUserRejects(string method)
        {
            // Arrange
            api.TransactionConfirmationCallback = (_, _) => UniTask.FromResult(false);

            // Act
            Web3Exception? exception = await SendExpectingExceptionAsync(CreateRequest(method), Web3RequestSource.Internal);

            // Assert
            Assert.That(exception?.Message, Does.Contain("rejected by user"));
            await wallet.DidNotReceive().PersonalSign(Arg.Any<string>());
            await wallet.DidNotReceive().PersonalSign(Arg.Any<byte[]>());
            await wallet.DidNotReceive().SignTypedDataV4(Arg.Any<string>());
        }

        [TestCase("personal_sign")]
        [TestCase("eth_signTypedData_v4")]
        [TestCase("eth_sendTransaction")]
        public async Task ThrowWhenTheWalletChangesBeforeTheUserConfirms(string method)
        {
            // Arrange
            IThirdwebWallet nextWallet = Substitute.For<IThirdwebWallet>();

            api.TransactionConfirmationCallback = (_, _) =>
            {
                walletOwner.ActiveWallet.Returns(nextWallet);
                return UniTask.FromResult(true);
            };

            // Act
            Web3Exception? exception = await SendExpectingExceptionAsync(CreateRequest(method), Web3RequestSource.SdkScene);

            // Assert
            Assert.That(exception?.Message, Does.Contain("active wallet changed"));
            await wallet.DidNotReceive().PersonalSign(Arg.Any<byte[]>());
            await wallet.DidNotReceive().SignTypedDataV4(Arg.Any<string>());
            Assert.That(nextWallet.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task ReportTheWalletChangeWhenTheAnswerIsFalse()
        {
            // Arrange
            IThirdwebWallet nextWallet = Substitute.For<IThirdwebWallet>();
            bool? isActiveBefore = null;
            bool? isActiveAfter = null;

            api.TransactionConfirmationCallback = (request, _) =>
            {
                isActiveBefore = request.IsWalletActive();
                walletOwner.ActiveWallet.Returns(nextWallet);
                isActiveAfter = request.IsWalletActive();
                return UniTask.FromResult(false);
            };

            // Act
            Web3Exception? exception = await SendExpectingExceptionAsync(CreateRequest("personal_sign"), Web3RequestSource.SdkScene);

            // Assert
            Assert.That(isActiveBefore, Is.True);
            Assert.That(isActiveAfter, Is.False);
            Assert.That(exception?.Message, Does.Contain("active wallet changed"));
        }

        [Test]
        public async Task NotAskAboutAQueuedRequestOnceTheWalletChanged()
        {
            // Arrange
            IThirdwebWallet nextWallet = Substitute.For<IThirdwebWallet>();
            Task<Web3Exception?> queued = Task.FromResult<Web3Exception?>(null);
            var asked = 0;

            api.TransactionConfirmationCallback = (_, _) =>
            {
                if (++asked == 1)
                    queued = SendExpectingExceptionAsync(CreateRequest("personal_sign"), Web3RequestSource.SdkScene);

                walletOwner.ActiveWallet.Returns(nextWallet);
                return UniTask.FromResult(true);
            };

            // Act
            await SendExpectingExceptionAsync(CreateRequest("personal_sign"), Web3RequestSource.SdkScene);
            Web3Exception? exception = await queued;

            // Assert
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(exception?.Message, Does.Contain("active wallet changed"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task StopWhenCancelledBeforeSigning(bool answer)
        {
            // Arrange
            api.TransactionConfirmationCallback = (_, _) =>
            {
                cts.Cancel();
                return UniTask.FromResult(answer);
            };

            // Act
            var isCancelled = false;

            try { await api.SendAsync(CreateRequest("personal_sign"), Web3RequestSource.SdkScene, cts.Token); }
            catch (OperationCanceledException) { isCancelled = true; }

            // Assert
            Assert.That(isCancelled, Is.True);
            await wallet.DidNotReceive().PersonalSign(Arg.Any<byte[]>());
        }

        [TestCase("personal_sign")]
        [TestCase("eth_signTypedData_v4")]
        public async Task SignWhenTheUserConfirms(string method)
        {
            // Arrange
            var asked = 0;

            api.TransactionConfirmationCallback = (_, _) =>
            {
                asked++;
                return UniTask.FromResult(true);
            };

            // Act
            EthApiResponse response = await api.SendAsync(CreateRequest(method), Web3RequestSource.SdkScene, CancellationToken.None);

            // Assert
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(response.result, Is.EqualTo(SIGNATURE));
        }

        [Test]
        public async Task AnswerReadOnlyCallsWithoutAsking()
        {
            // Arrange
            api.TransactionConfirmationCallback = null;

            httpClient.PostAsync(Arg.Any<string>(), Arg.Any<HttpContent>(), Arg.Any<CancellationToken>())
                      .Returns(Task.FromResult(new ThirdwebHttpResponseMessage(200, new ThirdwebHttpContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":\"0x5\"}"), true)));

            // Act
            EthApiResponse response = await api.SendAsync(CreateRequest("eth_call"), Web3RequestSource.SdkScene, CancellationToken.None);

            // Assert
            Assert.That(response.result, Is.EqualTo("0x5"));
        }

        [TestCase("0x")]
        [TestCase("0x23b872dd")]
        public async Task SendTheAmountOfAConfirmedTransaction(string data)
        {
            // Arrange
            ThirdwebTransactionInput? sent = null;

            httpClient.PostAsync(Arg.Any<string>(), Arg.Any<HttpContent>(), Arg.Any<CancellationToken>())
                      .Returns(call => AnswerRpcAsync(call.Arg<HttpContent>()));

            wallet.Client.Returns(client);
            wallet.AccountType.Returns(ThirdwebAccountType.ExternalAccount);
            wallet.SendTransaction(Arg.Do<ThirdwebTransactionInput>(input => sent = input)).Returns(Task.FromResult(TRANSACTION_HASH));

            // Act
            EthApiResponse response = await api.SendAsync(CreateRequest("eth_sendTransaction", ONE_ETH, data), Web3RequestSource.SdkScene, CancellationToken.None);

            // Assert
            Assert.That(sent?.Value.Value, Is.EqualTo(BigInteger.Pow(10, 18)));
            Assert.That(sent?.Data, Is.EqualTo(data));
            Assert.That(response.result, Is.EqualTo(TRANSACTION_HASH));
        }

        private UniTask<EthApiResponse> SignAsync(string message) =>
            api.SendAsync(new EthApiRequest { id = 1, method = "personal_sign", @params = new object[] { message, ADDRESS } }, Web3RequestSource.SdkScene, CancellationToken.None);

        private static async Task<ThirdwebHttpResponseMessage> AnswerRpcAsync(HttpContent content)
        {
            JToken request = JToken.Parse(await content.ReadAsStringAsync());
            JToken answer;

            // The wallet library sends its calls as a list, the client one at a time.
            if (request is JArray calls)
            {
                var answers = new JArray();

                foreach (JToken call in calls)
                    answers.Add(AnswerCall(call));

                answer = answers;
            }
            else
                answer = AnswerCall(request);

            return new ThirdwebHttpResponseMessage(200, new ThirdwebHttpContent(answer.ToString()), true);
        }

        private static JObject AnswerCall(JToken call) =>
            new ()
            {
                ["jsonrpc"] = "2.0",
                ["id"] = call["id"],
                ["result"] = call["method"]?.ToString() switch
                             {
                                 "eth_getBlockByNumber" => new JObject { ["baseFeePerGas"] = "0x5" },
                                 "eth_getTransactionReceipt" => new JObject { ["transactionHash"] = TRANSACTION_HASH, ["status"] = "0x1" },
                                 _ => "0x5",
                             },
            };

        private static EthApiRequest CreateRequest(string method, string value = "0x1", string data = "0x") =>
            new ()
            {
                id = 1,
                method = method,
                @params = method switch
                          {
                              "personal_sign" => new object[] { MESSAGE_HEX, ADDRESS },
                              "eth_signTypedData_v4" => new object[] { ADDRESS, "{}" },
                              _ => new object[] { $"{{\"from\":\"{ADDRESS}\",\"to\":\"{RECIPIENT}\",\"value\":\"{value}\",\"data\":\"{data}\"}}" },
                          },
            };

        private async Task<Web3Exception?> SendExpectingExceptionAsync(EthApiRequest request, Web3RequestSource source)
        {
            try
            {
                await api.SendAsync(request, source, CancellationToken.None);
                return null;
            }
            catch (Web3Exception e) { return e; }
        }
    }
}
