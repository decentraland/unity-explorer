using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DCL.Web3
{
    /// <summary>
    ///     Reads the message of a `personal_sign` request, which is either plain text or hex-encoded bytes.
    /// </summary>
    public static class PersonalSignMessage
    {
        /// <summary>
        ///     What a character follows. Joiners, variation selectors and marks change it and have no glyph of their own.
        /// </summary>
        private enum Preceding
        {
            Nothing,
            Glyph,
            Selector,
            Joiner,
        }

        private const string HEX_PREFIX = "0x";
        private const int MAX_SPACES = 8;
        private const char ZERO_WIDTH_NON_JOINER = '\u200C';
        private const char ZERO_WIDTH_JOINER = '\u200D';

        private static readonly Encoding STRICT_UTF8 = new UTF8Encoding(false, true);
        private static readonly Regex WHITESPACE_RUN = new (@"\s{3,}");

        /// <summary>
        ///     True only for whole bytes with the `0x` prefix. Anything else is plain text.
        /// </summary>
        public static bool TryDecodeHex(string message, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();

            if (message.Length <= HEX_PREFIX.Length || message.Length % 2 != 0 || !message.StartsWith(HEX_PREFIX, StringComparison.OrdinalIgnoreCase))
                return false;

            var decoded = new byte[(message.Length - HEX_PREFIX.Length) / 2];

            for (var i = 0; i < decoded.Length; i++)
                if (!byte.TryParse(message.AsSpan(HEX_PREFIX.Length + (i * 2), 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out decoded[i]))
                    return false;

            bytes = decoded;
            return true;
        }

        /// <summary>
        ///     The message as readable text. Bytes that are not UTF-8 stay in hex, characters without a glyph
        ///     are written as escape sequences and long gaps are replaced by their length.
        /// </summary>
        public static string ToDisplayText(string message)
        {
            string text = message;

            if (TryDecodeHex(message, out byte[] bytes))
            {
                try { text = STRICT_UTF8.GetString(bytes); }
                catch (ArgumentException) { return message; }
            }

            return EscapeInvisibleCharacters(WHITESPACE_RUN.Replace(text, static run => DescribeGap(run.Value)));
        }

        /// <summary>
        ///     Writes characters without a glyph as escape sequences and leaves spaces and line breaks as they are.
        /// </summary>
        public static string EscapeInvisibleCharacters(string text)
        {
            var result = new StringBuilder(text.Length);
            var preceding = Preceding.Nothing;

            for (var i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c is '\n' or '\t')
                {
                    result.Append(c);
                    preceding = Preceding.Nothing;
                    continue;
                }

                // The line break that follows is the one that is rendered.
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    continue;

                bool isPair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);

                if (IsInvisible(text, i, preceding))
                {
                    result.Append(isPair ? $"\\U{char.ConvertToUtf32(c, text[i + 1]):X8}" : $"\\u{(int)c:X4}");
                    preceding = Preceding.Nothing;
                }
                else
                {
                    result.Append(c);

                    if (isPair)
                        result.Append(text[i + 1]);

                    preceding = IsJoiner(c) ? Preceding.Joiner
                        : IsVariationSelector(text, i) ? Preceding.Selector
                        : char.IsWhiteSpace(c) ? Preceding.Nothing
                        : Preceding.Glyph;
                }

                if (isPair)
                    i++;
            }

            return result.ToString();
        }

        private static string DescribeGap(string gap)
        {
            var lineBreaks = 0;
            var spaces = 0;

            foreach (char c in gap)
            {
                if (c == '\n')
                    lineBreaks++;
                else if (c != '\r')
                    spaces++;
            }

            if (lineBreaks > 2)
                return $"\n[{lineBreaks - 1} blank lines]\n";

            return spaces > MAX_SPACES ? $"{new string('\n', lineBreaks)} [{spaces} spaces] " : gap;
        }

        private static bool IsInvisible(string text, int index, Preceding preceding)
        {
            char c = text[index];

            // One selector and one joiner can change the glyph they follow. Any further ones do nothing.
            if (IsVariationSelector(text, index))
                return preceding != Preceding.Glyph;

            if (IsJoiner(c))
                return preceding is Preceding.Nothing or Preceding.Joiner;

            // Letters, symbols and marks with a blank glyph.
            if (c is '\u034F' or '\u115F' or '\u1160' or '\u17B4' or '\u17B5' or '\u2800' or '\u3164' or '\uFFA0')
                return true;

            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(text, index);

            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
                return preceding == Preceding.Nothing;

            return category is UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse
                or UnicodeCategory.Surrogate
                or UnicodeCategory.OtherNotAssigned;
        }

        private static bool IsJoiner(char c) =>
            c is ZERO_WIDTH_JOINER or ZERO_WIDTH_NON_JOINER;

        private static bool IsVariationSelector(string text, int index) =>
            text[index] is (>= '\uFE00' and <= '\uFE0F') or (>= '\u180B' and <= '\u180D') or '\u180F'
            || (text[index] == '\uDB40' && index + 1 < text.Length && text[index + 1] is >= '\uDD00' and <= '\uDDEF');
    }
}
