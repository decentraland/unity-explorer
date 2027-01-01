using AssetManagement;
using Cysharp.Threading.Tasks;
using DCL.WebRequests;
using System.Collections.Generic;
using System.Threading;

namespace DCL.AssetsProvision.CodeResolver
{
    public class JsCodeResolver
    {
        private readonly IReadOnlyDictionary<AssetSource, WebJsCodeProvider> providers;

        public JsCodeResolver(IWebRequestController webRequestController)
        {
            providers = new Dictionary<AssetSource, WebJsCodeProvider>
            {
                { AssetSource.Web, new WebJsCodeProvider(webRequestController) },
            };
        }

        public UniTask<string> GetCodeContent(CommonArguments commonArguments, CancellationToken ct) =>
            providers[AssetSource.Web].GetJsCodeAsync(commonArguments, ct);
    }
}
