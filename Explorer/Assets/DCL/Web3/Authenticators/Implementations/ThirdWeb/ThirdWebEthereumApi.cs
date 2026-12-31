using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Web3.Chains;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Threading;
using Thirdweb;
using Utility.Multithreading;

namespace DCL.Web3.Authenticators
{
    public class ThirdWebEthereumApi
    {
        // Minimal ABI with a dummy function to create a base transaction that we'll customize
        // This allows us to support ANY contract call by overriding the data field
        private const string MINIMAL_ABI = @"[{""name"":""execute"",""type"":""function"",""inputs"":[],""outputs"":[]}]";

        private readonly ThirdwebClient client;
        private readonly IActiveWalletOwner walletOwner;

        private readonly HashSet<string> whitelistMethods;
        private readonly HashSet<string> readOnlyMethods;
        private readonly BigInteger chainId;
        private readonly Dictionary<BigInteger, string> rpcOverrides;

        public TransactionConfirmationDelegate? TransactionConfirmationCallback { private get; set; }

        private readonly DCLSemaphoreSlim mutex = new ();
        private readonly ThirdWebMetaTxService metaTxService;

        public ThirdWebEthereumApi(
            ThirdwebClient client,
            IActiveWalletOwner walletOwner,
            HashSet<string> whitelistMethods,
            HashSet<string> readOnlyMethods,
            IDecentralandUrlsSource decentralandUrlsSource,
            EthereumNetwork ethereumNetwork,
            Dictionary<BigInteger, string> rpcOverrides)
        {
            this.client = client;
            this.walletOwner = walletOwner;
            this.whitelistMethods = whitelistMethods;
            this.readOnlyMethods = readOnlyMethods;
            this.rpcOverrides = rpcOverrides;

            chainId = ChainUtils.GetChainIdAsInt(ethereumNetwork);

            metaTxService = new ThirdWebMetaTxService(client, URLDomain.FromString(decentralandUrlsSource.Url(DecentralandUrl.MetaTransactionServer)), (request, targetChainId) => SendRpcRequestAsync(request, targetChainId, CancellationToken.None));
        }

        private string GetRpcUrl(int targetChainId)
        {
            if (rpcOverrides.TryGetValue(targetChainId, out string? rpcUrl))
                return rpcUrl;

            throw new Web3Exception($"No RPC endpoint configured for chain {targetChainId}. Add it to ChainRpcOverrides in ThirdWebAuthenticator.");
        }

        public async UniTask<EthApiResponse> SendAsync(EthApiRequest request, Web3RequestSource source, CancellationToken ct)
        {
            // Read before the wait: the request belongs to the wallet that was active when it was made.
            IThirdwebWallet? wallet = walletOwner.ActiveWallet;

            await mutex.WaitAsync(ct);
#if !UNITY_WEBGL
            SynchronizationContext originalSyncContext = SynchronizationContext.Current; // IGNORE_LINE_WEBGL_THREAD_SAFETY_FLAG
#endif

            try
            {
                await UniTask.SwitchToMainThread(ct);

                if (wallet == null)
                {
                    ReportHub.LogError(ReportCategory.AUTHENTICATION, "No active wallet connected");
                    throw new Web3Exception("No active wallet connected");
                }

                if (!whitelistMethods.Contains(request.method))
                {
                    // Scene input rejected by the allow-list, not a fault: warn instead of error
                    ReportHub.LogWarning(ReportCategory.AUTHENTICATION, $"ThirdWeb web3 operation: Method not allowed : {request.method}");
                    throw new Web3MethodNotAllowedException($"The method is not allowed: {request.method}");
                }

                if (IsReadOnly(request))
                    return await SendWithoutConfirmationAsync(wallet, request, ct);

                return await SendWithConfirmationAsync(wallet, request, source, ct);
            }
            finally
            {
#if !UNITY_WEBGL
                if (originalSyncContext != null)
                    await UniTask.SwitchToSynchronizationContext(originalSyncContext, CancellationToken.None);
                else
                    await UniTask.SwitchToMainThread(CancellationToken.None);
#else
                await UniTask.SwitchToMainThread(CancellationToken.None);
#endif

                mutex.Release();
            }
        }

