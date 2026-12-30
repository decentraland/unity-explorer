using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Text;

namespace DCL.Web3
{
    /// <summary>
    ///     Validates the params of the signature requests a scene can make. Any other method is left as it is.
    /// </summary>
    public static class SceneSignRequestValidator
    {
        private const string PERSONAL_SIGN = "personal_sign";
        private const string ETH_SIGN_TYPED_DATA_V4 = "eth_signTypedData_v4";
        private const string DOMAIN_TYPE = "EIP712Domain";
        private const int TYPED_DATA_KEYS = 4; // types, primaryType, domain and message

        private const int MAX_MESSAGE_LENGTH = 4096;
        private const int MAX_PARAM_LENGTH = 2 + (MAX_MESSAGE_LENGTH * 6); // The prefix, then up to 3 bytes per character
        private const int MAX_TYPED_DATA_LENGTH = 16384; // As the popup shows it, with indentation

        // Reserved layout: a title line, a line with an address after its label, and at least one more line.
        private const int RESERVED_MIN_LINES = 3;
        private const int RESERVED_ADDRESS_LINE = 1;
        private const int RESERVED_ADDRESS_OFFSET = 19;
        private const int ADDRESS_LENGTH = 40; // 20 bytes

        private static readonly JsonLoadSettings NO_DUPLICATE_KEYS = new () { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error };

        /// <exception cref="Web3MethodNotAllowedException">The params are not supported for the method.</exception>
        public static void EnsureValid(EthApiRequest request)
        {
            if (string.Equals(request.method, PERSONAL_SIGN, StringComparison.OrdinalIgnoreCase))
                EnsureValidMessage(request.@params);
            else if (string.Equals(request.method, ETH_SIGN_TYPED_DATA_V4, StringComparison.OrdinalIgnoreCase))
                EnsureValidTypedData(request.@params);
        }

        private static void EnsureValidMessage(object?[] @params)
        {
            if (@params.Length == 0 || @params[0] == null)
                throw InvalidParams($"{PERSONAL_SIGN} requires a message");

            foreach (object? param in @params)
            {
                if (param == null)
                    continue;

                string text = param.ToString();

                if (IsTooLong(text))
                    throw InvalidParams($"{PERSONAL_SIGN} supports messages of up to {MAX_MESSAGE_LENGTH} characters");

                if (IsReserved(text))
                    throw InvalidParams($"{PERSONAL_SIGN} does not support this message");
            }
        }

        private static bool IsTooLong(string param)
        {
            if (param.Length > MAX_PARAM_LENGTH)
                return true;

            int length = PersonalSignMessage.TryDecodeHex(param, out byte[] bytes) ? Encoding.UTF8.GetCharCount(bytes) : param.Length;
            return length > MAX_MESSAGE_LENGTH;
        }

        private static bool IsReserved(string param)
        {
            if (HasReservedLayout(param))
                return true;

            // Hex can come without its prefix or its leading zero.
            string digits = param.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? param[2..] : param;
            string hex = digits.Length % 2 == 0 ? $"0x{digits}" : $"0x0{digits}";

            return PersonalSignMessage.TryDecodeHex(hex, out byte[] bytes) && HasReservedLayout(Encoding.UTF8.GetString(bytes));
        }

        private static bool HasReservedLayout(string text)
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n');

            if (lines.Length < RESERVED_MIN_LINES || lines[RESERVED_ADDRESS_LINE].Length <= RESERVED_ADDRESS_OFFSET)
                return false;

            ReadOnlySpan<char> address = lines[RESERVED_ADDRESS_LINE].AsSpan(RESERVED_ADDRESS_OFFSET).Trim();

            if (address.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                address = address[2..];

            if (address.Length != ADDRESS_LENGTH)
                return false;

            foreach (char c in address)
                if (!Uri.IsHexDigit(c))
                    return false;

            return true;
        }

        private static void EnsureValidTypedData(object?[] @params)
        {
            // [address, typedData]
            if (@params.Length < 2 || @params[1]?.ToString() is not { } typedData || !IsFullyDeclared(typedData))
                throw InvalidParams($"{ETH_SIGN_TYPED_DATA_V4} requires typed data whose fields are all declared in its types");

            if (TransactionRawPayload.FormatTypedData(typedData).Length > MAX_TYPED_DATA_LENGTH)
                throw InvalidParams($"{ETH_SIGN_TYPED_DATA_V4} supports typed data of up to {MAX_TYPED_DATA_LENGTH} characters, counted with indentation");
        }

        private static Web3MethodNotAllowedException InvalidParams(string message) =>
            new (message, Web3MethodNotAllowedException.INVALID_PARAMS);

        private static bool IsFullyDeclared(string typedDataJson)
        {
            JObject typedData;

            try { typedData = JObject.Parse(typedDataJson, NO_DUPLICATE_KEYS); }
            catch (JsonException) { return false; }

            return typedData.Count == TYPED_DATA_KEYS
                   && typedData["types"] is JObject types
                   && typedData["primaryType"] is JValue { Value: string primaryType }
                   && typedData["domain"] is JObject domain
                   && typedData["message"] is JObject message
                   && MatchesStruct(types, DOMAIN_TYPE, domain)
                   && MatchesStruct(types, primaryType, message);
        }

        private static bool MatchesStruct(JObject types, string structName, JObject value)
        {
            if (types[structName] is not JArray fields)
                return false;

            foreach (JProperty property in value.Properties())
            {
                string? fieldType = FieldType(fields, property.Name);

                if (fieldType == null || !MatchesType(types, fieldType, property.Value))
                    return false;
            }

            return true;
        }

        private static string? FieldType(JArray fields, string name)
        {
            foreach (JToken field in fields)
                if (field is JObject declaration && string.Equals(declaration["name"]?.ToString(), name, StringComparison.Ordinal))
                    return declaration["type"]?.ToString();

            return null;
        }

        private static bool MatchesType(JObject types, string type, JToken value)
        {
            int arrayStart = type.LastIndexOf('[');

            if (arrayStart >= 0)
            {
                if (value is not JArray items)
                    return false;

                string itemType = type[..arrayStart];

                foreach (JToken item in items)
                    if (!MatchesType(types, itemType, item))
                        return false;

                return true;
            }

            // A struct can be null, and anything `types` does not list is a primitive.
            return value is JObject nested ? MatchesStruct(types, type, nested) : value is JValue;
        }
    }
}
