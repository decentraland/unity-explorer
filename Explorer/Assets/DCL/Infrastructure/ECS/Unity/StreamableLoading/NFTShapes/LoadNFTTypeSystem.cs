using Arch.Core;
using Arch.SystemGroups;
using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.WebRequests;
using ECS.Prioritization.Components;
using ECS.StreamableLoading.Cache;
using ECS.StreamableLoading.Common.Components;
using ECS.StreamableLoading.Common.Systems;
using ECS.StreamableLoading.NFTShapes.DTOs;
using System;
using System.Threading;

namespace ECS.StreamableLoading.NFTShapes
{
    [UpdateInGroup(typeof(StreamableLoadingGroup))]
    [LogCategory(ReportCategory.NFT_SHAPE_WEB_REQUEST)]
    public partial class LoadNFTTypeSystem : LoadSystemBase<NftTypeResult, GetNFTTypeIntention>
    {
        private const long MAX_PREVIEW_SIZE = 8388608;

        private readonly IWebRequestController webRequestController;
        private readonly IDecentralandUrlsSource urlsSource;
        private readonly bool ktxEnabled;
        private readonly CommonArguments.SchemePolicy contentPolicy;

        public LoadNFTTypeSystem(World world, IStreamableCache<NftTypeResult, GetNFTTypeIntention> cache,
            IWebRequestController webRequestController, bool ktxEnabled, IDecentralandUrlsSource urlsSource,
            CommonArguments.SchemePolicy contentPolicy)
            : base(world, cache)
        {
            this.webRequestController = webRequestController;
            this.urlsSource = urlsSource;
            this.ktxEnabled = ktxEnabled;
            this.contentPolicy = contentPolicy;
        }

        protected override async UniTask<StreamableLoadingResult<NftTypeResult>> FlowInternalAsync(GetNFTTypeIntention intention,
            StreamableLoadingState state, IPartitionComponent partition, CancellationToken ct)
        {
            string imageUrl = await ImageUrlAsync(intention.CommonArguments, ct);

            // The address comes from the metadata of the token
            bool isAllowed = ktxEnabled
                ? SceneUrlPolicy.AllowsImage(imageUrl, CommonArguments.SchemePolicy.HttpsOnly)
                : SceneUrlPolicy.AllowsWebRequest(imageUrl, CommonArguments.SchemePolicy.HttpsOnly);

            if (!isAllowed)
                return new StreamableLoadingResult<NftTypeResult>(GetReportCategory(), new Exception($"Image URL is not an available public address: {imageUrl}"));

            string convertUrl = ktxEnabled ? string.Format(urlsSource.Url(DecentralandUrl.MediaConverter), Uri.EscapeDataString(imageUrl)) : imageUrl;

            WebContentInfo contentInfo = await webRequestController.HeadAsync<ContentInfoOp, WebContentInfo>(
                new CommonArguments(URLAddress.FromString(convertUrl), RetryPolicy.NONE, allowedSchemes: SceneUrlPolicy.Narrow(convertUrl, contentPolicy)),
                new ContentInfoOp(), default(GenericHeadArguments), ct, GetReportData());

            if (!ktxEnabled && contentInfo is { Type: WebContentInfo.ContentType.Image, SizeInBytes: > MAX_PREVIEW_SIZE })
                return new StreamableLoadingResult<NftTypeResult>(GetReportCategory(), new Exception("Image size is too big"));

            // A video is played from its original address
            if (contentInfo.Type == WebContentInfo.ContentType.Video && !SceneUrlPolicy.AllowsWebRequest(imageUrl, CommonArguments.SchemePolicy.HttpsOnly))
                return new StreamableLoadingResult<NftTypeResult>(GetReportCategory(), new Exception($"Video URL is not a public https address: {imageUrl}"));

            return new StreamableLoadingResult<NftTypeResult>(new NftTypeResult(contentInfo.Type, URLAddress.FromString(imageUrl)));
        }

        private async UniTask<string> ImageUrlAsync(CommonArguments commonArguments, CancellationToken ct)
        {
            GenericDownloadHandlerUtils.Adapter<GenericGetRequest, GenericGetArguments> infoRequest = webRequestController.GetAsync(commonArguments, ct, GetReportData());
            var nft = await infoRequest.CreateFromJson<NftInfoDto>(WRJsonParser.Unity, WRThreadFlags.SwitchBackToMainThread);
            return nft.ImageUrl();
        }

        private readonly struct ContentInfoOp : IWebRequestOp<GenericHeadRequest, WebContentInfo>
        {
            public async UniTask<WebContentInfo?> ExecuteAsync(GenericHeadRequest webRequest, CancellationToken ct) =>
                await WebContentInfo.FetchAsync(webRequest.UnityWebRequest);
        }
    }
}
