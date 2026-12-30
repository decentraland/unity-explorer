using Arch.SystemGroups;
using CrdtEcsBridge.RestrictedActions;
using Cysharp.Threading.Tasks;
using DCL.CharacterCamera;
using DCL.Chat.ChatReactions.Networking;
using DCL.Chat.History;
using DCL.Chat.MessageBus;
using DCL.Diagnostics;
using DCL.McpServer.Core;
using DCL.McpServer.Tools;
using DCL.McpServer.Utils;
using DCL.Nametags;
using DCL.PluginSystem.Global;
using DCL.RealmNavigation;
using DCL.SyntheticInput;
using DCL.SyntheticInput.UiSimulation;
using ECS.SceneLifeCycle;
using ECS.SceneLifeCycle.CurrentScene;
using Global.AppArgs;
using SceneRunner.Debugging.Hub;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Utility;

namespace DCL.McpServer.Systems
{
    /// <summary>
    ///     Hosts the embedded MCP server so external coding agents can observe and drive the client.
    ///     Registered only when the mcp/mcp-port app arg is present (command line or deep link);
    ///     the server binds to 127.0.0.1 exclusively and validates browser Origins.
    /// </summary>
    public class McpServerPlugin : IDCLGlobalPluginWithoutSettings
    {
        private const int DEFAULT_PORT = 8123;
        private const int PORT_ATTEMPTS = 10;

        private const int MIN_PORT = 1024;
        private const int MAX_PORT = 65535;

        private readonly int port;

        private readonly ICoroutineRunner coroutineRunner;
        private readonly ILoadingStatus loadingStatus;

        private readonly IChatMessagesBus chatMessagesBus;
        private readonly IChatHistory chatHistory;
        private readonly ChatMessageReactionService messageReactionService;
        private readonly int reactionEmojiCount;
        private readonly ExposedCameraData exposedCameraData;
        private readonly NametagsData nametagsData;

        private readonly Arch.Core.World globalWorld;
        private readonly IGlobalWorldActions globalWorldActions;
        private readonly IWorldInfoHub worldInfoHub;

        private readonly IScenesCache scenesCache;
        private readonly ICurrentSceneInfo currentSceneInfo;
        private readonly ECSReloadScene reloadSceneController;
        private readonly bool localSceneDevelopment;

        private readonly SyntheticInputAgent syntheticInput;
        private readonly UiAutomationServices uiAutomation;

        private readonly SceneLogBuffer logBuffer;

        /// <summary>Tools other plugins contribute (the locomotion recorder's), registered after the server's own.</summary>
        private readonly IReadOnlyList<McpTool> additionalTools;

        private McpHttpServer? server;
        private CancellationTokenSource? serverCts;

        private ScreenCaptureService? captureService;

        public McpServerPlugin(
            IAppArgs appArgs,
            IGlobalWorldActions globalWorldActions,
            IChatMessagesBus chatMessagesBus,
            IChatHistory chatHistory,
            ChatMessageReactionService messageReactionService,
            int reactionEmojiCount,
            IScenesCache scenesCache,
            ICurrentSceneInfo currentSceneInfo,
            ILoadingStatus loadingStatus,
            IWorldInfoHub worldInfoHub,
            ECSReloadScene reloadSceneController,
            DiagnosticsContainer diagnosticsContainer,
            ExposedCameraData exposedCameraData,
            NametagsData nametagsData,
            SyntheticInputAgent syntheticInput,
            UiAutomationServices uiAutomation,
            ICoroutineRunner coroutineRunner,
            Arch.Core.World globalWorld,
            bool localSceneDevelopment,
            IReadOnlyList<McpTool> additionalTools)
        {
            port = appArgs.TryGetValue(AppArgsFlags.MCP_PORT, out string? portValue)
                   && int.TryParse(portValue, out int parsedPort)
                   && parsedPort is >= MIN_PORT and <= MAX_PORT
                ? parsedPort
                : DEFAULT_PORT;

            this.globalWorldActions = globalWorldActions;
            this.chatMessagesBus = chatMessagesBus;
            this.chatHistory = chatHistory;
            this.messageReactionService = messageReactionService;
            this.reactionEmojiCount = reactionEmojiCount;
            this.scenesCache = scenesCache;
            this.currentSceneInfo = currentSceneInfo;
            this.loadingStatus = loadingStatus;
            this.worldInfoHub = worldInfoHub;
            this.reloadSceneController = reloadSceneController;
            this.exposedCameraData = exposedCameraData;
            this.nametagsData = nametagsData;
            this.syntheticInput = syntheticInput;
            this.uiAutomation = uiAutomation;
            this.coroutineRunner = coroutineRunner;
            this.globalWorld = globalWorld;
            this.localSceneDevelopment = localSceneDevelopment;
            this.additionalTools = additionalTools;

            logBuffer = new SceneLogBuffer();
            diagnosticsContainer.AddReportSink(logBuffer);
        }

        public void Dispose()
        {
            // The server first: a capture still in flight must not read buffers freed below.
            serverCts.SafeCancelAndDispose();
            server?.Dispose();
            captureService?.Dispose();
        }

