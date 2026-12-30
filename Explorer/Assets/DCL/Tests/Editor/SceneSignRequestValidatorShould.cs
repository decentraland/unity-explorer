using Cysharp.Threading.Tasks;
using DCL.Web3;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NUnit.Framework;
using SceneRuntime.ScenePermissions;
using System.Text;
using System.Threading;

namespace DCL.EditModeTests
{
    [TestFixture]
    public class SceneSignRequestValidatorShould
    {
        private const string ADDRESS = "0x430637b3f9c6d36e25f8221b6531390f777e433f";
        private const string CONTRACT = "0xa1c57f48f0deb89f569dfbe6e2b7f46d33606fd4";
        private const string LABEL = "Nineteen characters";
        private const string RESERVED_LINES = "\n" + LABEL + ADDRESS + "\nEnd";

        private const string DOMAIN_TYPE = "\"EIP712Domain\":[{\"name\":\"name\",\"type\":\"string\"},{\"name\":\"verifyingContract\",\"type\":\"address\"}]";
        private const string DOMAIN = "\"domain\":{\"name\":\"Test\",\"verifyingContract\":\"" + CONTRACT + "\"}";

        [TestCase("Title" + RESERVED_LINES)]
        [TestCase(RESERVED_LINES)]
        [TestCase("\tTitle" + RESERVED_LINES)]
        [TestCase("Title\r\n" + LABEL + ADDRESS + "\r\nEnd")]
        [TestCase("Title" + RESERVED_LINES + "\nMore\nlines")]
        [TestCase("Title\n" + LABEL + "430637B3F9C6D36E25F8221B6531390F777E433F\nEnd")]
        [TestCase("Title\n" + LABEL + ADDRESS + " \nEnd")]
        public void RejectReservedLayout(string message)
        {
            string hex = ToHex(message);

            foreach (string param in new[] { message, hex, hex[2..], $"0X{hex[2..]}" })
            {
                AssertRejected("personal_sign", param, ADDRESS);
                AssertRejected("personal_sign", ADDRESS, param);
                AssertRejected("PERSONAL_SIGN", param, ADDRESS);
            }
        }

        [Test]
        public void ReadHexWithoutItsLeadingZero()
        {
            // The first byte is 09.
            string hex = ToHex("\tTitle" + RESERVED_LINES)[3..];

            AssertRejected("personal_sign", $"0x{hex}", ADDRESS);
            AssertRejected("personal_sign", hex, ADDRESS);
        }

        [TestCase("Title\nvote: red\npoll: 12")]
        [TestCase("Vote for red")]
        [TestCase("0x123")]
        [TestCase("Title\n" + LABEL + ADDRESS)]
        [TestCase("Title\nWallet " + ADDRESS + "\nThanks")]
        public void AcceptOtherMessages(string message)
        {
            AssertAccepted("personal_sign", message, ADDRESS);
            AssertAccepted("personal_sign", ToHex(message), ADDRESS);
        }

        [TestCase('a')]
        [TestCase('\u6F22')]
        public void LimitTheMessageLength(char character)
        {
            var longest = new string(character, 4096);
            string tooLong = longest + character;

            AssertAccepted("personal_sign", longest, ADDRESS);
            AssertAccepted("personal_sign", ToHex(longest), ADDRESS);
            AssertRejected("personal_sign", tooLong, ADDRESS);
            AssertRejected("personal_sign", ToHex(tooLong), ADDRESS);
            AssertRejected("personal_sign", ADDRESS, tooLong);
        }

        [Test]
        public void RejectMissingParams()
        {
            AssertRejected("personal_sign");
            AssertRejected("personal_sign", null, ADDRESS);
            AssertRejected("eth_signTypedData_v4");
            AssertRejected("eth_signTypedData_v4", ADDRESS);
            AssertRejected("eth_signTypedData_v4", ADDRESS, null);
        }

