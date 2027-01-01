using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace DCL.WebRequests.Tests
{
    /// <summary>
    ///     A loopback server on a free port that answers every request with the given handler and remembers what it received.
    /// </summary>
    public class LocalHttpServer : IDisposable
    {
        public readonly struct Request
        {
            public readonly string Method;
            public readonly string Path;
            public readonly string Body;
            public readonly NameValueCollection Headers;

            public Request(string method, string path, string body, NameValueCollection headers)
            {
                Method = method;
                Path = path;
                Body = body;
                Headers = headers;
            }

            public override string ToString() =>
                $"{Method} {Path} {Body}".TrimEnd();
        }

        private readonly HttpListener listener = new ();
        private readonly List<Request> requests = new ();
        private readonly Action<Request, HttpListenerResponse> handler;

        public int Port { get; }

        public string Url { get; }

        /// <summary>
        ///     "METHOD /path body" of every received request
        /// </summary>
        public string[] Requests
        {
            get
            {
                lock (requests)
                {
                    var result = new string[requests.Count];
                    for (var i = 0; i < result.Length; i++) result[i] = requests[i].ToString();
                    return result;
                }
            }
        }

        public LocalHttpServer(Action<Request, HttpListenerResponse> handler)
        {
            this.handler = handler;

            Port = FreePort();
            Url = $"http://127.0.0.1:{Port}";
            listener.Prefixes.Add($"{Url}/");
            listener.Start();
            _ = ServeAsync();
        }

        public void Dispose() =>
            listener.Close();

        public static void Respond(HttpListenerResponse response, string body, string contentType = "text/plain")
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            response.ContentType = contentType;
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
        }

        public static void Redirect(HttpListenerResponse response, int code, string location)
        {
            response.StatusCode = code;
            response.AddHeader("Location", location);
            Respond(response, "redirect body");
        }

        private async Task ServeAsync()
        {
            while (true)
            {
                HttpListenerContext context;

                try { context = await listener.GetContextAsync().ConfigureAwait(false); }
                catch (Exception) { return; } // Closed

                try
                {
                    using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                    var request = new Request(context.Request.HttpMethod, context.Request.Url.PathAndQuery, await reader.ReadToEndAsync().ConfigureAwait(false), context.Request.Headers);

                    lock (requests) { requests.Add(request); }

                    handler(request, context.Response);
                }
                catch (Exception)
                {
                    // The client is free to close the connection before the response is written
                }
                finally
                {
                    try { context.Response.Close(); }
                    catch (Exception)
                    {
                        // Same as above
                    }
                }
            }
        }

        /// <summary>
        ///     Ports reserved by <see cref="SceneUrlPolicy.ReservePorts" /> stay reserved until the domain is reloaded, so they are skipped.
        /// </summary>
        private static int FreePort()
        {
            int port;

            do
            {
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
                probe.Stop();
            }
            while (!SceneUrlPolicy.AllowsWebRequest($"http://127.0.0.1:{port}", CommonArguments.SchemePolicy.HttpOrHttps));

            return port;
        }
    }
}
