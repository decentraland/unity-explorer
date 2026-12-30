using Cysharp.Threading.Tasks;
using DCL.AssetsProvision.CodeResolver;
using DCL.WebRequests;
using System.Threading;

namespace SceneRuntime.Factory.WebSceneSource
{
    public class WebJsSources : IWebJsSources
    {
        private readonly JsCodeResolver codeContentResolver;

        public WebJsSources(JsCodeResolver codeContentResolver)
        {
            this.codeContentResolver = codeContentResolver;
        }

        public UniTask<string> SceneSourceCodeAsync(CommonArguments commonArguments, CancellationToken ct) =>
            codeContentResolver.GetCodeContent(commonArguments, ct);
    }
}
