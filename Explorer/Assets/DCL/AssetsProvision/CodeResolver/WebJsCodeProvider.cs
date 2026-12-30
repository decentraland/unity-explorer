using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.WebRequests;
using System.Threading;

namespace DCL.AssetsProvision.CodeResolver
{
    public class WebJsCodeProvider
    {
        private readonly IWebRequestController webRequestController;

        public WebJsCodeProvider(IWebRequestController webRequestController)
        {
            this.webRequestController = webRequestController;
        }

        public async UniTask<string> GetJsCodeAsync(CommonArguments commonArguments, CancellationToken cancellationToken = default)
        {
            string text = await webRequestController.GetAsync(commonArguments, cancellationToken, ReportCategory.SCENE_LOADING).StoreTextAsync();
            return text;
        }
    }
}