        [TestCase("functionSignature")]
        [TestCase("functionData")]
        public void AcceptMetaTransactions(string payloadField)
        {
            string typedData = MetaTransaction(payloadField, "\"nonce\":0,\"from\":\"" + ADDRESS + "\",\"" + payloadField + "\":\"0x12345678\"");

            AssertAccepted("eth_signTypedData_v4", ADDRESS, typedData);
            AssertAccepted("eth_signTypedData_v4", ADDRESS, JObject.Parse(typedData));
        }

        [Test]
        public void RejectUndeclaredFields()
        {
            string message = MetaTransaction("functionData", "\"nonce\":0,\"from\":\"" + ADDRESS + "\",\"functionData\":\"0x12345678\",\"note\":\"x\"");
            string domain = MetaTransaction("functionData", "\"nonce\":0").Replace("\"domain\":{", "\"domain\":{\"salt\":\"0x01\",");

            AssertRejected("eth_signTypedData_v4", ADDRESS, message);
            AssertRejected("eth_signTypedData_v4", ADDRESS, JObject.Parse(message));
            AssertRejected("eth_signTypedData_v4", ADDRESS, domain);
        }

        [TestCase("{\"name\":\"Ann\"}", "[{\"name\":\"Bob\"}]", true)]
        [TestCase("null", "[]", true)]
        [TestCase("{\"name\":\"Ann\",\"note\":\"x\"}", "[{\"name\":\"Bob\"}]", false)]
        [TestCase("{\"name\":\"Ann\"}", "[{\"name\":\"Bob\"},{\"name\":\"Cid\",\"note\":\"x\"}]", false)]
        [TestCase("{\"name\":\"Ann\"}", "{\"name\":\"Bob\"}", false)]
        [TestCase("{\"name\":{\"first\":\"Ann\"}}", "[]", false)]
        public void CheckNestedStructs(string sender, string receivers, bool isValid)
        {
            string typedData = "{\"types\":{" + DOMAIN_TYPE + ",\"Person\":[{\"name\":\"name\",\"type\":\"string\"}],"
                               + "\"Mail\":[{\"name\":\"from\",\"type\":\"Person\"},{\"name\":\"to\",\"type\":\"Person[]\"}]},"
                               + DOMAIN + ",\"primaryType\":\"Mail\",\"message\":{\"from\":" + sender + ",\"to\":" + receivers + "}}";

            if (isValid)
                AssertAccepted("eth_signTypedData_v4", ADDRESS, typedData);
            else
                AssertRejected("eth_signTypedData_v4", ADDRESS, typedData);
        }

        [Test]
        public void LimitTheDisplayedLengthOfTypedData()
        {
            int room = 16384 - TransactionRawPayload.FormatTypedData(Note("string", "\"\"")).Length;

            AssertAccepted("eth_signTypedData_v4", ADDRESS, Note("string", $"\"{new string('a', room)}\""));
            AssertRejected("eth_signTypedData_v4", ADDRESS, Note("string", $"\"{new string('a', room + 1)}\""));
        }

        [Test]
        public void CountTheIndentationOfTypedData()
        {
            const int DEPTH = 40;

            var type = new StringBuilder("uint256");
            var items = new StringBuilder("0");

            for (var i = 0; i < 250; i++)
                items.Append(",0");

            string flat = items.ToString();

            for (var i = 0; i < DEPTH; i++)
            {
                type.Append("[]");
                items.Insert(0, '[').Append(']');
            }

            AssertAccepted("eth_signTypedData_v4", ADDRESS, Note("uint256[]", $"[{flat}]"));
            AssertRejected("eth_signTypedData_v4", ADDRESS, Note(type.ToString(), items.ToString()));
        }

