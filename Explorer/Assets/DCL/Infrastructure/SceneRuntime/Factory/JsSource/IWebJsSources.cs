using Cysharp.Threading.Tasks;
using DCL.WebRequests;
using System.Threading;

namespace SceneRuntime.Factory.WebSceneSource
{
    public interface IWebJsSources
    {
        UniTask<string> SceneSourceCodeAsync(CommonArguments commonArguments, CancellationToken ct);
    }
}
