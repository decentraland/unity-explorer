using DCL.Web3;
using NUnit.Framework;

namespace DCL.EditModeTests
{
    [TestFixture]
    public class PersonalSignMessageShould
    {
        [TestCase("0x566f7465", new byte[] { 0x56, 0x6f, 0x74, 0x65 })]
        [TestCase("0XfF", new byte[] { 0xff })]
        public void DecodeWholeHexBytes(string message, byte[] expected)
        {
            Assert.IsTrue(PersonalSignMessage.TryDecodeHex(message, out byte[] bytes));
            CollectionAssert.AreEqual(expected, bytes);
        }

        [TestCase("")]
        [TestCase("0x")]
        [TestCase("0x123")]
        [TestCase("0x12 4")]
        [TestCase("0xzz")]
        [TestCase("566f7465")]
        [TestCase("Vote for red")]
        public void ReadAnythingElseAsPlainText(string message)
        {
            Assert.IsFalse(PersonalSignMessage.TryDecodeHex(message, out byte[] bytes));
            Assert.IsEmpty(bytes);
        }

        [TestCase("Vote for red", "Vote for red")]
        [TestCase("0x566f746520666f7220726564", "Vote for red")]
        [TestCase("0xc3b1", "\u00F1")]
        // Not UTF-8.
        [TestCase("0xff00ff", "0xff00ff")]
        public void ShowReadableText(string message, string expected)
        {
            Assert.AreEqual(expected, PersonalSignMessage.ToDisplayText(message));
        }

        [TestCase("a\u202Eb", @"a\u202Eb")]
        [TestCase("a\u200Bb", @"a\u200Bb")]
        [TestCase("a\u0000b", @"a\u0000b")]
        [TestCase("a\rb", @"a\u000Db")]
        [TestCase("a\uDB40\uDC41b", @"a\U000E0041b")]
        [TestCase("a\u3164b", @"a\u3164b")]
        [TestCase("a\u2800b", @"a\u2800b")]
        [TestCase("a\n\u200C\nb", "a\n\\u200C\nb")]
        [TestCase("a \uFE0Fb", @"a \uFE0Fb")]
        [TestCase("\u200Da", @"\u200Da")]
        [TestCase("a\u034Fb", @"a\u034Fb")]
        [TestCase("\u200C\u200Ca", @"\u200C\u200Ca")]
        [TestCase("a\u200D\u200Db", "a\u200D\\u200Db")]
        [TestCase("a\uFE0F\uFE0Fb", "a\uFE0F\\uFE0Fb")]
        [TestCase("a\u200D\uFE0Fb", "a\u200D\\uFE0Fb")]
        [TestCase("a\uDB40\uDD00\uDB40\uDD00b", "a\uDB40\uDD00\\U000E0100b")]
        public void EscapeCharactersWithoutAGlyph(string message, string expected)
        {
            Assert.AreEqual(expected, PersonalSignMessage.ToDisplayText(message));
        }

        [TestCase("a\nb")]
        [TestCase("a\n\nb")]
        [TestCase("a  b")]
        [TestCase("a        \nb")]
        [TestCase("\uD83D\uDC4B hi")]
        [TestCase("\uD83D\uDC68\u200D\uD83D\uDC69")]
        [TestCase("\u2764\uFE0F\u200D\uD83D\uDD25")]
        [TestCase("e\u0301")]
        [TestCase("\u0645\u06CC\u200C\u062E")]
        [TestCase("\u0915\u094D\u200D\u0937")]
        [TestCase("\u09B0\u200D\u09CD\u09AF")]
        [TestCase("\u845B\uDB40\uDD00")]
        public void KeepOrdinaryTextAsItIs(string message)
        {
            Assert.AreEqual(message, PersonalSignMessage.ToDisplayText(message));
        }

        [Test]
        public void StateTheLengthOfLongGaps()
        {
            Assert.AreEqual("a\n[10 blank lines]\nb", PersonalSignMessage.ToDisplayText("a" + new string('\n', 11) + "b"));
            Assert.AreEqual("a\n[2 blank lines]\nb", PersonalSignMessage.ToDisplayText("a\r\n  \r\n\t\r\nb"));
            Assert.AreEqual("a [200 spaces] b", PersonalSignMessage.ToDisplayText("a" + new string(' ', 200) + "b"));
            Assert.AreEqual("Terms:\n [10 spaces] item", PersonalSignMessage.ToDisplayText("Terms:\n          item"));
            Assert.AreEqual("a\n\n [9 spaces] b", PersonalSignMessage.ToDisplayText("a\r\n\r\n         b"));
        }
    }
}
