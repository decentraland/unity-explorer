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

        private static string DescribeGap(string gap)
        {
            var lineBreaks = 0;

            foreach (char c in gap)
                if (c == '\n')
                    lineBreaks++;

            if (lineBreaks > 2)
                return $"\n[{lineBreaks - 1} blank lines]\n";

            return gap.Length > MAX_SPACES ? $" [{gap.Length} spaces] " : gap;
        }

        private static string EscapeInvisibleCharacters(string text)
        {
            var result = new StringBuilder(text.Length);
            var followsGlyph = false;

            for (var i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c is '\n' or '\t')
                {
                    result.Append(c);
                    followsGlyph = false;
                    continue;
                }

                // The line break that follows is the one that is rendered.
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    continue;

                bool isPair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);

                if (IsInvisible(c, CharUnicodeInfo.GetUnicodeCategory(text, i), followsGlyph))
                    result.Append(isPair ? $"\\U{char.ConvertToUtf32(c, text[i + 1]):X8}" : $"\\u{(int)c:X4}");
                else if (isPair)
                    result.Append(c).Append(text[i + 1]);
                else
                    result.Append(c);

                followsGlyph = !char.IsWhiteSpace(c);

                if (isPair)
                    i++;
            }

            return result.ToString();
        }

        private static bool IsInvisible(char c, UnicodeCategory category, bool followsGlyph)
        {
            // Joiners and combining marks change the glyph they follow.
            if (c is ZERO_WIDTH_JOINER or ZERO_WIDTH_NON_JOINER || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
                return !followsGlyph;

            // Letters and symbols with a blank glyph.
            if (c is '\u115F' or '\u1160' or '\u2800' or '\u3164' or '\uFFA0')
                return true;

            return category is UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse
                or UnicodeCategory.Surrogate
                or UnicodeCategory.OtherNotAssigned;
        }
    }
}
