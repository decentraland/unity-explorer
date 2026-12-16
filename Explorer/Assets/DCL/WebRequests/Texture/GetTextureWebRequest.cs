using Cysharp.Threading.Tasks;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Profiling;
using System;
using System.Threading;
using UnityEngine;
using UnityEngine.Networking;
using Utility;
using Utility.Networking;

namespace DCL.WebRequests
{
    /// <summary>
    ///     Representation of the created web request dedicated to download a texture
    /// </summary>
    public readonly struct GetTextureWebRequest : ITypedWebRequest
    {
        private readonly string url;
        private readonly TextureType textureType;

        private GetTextureWebRequest(UnityWebRequest unityWebRequest, string url, TextureType textureType)
        {
            this.url = url;
            this.textureType = textureType;
            UnityWebRequest = unityWebRequest;
        }

        public UnityWebRequest UnityWebRequest { get; }

        public bool Idempotent => true;

        /// <summary>
        ///     Creates the texture
        /// </summary>
        public static CreateTextureOp CreateTexture(TextureWrapMode wrapMode, FilterMode filterMode = FilterMode.Point) =>
            new (wrapMode, filterMode);

        internal static GetTextureWebRequest Initialize(string url, GetTextureArguments textureArguments, IDecentralandUrlsSource urlsSource, bool ktxEnabled)
        {
            bool useKtx = textureArguments.UseKtx && ktxEnabled && KtxNativeSupport.IsSupported && !LoopbackUrls.IsLoopbackWebUrl(url);
            string requestUrl = useKtx ? ConverterUrl(url, textureArguments.TextureType, urlsSource) : url;
            UnityWebRequest webRequest = textureArguments.DecodeOffMainThread && !useKtx
                ? NonReadableTextureRequest(requestUrl, textureArguments.TextureType)
                : UnityWebRequest.Get(requestUrl);

            if (textureArguments.DisableRedirects)
                webRequest.redirectLimit = 0;

            return new GetTextureWebRequest(webRequest, requestUrl, textureArguments.TextureType);
        }

        /// <summary>
        ///     The media converter cannot tell what an image is used for, so the request names the conversion that fits the texture type.
        /// </summary>
        private static string ConverterUrl(string url, TextureType textureType, IDecentralandUrlsSource urlsSource)
        {
            string converterUrl = string.Format(urlsSource.Url(DecentralandUrl.MediaConverter), Uri.EscapeDataString(url));

            return textureType switch
                   {
                       // Block compression leaves visible steps on low-contrast normal maps, so they come back as a resized PNG
                       TextureType.NormalMap => converterUrl + "&imageFormat=png",

                       // Sky images are kept up to 4096x2048 instead of the converter's standard 1024x1024
                       TextureType.Skybox => converterUrl + "&imageFormat=uastc_skybox",
                       _ => converterUrl,
                   };
        }

        private static UnityWebRequest NonReadableTextureRequest(string url, TextureType textureType)
        {
            DownloadedTextureParams parameters = DownloadedTextureParams.Default;
            parameters.readable = false;
            parameters.mipmapChain = false;
            parameters.linearColorSpace = textureType == TextureType.NormalMap;
            return UnityWebRequestTexture.GetTexture(url, parameters);
        }

        public readonly struct CreateTextureOp : IWebRequestOp<GetTextureWebRequest, Texture2D>
        {
            private readonly TextureWrapMode wrapMode;
            private readonly FilterMode filterMode;

            public CreateTextureOp(TextureWrapMode wrapMode, FilterMode filterMode)
            {
                this.wrapMode = wrapMode;
                this.filterMode = filterMode;
            }

            public UniTask<Texture2D?> ExecuteAsync(GetTextureWebRequest webRequest, CancellationToken ct)
            {
                string? contentType = webRequest.UnityWebRequest.GetResponseHeader("Content-Type");

                return contentType == "image/ktx2" ? ExecuteKtxAsync(webRequest) : ExecuteNoCompressionAsync(webRequest);
            }

            private UniTask<Texture2D?> ExecuteNoCompressionAsync(GetTextureWebRequest webRequest)
            {
                Texture2D texture;

                if (webRequest.UnityWebRequest.downloadHandler is DownloadHandlerTexture) { texture = DownloadHandlerTexture.GetContent(webRequest.UnityWebRequest); }
                else
                {
                    // If there's no DownloadHandlerTexture the texture needs to be created from scratch with the
                    // downloaded tex data
                    var data = webRequest.UnityWebRequest.downloadHandler?.data;

                    if (data == null)
                        throw new Exception("Texture content is empty");

                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false,
                        linear: webRequest.textureType == TextureType.NormalMap);

                    if (!texture.LoadImage(data)) { throw new Exception($"Failed to load image from data: {webRequest.url}"); }
                }

                texture.wrapMode = wrapMode;
                texture.filterMode = filterMode;
                texture.SetDebugName(webRequest.url);
                ProfilingCounters.TexturesAmount.Value++;
                return UniTask.FromResult<Texture2D?>(texture);
            }

            private async UniTask<Texture2D?> ExecuteKtxAsync(GetTextureWebRequest webRequest)
            {
                // TODO: .data creates an array
                var data = webRequest.UnityWebRequest.downloadHandler?.data;

                if (data == null)
                    throw new Exception($"Texture content is empty: {webRequest.url}");

                // BaseColour or any colour image should be non-linear; Metallic-roughness, normals or any data based textures should be linear.
                // readable: true keeps the decoded texture CPU-readable.
                Texture2D texture = await KtxTextureDecoder.DecodeAsync(data, webRequest.textureType == TextureType.NormalMap, wrapMode, filterMode, readable: true, webRequest.url);

                ProfilingCounters.TexturesAmount.Value++;
                return texture;
            }
        }
    }
}
