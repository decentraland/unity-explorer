namespace DCL.Web3
{
    /// <summary>Separates allow-list rejections from genuine engine or provider faults, which must be reported differently.</summary>
    public class Web3MethodNotAllowedException : Web3Exception
    {
        // JSON-RPC 2.0 error codes: https://www.jsonrpc.org/specification#error_object
        public const long METHOD_NOT_FOUND = -32601;
        public const long INVALID_PARAMS = -32602;

        public long Code { get; }

        public Web3MethodNotAllowedException(string message, long code = METHOD_NOT_FOUND)
            : base(message)
        {
            Code = code;
        }
    }
}