        private bool IsReadOnly(EthApiRequest request)
        {
            foreach (string method in readOnlyMethods)
                if (string.Equals(method, request.method, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        private async UniTask<EthApiResponse> SendWithoutConfirmationAsync(IThirdwebWallet wallet, EthApiRequest request, CancellationToken ct)
        {
            ReportHub.Log(ReportCategory.AUTHENTICATION, $"ThirdWeb web3 operation: Request method={request.method}, readonlyNetwork={request.readonlyNetwork ?? "null"}");

            int? networkChainId = ChainUtils.GetChainIdFromReadonlyNetwork(request.readonlyNetwork);
            int targetChainId = networkChainId ?? (int)chainId;

            // eth_getBalance - can be handled locally for the active wallet (only if same chain)
            if (string.Equals(request.method, "eth_getBalance") && targetChainId == (int)chainId)
            {
                var address = request.@params[0].ToString();
                string walletAddress = await wallet.GetAddress();

                if (string.Equals(address, walletAddress, StringComparison.OrdinalIgnoreCase))
                {
                    BigInteger balance = await wallet.GetBalance(chainId);

                    return new EthApiResponse
                    {
                        id = request.id,
                        jsonrpc = "2.0",
                        result = "0x" + balance.ToString("x"),
                    };
                }
            }

            // Use targetChainId which respects readonlyNetwork for cross-chain queries (e.g., Polygon balance check)
            return await SendRpcRequestAsync(request, targetChainId, ct);
        }

        // low-level calls
        private async UniTask<EthApiResponse> SendRpcRequestAsync(EthApiRequest request, int targetChainId, CancellationToken ct)
        {
            string rpcUrl = GetRpcUrl(targetChainId);

            var rpcRequest = new
            {
                jsonrpc = "2.0",
                request.id,
                request.method,
                request.@params,
            };

            string requestJson = JsonConvert.SerializeObject(rpcRequest);

            IThirdwebHttpClient? httpClient = client.HttpClient;

            var content = new System.Net.Http.StringContent(
                requestJson,
                Encoding.UTF8,
                "application/json"
            );

            ThirdwebHttpResponseMessage? httpResponse = await httpClient.PostAsync(rpcUrl, content, ct);
            ReportHub.Log(ReportCategory.AUTHENTICATION, $"ThirdWeb HTTP Response status: {httpResponse.StatusCode}, IsSuccess={httpResponse.IsSuccessStatusCode}");

            if (!httpResponse.IsSuccessStatusCode)
            {
                string errorText = await httpResponse.Content.ReadAsStringAsync();
                throw new Web3Exception($"RPC request failed: {httpResponse.StatusCode} - {errorText}");
            }

            string responseJson = await httpResponse.Content.ReadAsStringAsync();
            EthApiResponse rpcResponse = JsonConvert.DeserializeObject<EthApiResponse>(responseJson);

            if (rpcResponse.error != null)
                throw new Web3Exception($"RPC {request.method} failed: code {rpcResponse.error.code} {rpcResponse.error.message}");

            return new EthApiResponse
            {
                id = request.id,
                jsonrpc = "2.0",
                result = rpcResponse.result,
            };
        }

        /// <summary>
        ///     Handles methods that require user confirmation (signing, transactions)
        /// </summary>
        private async UniTask<EthApiResponse> SendWithConfirmationAsync(IThirdwebWallet wallet, EthApiRequest request, Web3RequestSource source, CancellationToken ct)
        {
            TransactionConfirmationDelegate askUser = TransactionConfirmationCallback ?? throw new Web3Exception("The request needs a confirmation and no confirmation callback is set");

            TransactionConfirmationRequest confirmationRequest = await CreateConfirmationRequestAsync(wallet, request, ct);

            // For Internal requests (Gifting, Donations, etc.), hide description and details panel
            // since they are already displayed in the feature-specific UI
            if (source == Web3RequestSource.Internal)
            {
                confirmationRequest.HideDescription = true;
                confirmationRequest.HideDetailsPanel = true;
            }

            ThrowIfWalletChanged(wallet);

            bool isConfirmed = await askUser(confirmationRequest, ct);

            // Both checked before the answer: a confirmation that is cancelled or no longer applies can answer false too.
            ct.ThrowIfCancellationRequested();
            ThrowIfWalletChanged(wallet);

            if (!isConfirmed)
                throw new Web3Exception("Transaction rejected by user");

            // Wallet signing methods
            if (string.Equals(request.method, "personal_sign"))
            {
                // personal_sign params: [message, address]
                var message = request.@params[0].ToString();

                string signature = PersonalSignMessage.TryDecodeHex(message, out byte[] bytes)
                    ? await wallet.PersonalSign(bytes)
                    : await wallet.PersonalSign(message);

                return new EthApiResponse
                {
                    id = request.id,
                    jsonrpc = "2.0",
                    result = signature,
                };
            }

            if (string.Equals(request.method, "eth_signTypedData_v4"))
            {
                // eth_signTypedData_v4 params: [address, typedData]
                var typedDataJson = request.@params[1].ToString();
                string signature = await wallet.SignTypedDataV4(typedDataJson);

                return new EthApiResponse
                {
                    id = request.id,
                    jsonrpc = "2.0",
                    result = signature,
                };
            }

            if (string.Equals(request.method, "eth_sendTransaction"))
            {
                // Internal transactions (gifting, donations) use meta-transactions via Decentraland relay
                return await HandleSendTransactionAsync(wallet, request, useMetaTx: source == Web3RequestSource.Internal);
            }

            // Fallback for any other non-read-only methods
            throw new Web3Exception($"Unsupported method requiring confirmation: {request.method}");
        }

        private void ThrowIfWalletChanged(IThirdwebWallet wallet)
        {
            if (!IsActive(wallet))
                throw new Web3Exception("The active wallet changed while the request was waiting");
        }

        private bool IsActive(IThirdwebWallet wallet) =>
            ReferenceEquals(walletOwner.ActiveWallet, wallet);

        /// <summary>
        ///     Creates a confirmation request object with transaction details for the UI
        /// </summary>
        private async UniTask<TransactionConfirmationRequest> CreateConfirmationRequestAsync(IThirdwebWallet wallet, EthApiRequest request, CancellationToken ct)
        {
            var confirmationRequest = new TransactionConfirmationRequest
            {
                Method = request.method,
                ChainId = (int)chainId,
                NetworkName = ChainUtils.GetNetworkNameById((int)chainId),
                IsWalletActive = () => IsActive(wallet),
            };

            // personal_sign params: [message, address]
            if (string.Equals(request.method, "personal_sign") && request.@params.Length > 0)
                confirmationRequest.Message = request.@params[0].ToString();

            // eth_signTypedData_v4 params: [address, typedData]
            if (string.Equals(request.method, "eth_signTypedData_v4") && request.@params.Length > 1)
                confirmationRequest.TypedData = request.@params[1].ToString();

            // Extract additional details for eth_sendTransaction
            if (string.Equals(request.method, "eth_sendTransaction") && request.@params.Length > 0)
            {
                (string? to, string? value, string? data) = Web3Utils.ParseSendTxRequestParams(request);

                confirmationRequest.To = to;
                confirmationRequest.Value = value != "0x0" ? value : null;
                confirmationRequest.Data = data != "0x" ? data : null;

                try
                {
                    BigInteger balanceWei = await wallet.GetBalance(chainId);
                    confirmationRequest.BalanceEth = balanceWei.ToString().ToEth(decimalsToDisplay: 6, addCommas: false);
                }
                catch (Exception e)
                {
                    ReportHub.LogWarning(ReportCategory.AUTHENTICATION, $"ThirdWeb Failed to fetch balance for confirmation popup: {e.Message}");
                    confirmationRequest.BalanceEth = "0.0";
                }

                try
                {
                    // Re-parse to build txObject for estimateGas
                    string from = await wallet.GetAddress();
                    var txObject = new { from, to, value, data };

                    var estimateGasRequest = new EthApiRequest
                    {
                        id = request.id,
                        method = "eth_estimateGas",
                        @params = new object[] { txObject },
                    };

                    EthApiResponse estimateGasResponse = await SendRpcRequestAsync(estimateGasRequest, (int)chainId, ct);
                    string gasLimitHex = estimateGasResponse.result?.ToString() ?? "0x0";
                    BigInteger gasLimit = gasLimitHex.HexToNumber();

                    // eth_gasPrice
                    var gasPriceRequest = new EthApiRequest
                    {
                        id = request.id,
                        method = "eth_gasPrice",
                        @params = Array.Empty<object>(),
                    };

                    EthApiResponse gasPriceResponse = await SendRpcRequestAsync(gasPriceRequest, (int)chainId, ct);
                    string gasPriceHex = gasPriceResponse.result?.ToString() ?? "0x0";
                    BigInteger gasPriceWei = gasPriceHex.HexToNumber();

                    BigInteger feeWei = gasLimit * gasPriceWei;
                    confirmationRequest.EstimatedGasFeeEth = feeWei.ToString().ToEth(decimalsToDisplay: 6, addCommas: false);
                }
                catch (Exception e)
                {
                    ReportHub.LogWarning(ReportCategory.AUTHENTICATION, $"ThirdWeb Failed to estimate gas fee for confirmation popup: {e.Message}");
                    confirmationRequest.EstimatedGasFeeEth = "0.0";
                }
            }

            return confirmationRequest;
        }

        private async UniTask<EthApiResponse> HandleSendTransactionAsync(IThirdwebWallet wallet, EthApiRequest request, bool useMetaTx = false)
        {
            (string? to, string? value, string? data) = Web3Utils.ParseSendTxRequestParams(request);

            if (string.IsNullOrEmpty(to))
                throw new Web3Exception("eth_sendTransaction requires 'to' address");

            BigInteger weiValue = Web3Utils.ParseHexToBigInteger(value);

            // For meta-transactions (internal ops like gifting), use Decentraland relay
            // The user signs an EIP-712 message, and the relay pays for gas
            if (useMetaTx && !string.IsNullOrEmpty(data) && data != "0x")
            {
                string txHash = await metaTxService.SendMetaTransactionAsync(wallet, to, data);

                return new EthApiResponse
                {
                    id = request.id,
                    jsonrpc = "2.0",
                    result = txHash,
                };
            }

            // For simple ETH transfers (no data), use Transfer method
            if (string.IsNullOrEmpty(data) || data == "0x")
            {
                ThirdwebTransactionReceipt? txReceipt = await wallet.Transfer(
                    chainId,
                    to,
                    weiValue
                );

                return new EthApiResponse
                {
                    id = request.id,
                    jsonrpc = "2.0",
                    result = txReceipt.TransactionHash,
                };
            }

            // For contract interactions, decode the data and use ThirdwebContract.Prepare with proper ABI
            // This is the recommended approach by Thirdweb SDK
            string hash = await ExecuteContractCallAsync(wallet, to, data, weiValue);

            return new EthApiResponse
            {
                id = request.id,
                jsonrpc = "2.0",
                result = hash,
            };
        }

        /// <summary>
        ///     Executes a contract call with pre-encoded data.
        ///     Creates a base transaction using a minimal ABI, then overrides the data field
        ///     with the actual encoded calldata. This supports ANY contract call.
        /// </summary>
        private async UniTask<string> ExecuteContractCallAsync(IThirdwebWallet wallet, string contractAddress, string data, BigInteger weiValue)
        {
            // Create contract with minimal ABI containing a dummy function
            ThirdwebContract contract = await ThirdwebContract.Create(
                client,
                contractAddress,
                chainId,
                MINIMAL_ABI
            );

            // Create a base transaction using the dummy function
            ThirdwebTransaction transaction = await ThirdwebContract.Prepare(
                wallet,
                contract,
                "execute",
                weiValue
            );

            // Override the data field with the actual pre-encoded calldata
            // This allows us to support ANY contract function, not just predefined ones
            transaction = transaction.SetData(data);

            return await ThirdwebTransaction.Send(transaction);
        }
    }
}
