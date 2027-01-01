/* 
   TODO WebGL branch uses mocking like:

   41   │             catch (Exception e)
   42   │             {
   43   │                 return Task.CompletedTask;
   44   │                 //return Task.FromException(e).ToPromise();
   45   │             }

   We need to test it on WebGL build later to be sure we can use promises safely,
   meanwhile: TRUST_WEBGL_SYSTEM_TASKS_SAFETY_FLAG
*/

using DCL.WebRequests;
using JetBrains.Annotations;
using Microsoft.ClearScript.JavaScript;
using SceneRunner.Scene.ExceptionsHandling;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SceneRuntime.Apis.Modules
{
    public class WebSocketApiWrapper : JsApiWrapper<IWebSocketApi>
    {
        private readonly IJavaScriptApiExceptionsHandler exceptionsHandler;
        private readonly CommonArguments.SchemePolicy allowedSchemes;

        public WebSocketApiWrapper(IWebSocketApi api, IJavaScriptApiExceptionsHandler exceptionsHandler, CancellationTokenSource disposeCts, CommonArguments.SchemePolicy allowedSchemes)
            : base(api, disposeCts)
        {
            this.exceptionsHandler = exceptionsHandler;
            this.allowedSchemes = allowedSchemes;
        }

        [PublicAPI("Used by StreamingAssets/Js/Modules/webSocketApi.js")]
        public int Create(string url) =>
            api.CreateWebSocket(url);

        [PublicAPI("Used by StreamingAssets/Js/Modules/webSocketApi.js")]
        public int GetState(int webSocketId) =>
            (int)api.GetState(webSocketId);

        [PublicAPI("Used by StreamingAssets/Js/Modules/webSocketApi.js")]
        public object ConnectAsync(int websocketId, string url)
        {
            try
            {
                if (!SceneUrlPolicy.AllowsWebSocket(url, allowedSchemes))
                    throw new Exception("Can't connect to this address, please use a public wss one, or a local server while previewing the scene from this machine. url=" + url);

                return api.ConnectAsync(websocketId, url, disposeCts.Token).ReportAndRethrowException(exceptionsHandler).ToDisconnectedPromise(this);
            }
            catch (Exception e)
            {
                return Task.FromException(e).ToPromise();
            }
        }

        [PublicAPI("Used by StreamingAssets/Js/Modules/webSocketApi.js")]
        public object SendAsync(int webSocketId, string str)
        {
            try
            {
                return api.SendTextAsync(webSocketId, str, disposeCts.Token)
                          .ReportAndRethrowException(exceptionsHandler)
                          .ToDisconnectedPromise(this);
            }
            catch (Exception e) { return Task.FromException(e).ToPromise(); }
        }

        [PublicAPI("Used by StreamingAssets/Js/Modules/webSocketApi.js")]
        public object SendAsync(int webSocketId, IArrayBuffer arrayBuffer)
        {
            try
            {
                return api.SendBinaryAsync(webSocketId, arrayBuffer, arrayBuffer.Size, disposeCts.Token)
                          .ReportAndRethrowException(exceptionsHandler)
                          .ToDisconnectedPromise(this);
            }
            catch (Exception e) { return Task.FromException(e).ToPromise(); }
        }

        [PublicAPI("Used by StreamingAssets/Js/Modules/webSocketApi.js")]
        public object SendAsync(int webSocketId, ITypedArray<byte> typedArray)
        {
            try
            {
                // Apparently typedArray.Length != typedArray.ArrayBuffer.Length as the latter is preallocated to the bigger size (e.g. 8192)
                return api.SendBinaryAsync(webSocketId, typedArray.ArrayBuffer, typedArray.Length, disposeCts.Token)
                          .ReportAndRethrowException(exceptionsHandler)
                          .ToDisconnectedPromise(this);
            }
            catch (Exception e) { return Task.FromException(e).ToPromise(); }
        }

        [PublicAPI("Used by StreamingAssets/Js/Modules/webSocketApi.js")]
        public object ReceiveAsync(int websocketId)
        {
            try
            {
                return api.ReceiveAsync(websocketId, disposeCts.Token)
                          .ReportAndRethrowException(exceptionsHandler)
                          .ToDisconnectedPromise(this);
            }
            catch (Exception e) { return Task.FromException(e).ToPromise(); }
        }

        [PublicAPI("Used by StreamingAssets/Js/Modules/webSocketApi.js")]
        public object CloseAsync(int websocketId)
        {
            try { return api.CloseAsync(websocketId, disposeCts.Token).ReportAndRethrowException(exceptionsHandler).ToDisconnectedPromise(this); }
            catch (Exception e) { return Task.FromException(e).ToPromise(); }
        }
    }
}