        [TestCase("not json")]
        [TestCase("[]")]
        [TestCase("{}")]
        [TestCase("{\"types\":{" + DOMAIN_TYPE + ",\"A\":[]}," + DOMAIN + ",\"primaryType\":\"A\",\"primaryType\":\"A\",\"message\":{}}")]
        [TestCase("{\"types\":{" + DOMAIN_TYPE + ",\"A\":[]}," + DOMAIN + ",\"primaryType\":\"B\",\"message\":{}}")]
        [TestCase("{\"types\":{" + DOMAIN_TYPE + ",\"A\":[]}," + DOMAIN + ",\"primaryType\":\"A\",\"message\":{},\"Message\":{}}")]
        [TestCase("{\"types\":{\"A\":[]}," + DOMAIN + ",\"primaryType\":\"A\",\"message\":{}}")]
        [TestCase("{\"types\":{" + DOMAIN_TYPE + ",\"A\":[]}," + DOMAIN + ",\"message\":{}}")]
        public void RejectMalformedTypedData(string typedData)
        {
            AssertRejected("eth_signTypedData_v4", ADDRESS, typedData);
        }

        [TestCase("eth_call")]
        [TestCase("eth_sendTransaction")]
        public void LeaveOtherMethodsAsTheyAre(string method)
        {
            AssertAccepted(method);
            AssertAccepted(method, "Title" + RESERVED_LINES);
        }

        [Test]
        public void ValidateBeforeForwardingTheRequest()
        {
            IEthereumApi wallet = Substitute.For<IEthereumApi>();
            IJsApiPermissionsProvider permissions = Substitute.For<IJsApiPermissionsProvider>();
            permissions.CanInvokeWeb3API().Returns(true);
            var api = new RestrictedEthereumApi(wallet, permissions);

            EthApiRequest rejected = Request("personal_sign", "Title" + RESERVED_LINES, ADDRESS);
            EthApiRequest accepted = Request("personal_sign", "Vote for red", ADDRESS);

            Assert.Throws<Web3MethodNotAllowedException>(() => api.SendAsync(rejected, Web3RequestSource.SdkScene, CancellationToken.None).Forget());
            api.SendAsync(accepted, Web3RequestSource.SdkScene, CancellationToken.None).Forget();

            wallet.DidNotReceive().SendAsync(rejected, Arg.Any<Web3RequestSource>(), Arg.Any<CancellationToken>());
            wallet.Received(1).SendAsync(accepted, Web3RequestSource.SdkScene, Arg.Any<CancellationToken>());
        }

        private static void AssertAccepted(string method, params object?[] requestParams) =>
            Assert.DoesNotThrow(() => SceneSignRequestValidator.EnsureValid(Request(method, requestParams)));

        private static void AssertRejected(string method, params object?[] requestParams)
        {
            var exception = Assert.Throws<Web3MethodNotAllowedException>(() => SceneSignRequestValidator.EnsureValid(Request(method, requestParams)));
            Assert.AreEqual(Web3MethodNotAllowedException.INVALID_PARAMS, exception.Code);
        }

        private static EthApiRequest Request(string method, params object?[] requestParams) =>
            new () { id = 1, method = method, @params = requestParams! };

        private static string ToHex(string text)
        {
            var hex = new StringBuilder("0x");

            foreach (byte b in Encoding.UTF8.GetBytes(text))
                hex.Append(b.ToString("x2"));

            return hex.ToString();
        }

        private static string Note(string type, string value) =>
            "{\"types\":{" + DOMAIN_TYPE + ",\"Note\":[{\"name\":\"value\",\"type\":\"" + type + "\"}]},"
            + DOMAIN + ",\"primaryType\":\"Note\",\"message\":{\"value\":" + value + "}}";

        private static string MetaTransaction(string payloadField, string message) =>
            "{\"types\":{" + DOMAIN_TYPE + ",\"MetaTransaction\":[{\"name\":\"nonce\",\"type\":\"uint256\"},{\"name\":\"from\",\"type\":\"address\"},{\"name\":\"" + payloadField + "\",\"type\":\"bytes\"}]},"
            + DOMAIN + ",\"primaryType\":\"MetaTransaction\",\"message\":{" + message + "}}";
    }
}
