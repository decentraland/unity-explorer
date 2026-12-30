using Cysharp.Threading.Tasks;
using DCL.Web3;
using DCL.Web3.Identities;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using SceneRunner.Scene.ExceptionsHandling;
using SceneRuntime.Apis.Modules.Ethereums;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SceneRuntime.Tests
{
    public class EthereumApiWrapperShould
    {
        private const string MESSAGE = "Vote for red";
        private const string MESSAGE_HEX = "0x566f746520666f7220726564";
        private const string SIGNATURE = "0x01";

        private IEthereumApi ethereumApi = null!;
        private ISceneExceptionsHandler exceptionsHandler = null!;
        private CancellationTokenSource cts = null!;
        private EthereumApiWrapper wrapper = null!;

        [SetUp]
        public void SetUp()
        {
            ethereumApi = Substitute.For<IEthereumApi>();
            exceptionsHandler = Substitute.For<ISceneExceptionsHandler>();
            cts = new CancellationTokenSource();

            IWeb3Identity identity = Substitute.For<IWeb3Identity>();
            identity.Address.Returns(new Web3Address("0x430637b3f9c6d36e25f8221b6531390f777e433f"));

            wrapper = new EthereumApiWrapper(ethereumApi, exceptionsHandler, new IWeb3IdentityCache.Fake(identity), cts);
        }

        [TearDown]
        public void TearDown()
        {
            wrapper.Dispose();
            cts.Dispose();
        }

        [Test]
        public async Task ReturnTheSignatureOfAMessage()
        {
            ethereumApi.SendAsync(Arg.Any<EthApiRequest>(), Arg.Any<Web3RequestSource>(), Arg.Any<CancellationToken>())
                       .Returns(UniTask.FromResult(new EthApiResponse { result = SIGNATURE }));

            SignMessageResponse response = await wrapper.SignMessageAsync(MESSAGE, CancellationToken.None);

            Assert.AreEqual(MESSAGE, response.message);
            Assert.AreEqual(MESSAGE_HEX, response.hexEncodedMessage);
            Assert.AreEqual(SIGNATURE, response.signature);
        }

        [Test]
        public async Task ReturnAnEmptySignatureForARefusedMessage()
        {
            ethereumApi.SendAsync(Arg.Any<EthApiRequest>(), Arg.Any<Web3RequestSource>(), Arg.Any<CancellationToken>())
                       .Throws(new Web3MethodNotAllowedException("Too long"));

            SignMessageResponse response = await wrapper.SignMessageAsync(MESSAGE, CancellationToken.None);

            Assert.IsEmpty(response.signature);
            exceptionsHandler.DidNotReceiveWithAnyArgs().OnEngineException(default(Exception)!);
        }
    }
}
