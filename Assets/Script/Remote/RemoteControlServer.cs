using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using YARG.Core.Logging;

namespace YARG.Remote
{
    /// <summary>
    /// Thrown by request handlers when the request itself is at fault. The message is sent back to the caller.
    /// </summary>
    public class RemoteRequestException : Exception
    {
        public RemoteRequestException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// Lets local commands see and drive the game over HTTP, for automated testing. Only runs when the game is started
    /// with <c>-remote-control &lt;port&gt;</c>. See docs/remote-control.md for the requests.
    /// </summary>
    public static class RemoteControlServer
    {
        /// <summary>
        /// Handles one request on the main thread. Gets the JSON body, or the query string as an object for a GET, and
        /// returns an object to send back as JSON.
        /// </summary>
        private delegate UniTask<object> Handler(JObject args);

        private static readonly Dictionary<string, Handler> Handlers = new()
        {
            { "GET /state",       _ => Result(RemoteState.GetState()) },
            { "POST /screenshot", RemoteState.TakeScreenshot },

            { "POST /menu",       RemoteInput.PressMenuAction },
            { "POST /text",       args => Result(RemoteInput.EnterText(args)) },
            { "GET /notes",       args => Result(RemoteInput.GetNotes(args)) },
            { "POST /input",      args => Result(RemoteInput.QueueTimedInput(args)) },

            { "GET /songs",       args => Result(RemoteSession.FindSongs(args)) },
            { "POST /players",    args => Result(RemoteSession.SetPlayers(args)) },
            { "POST /song",       args => Result(RemoteSession.StartSong(args)) },
            { "POST /tour",       args => Result(RemoteTour.DoStep(args)) },
            { "POST /pause",      _ => Result(RemoteSession.SetPaused(true)) },
            { "POST /resume",     _ => Result(RemoteSession.SetPaused(false)) },
            { "POST /restart",    _ => Result(RemoteSession.Restart()) },
            { "POST /back",       _ => Result(RemoteSession.BackToMenu()) },
            { "POST /quit",       _ => Result(RemoteSession.QuitGame()) },
        };

        /// <summary>
        /// True when the game was started for remote control. Such a game keeps running at full speed in the background.
        /// </summary>
        public static bool IsEnabled => CommandLineArgs.RemoteControlPort != null;

        private static HttpListener _listener;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start()
        {
            if (CommandLineArgs.RemoteControlPort is not { } port)
            {
                return;
            }

            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");

            try
            {
                _listener.Start();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to start the remote control server");
                return;
            }

            RemoteState.Initialize();
            RemoteInput.Initialize();
            Application.quitting += _listener.Stop;

            new Thread(() => AcceptRequests(port)) { IsBackground = true, Name = "Remote control" }.Start();
            YargLogger.LogFormatInfo("Remote control is listening on 127.0.0.1:{0}", port);
        }

        private static void AcceptRequests(int port)
        {
            try
            {
                while (true)
                {
                    var context = _listener.GetContext();
                    Task.Run(() => Respond(context, port));
                }
            }
            catch (Exception e)
            {
                // Stopping the listener when the game closes also ends the wait for a request with an exception
                if (_listener.IsListening)
                {
                    YargLogger.LogException(e, "The remote control server stopped");
                }
            }
        }

        private static async Task Respond(HttpListenerContext context, int port)
        {
            try
            {
                var (status, result) = await Process(context.Request, port);
                byte[] body = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(result, Formatting.Indented));

                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentLength64 = body.Length;
                context.Response.OutputStream.Write(body, 0, body.Length);
                context.Response.Close();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to answer a remote control request");
                context.Response.Abort();
            }
        }

        private static async Task<(int status, object result)> Process(HttpListenerRequest request, int port)
        {
            if (!RemoteRequestGuard.IsAllowed(request.Headers["Host"], request.Headers["Origin"], port))
            {
                return (403, Error("Only local commands may use the remote control."));
            }

            string route = $"{request.HttpMethod} {request.Url.AbsolutePath}";
            if (!Handlers.TryGetValue(route, out var handler))
            {
                return (404, Error($"No such request: {route}. Known: {string.Join(", ", Handlers.Keys)}"));
            }

            try
            {
                return (200, await RunOnMainThread(handler, ReadArguments(request)));
            }
            catch (Exception e) when (e is RemoteRequestException or JsonException or FormatException or
                ArgumentException or InvalidCastException)
            {
                return (400, Error(e.Message));
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Remote control request failed");
                return (500, Error(e.ToString()));
            }
        }

        private static JObject ReadArguments(HttpListenerRequest request)
        {
            if (request.HttpMethod == "GET")
            {
                var query = new JObject();
                foreach (string key in request.QueryString)
                {
                    if (key != null)
                    {
                        query[key] = request.QueryString[key];
                    }
                }

                return query;
            }

            using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
            string body = reader.ReadToEnd();
            return string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
        }

        private static Task<object> RunOnMainThread(Handler handler, JObject args)
        {
            var completion = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            UnityMainThreadCallback.QueueEvent(async () =>
            {
                try
                {
                    completion.SetResult(await handler(args));
                }
                catch (Exception e)
                {
                    completion.SetException(e);
                }
            });

            return completion.Task;
        }

        private static UniTask<object> Result(object result) => UniTask.FromResult(result);

        private static object Error(string message) => new { error = message };
    }
}
