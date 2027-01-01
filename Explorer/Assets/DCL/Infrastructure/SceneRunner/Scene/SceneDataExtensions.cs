using DCL.WebRequests;
using System;

namespace SceneRunner.Scene
{
    public static class SceneDataExtensions
    {
        /// <summary>
        ///     Rules for an address resolved from a component or a call of the scene: <see cref="ISceneData.ContentPolicy" /> when it is one of
        ///     the scene files, <see cref="ISceneData.RequestPolicy" /> when it is picked by the scene code.
        /// </summary>
        public static CommonArguments.SchemePolicy PolicyFor(this ISceneData sceneData, string url)
        {
            string contentBase = sceneData.SceneContent.ContentBaseUrl.Value;

            return !string.IsNullOrEmpty(contentBase) && url.StartsWith(contentBase, StringComparison.Ordinal)
                ? SceneUrlPolicy.Narrow(url, sceneData.ContentPolicy)
                : sceneData.RequestPolicy;
        }
    }
}