        public void InjectToWorld(ref ArchSystemsWorldBuilder<Arch.Core.World> builder, in GlobalPluginArguments arguments)
        {
            captureService = new ScreenCaptureService(coroutineRunner, globalWorld);

            var toolsRegistry = new McpToolsRegistry()
                          .Add(new ScreenshotTool(captureService, globalWorld, arguments.PlayerEntity, exposedCameraData))
                          .Add(new CaptureSequenceTool(captureService, globalWorld, arguments.PlayerEntity))
                          .Add(new GetPlayerStateTool(globalWorld, arguments.PlayerEntity, exposedCameraData, currentSceneInfo))
                          .Add(new GetSceneStateTool(scenesCache, currentSceneInfo, loadingStatus, localSceneDevelopment))
                          .Add(new GetSceneContentStatsTool(scenesCache))
                          .Add(new GetSceneContentBreakdownTool(scenesCache))
                          .Add(new GetPerformanceStatsTool(scenesCache))
                          .Add(new GetCrdtTrafficTool(scenesCache))
                          .Add(new GetSceneLogsTool(logBuffer))
                          .Add(new GetReticleTool(syntheticInput))
                          .Add(new GetAudioStateTool(scenesCache, globalWorld, arguments.PlayerEntity))
                          .Add(new GetVisibleEntitiesTool(scenesCache, globalWorld, arguments.PlayerEntity))
                          .Add(new TeleportTool(chatMessagesBus, scenesCache, loadingStatus))
                          .Add(new MoveToTool(globalWorldActions, globalWorld, arguments.PlayerEntity, exposedCameraData, syntheticInput))
                          .Add(new LookAtTool(syntheticInput, exposedCameraData))
                          .Add(new CameraLookTool(syntheticInput, exposedCameraData))
                          .Add(new SetCameraModeTool(globalWorld, exposedCameraData))
                          .Add(new SetCameraPoseTool(globalWorld, arguments.PlayerEntity, exposedCameraData))
                          .Add(new SetNametagsTool(nametagsData))
                          .Add(new WalkTool(syntheticInput, globalWorld, arguments.PlayerEntity))
                          .Add(new SendChatTool(chatMessagesBus, loadingStatus))
                          .Add(new GetChatHistoryTool(chatHistory))
                          .Add(new ReactToChatMessageTool(chatHistory, messageReactionService, reactionEmojiCount))
                          .Add(new ReloadSceneTool(reloadSceneController, scenesCache, globalWorld, arguments.PlayerEntity, arguments.SkyboxEntity, coroutineRunner))
                          .Add(new ListSceneEntitiesTool(scenesCache))
                          .Add(new GetEntityDetailsTool(worldInfoHub))
                          .Add(new TriggerEmoteTool(globalWorldActions))
                          .Add(new ClickEntityTool(syntheticInput))
                          .Add(new ClickAtTool(syntheticInput))
                          .Add(new HoverEntityTool(syntheticInput))
                          .Add(new PressInputTool(syntheticInput))
                          .Add(new SweepPointerTool(syntheticInput, exposedCameraData))
                          .Add(new UiListTool(uiAutomation))
                          .Add(new UiClickTool(uiAutomation))
                          .Add(new UiSetTextTool(uiAutomation))
                          .Add(new UiScrollTool(uiAutomation))
                          .Add(new UiDragTool(uiAutomation))
                          .Add(new UiHoverTool(uiAutomation));

            foreach (McpTool tool in additionalTools)
                toolsRegistry.Add(tool);

            toolsRegistry.Build();

            server = new McpHttpServer(toolsRegistry, port, PORT_ATTEMPTS);
            serverCts = serverCts.SafeRestart();

            bool started = server.TryStart();

            if (started)
                server.RunAsync(serverCts.Token).Forget();

            AnnounceStatusWhenLoadedAsync(started, server.EndpointUrl, serverCts.Token).Forget();
        }

        /// <summary>
        ///     Reports the server address (or the startup failure) once loading completes, so the message
        ///     reaches the scene debug console: its UI subscribes to log entries only after this plugin runs,
        ///     and a line logged at server start would be dropped.
        /// </summary>
        private async UniTaskVoid AnnounceStatusWhenLoadedAsync(bool started, string endpointUrl, CancellationToken ct)
        {
            try
            {
                await UniTask.WaitUntil(() => loadingStatus.CurrentStage.Value == LoadingStatus.LoadingStage.Completed, cancellationToken: ct);

                if (started)
                    ReportHub.Log(LogType.Log, ReportCategory.MCP, $"MCP server listening on {endpointUrl}");
                else
                    ReportHub.LogError(ReportCategory.MCP, $"MCP server failed to start on ports {port}-{Math.Min(port + PORT_ATTEMPTS - 1, MAX_PORT)} — agent connections unavailable (pass a different --mcp-port)");
            }
            catch (OperationCanceledException)
            {
                ReportHub.Log(LogType.Log, ReportCategory.MCP, "MCP server status announcement cancelled before loading completed");
            }
        }
    }
}
