using Arch.Core;
using CrdtEcsBridge.RestrictedActions;
using Cysharp.Threading.Tasks;
using DCL.ApplicationGuards;
using DCL.AssetsProvision;
using DCL.Audio;
using DCL.AvatarRendering.Emotes;
using DCL.BadgesAPIService;
using DCL.Browser;
using DCL.CharacterMotion.LocomotionRecorder;
using DCL.CharacterPreview;
using DCL.Chat.Commands;
using DCL.Chat.History;
using DCL.Chat.MessageBus;
using DCL.Clipboard;
using DCL.Infrastructure.CrdtEcsBridge.JsModulesImplementation.RestrictedActions;
using DCL.Communities;
using DCL.SpringBones;
using DCL.Communities.CommunitiesCard.Members;
using DCL.DebugUtilities;
using DCL.Donations;
using DCL.EventsApi;
using DCL.FeatureFlags;
using DCL.Friends;
using DCL.Friends.UserBlocking;
using DCL.InWorldCamera;
using DCL.InWorldCamera.CameraReelStorageService;
using DCL.Lobby;
using DCL.LOD.Systems;
using DCL.MarketplaceCredits;
using DCL.MarketplaceCredits.Purchase;
using DCL.MarketplaceCredits.Purchase.Cart;
using DCL.MarketplaceCredits.Purchase.Names;
using DCL.McpServer.Core;
using DCL.McpServer.Systems;
using DCL.Multiplayer.Connections.GateKeeper.Meta;
using DCL.Multiplayer.Connections.Messaging.Hubs;
using DCL.Multiplayer.Connections.Pulse;
using DCL.Multiplayer.Connections.RoomHubs;
using DCL.Multiplayer.Emotes;
using DCL.Multiplayer.Movement;
using DCL.Multiplayer.Profiles.BroadcastProfiles;
using DCL.Multiplayer.Profiles.Poses;
using DCL.NftInfoAPIService;
using DCL.Notifications;
using DCL.NotificationsBus;
using DCL.Optimization.AdaptivePerformance.Systems;
using DCL.PluginSystem;
using DCL.PluginSystem.Global;
using DCL.PluginSystem.SmartWearables;
using DCL.PluginSystem.World;
using DCL.Profiles;
using DCL.RealmNavigation;
using DCL.Rendering.GPUInstancing.Systems;
using DCL.RuntimeDeepLink;
using DCL.SDKComponents.AvatarLocomotion;
using DCL.SDKComponents.AvatarNametag;
using DCL.Settings.Settings;
using DCL.SkyBox;
using DCL.SyntheticInput;
using DCL.SyntheticInput.Systems;
using DCL.SyntheticInput.UiSimulation;
using DCL.UI;
using DCL.UI.ConfirmationDialog;
using DCL.UI.InputFieldFormatting;
using DCL.UI.SystemMenu;
using DCL.UserInAppInitializationFlow;
using DCL.Utilities;
using DCL.Utilities.Extensions;
using DCL.VoiceChat;
using DCL.Web3.Identities;
using ECS.Prioritization.Components;
using ECS.SceneLifeCycle;
using ECS.SceneLifeCycle.Realm;
using Global.AppArgs;
using Global.Dynamic.Landscapes;
using Global.Dynamic.RealmUrl;
using Global.Versioning;
using MVC;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics.CodeAnalysis;
using UnityEngine.Audio;
using Utility;

namespace Global.Dynamic
{
    public class DynamicWorldContainer : DCLWorldContainer<DynamicWorldSettings>
    {
        private readonly IProfileBroadcast profileBroadcast;
        private readonly SocialServicesContainer socialServicesContainer;
        private readonly MultiplayerContainer multiplayerContainer;
        private readonly BannedNotificationHandler bannedNotificationHandler;
        private readonly CommunitiesContainer communitiesContainer;
        private readonly VoiceChatContainer voiceChatContainer;
        private readonly CommsContainer commsContainer;
        private readonly ProfileContainer profileContainer;
        private readonly UIShellContainer uiShellContainer;
        private readonly ChatContainer chatContainer;
        private readonly UpscalingController upscalingController;
        private readonly LobbyStagePresetCatalog lobbyStagePresetCatalog;
        private readonly ShopCart shopCart;
        private readonly CreditsCartCheckoutService cartCheckoutService;
        private readonly NameClaimService nameClaimService;

        public IMVCManager MvcManager => uiShellContainer.MvcManager;

        public IGlobalRealmController RealmController { get; }

        public GlobalWorldFactory GlobalWorldFactory { get; }

        public IReadOnlyList<IDCLGlobalPlugin> GlobalPlugins { get; }

        /// <summary>
        ///     Scene-world plugins owned by this container because they depend on comms/multiplayer services.
        ///     Combined with <see cref="StaticContainer.ECSWorldPlugins" /> for initialization and scene-world creation.
        /// </summary>
        public IReadOnlyList<IDCLWorldPlugin> WorldPlugins { get; }

        public IProfileRepository ProfileRepository { get; }

        public IUserInAppInitializationFlow UserInAppInAppInitializationFlow { get; }

        public IMessagePipesHub MessagePipesHub => commsContainer.MessagePipesHub;

        public IRemoteMetadata RemoteMetadata => commsContainer.RemoteMetadata;

        public IRoomHub RoomHub => commsContainer.RoomHub;

        public ISystemClipboard SystemClipboard => uiShellContainer.Clipboard;

        public SceneItemPurchaseFlow ItemPurchaseFlow { get; }

        private DynamicWorldContainer(
            UIShellContainer uiShellContainer,
            IGlobalRealmController realmController,
            GlobalWorldFactory globalWorldFactory,
            IReadOnlyList<IDCLGlobalPlugin> globalPlugins,
            IReadOnlyList<IDCLWorldPlugin> worldPlugins,
            IProfileRepository profileRepository,
            IUserInAppInitializationFlow userInAppInAppInitializationFlow,
            ChatContainer chatContainer,
            CommsContainer commsContainer,
            IProfileBroadcast profileBroadcast,
            SocialServicesContainer socialServicesContainer,
            ProfileContainer profileContainer,
            BannedNotificationHandler bannedNotificationHandler,
            MultiplayerContainer multiplayerContainer,
            CommunitiesContainer communitiesContainer,
            VoiceChatContainer voiceChatContainer,
            UpscalingController upscalingController,
            LobbyStagePresetCatalog lobbyStagePresetCatalog,
            SceneItemPurchaseFlow itemPurchaseFlow,
            ShopCart shopCart,
            CreditsCartCheckoutService cartCheckoutService,
            NameClaimService nameClaimService)
        {
            this.uiShellContainer = uiShellContainer;
            RealmController = realmController;
            GlobalWorldFactory = globalWorldFactory;
            GlobalPlugins = globalPlugins;
            WorldPlugins = worldPlugins;
            ProfileRepository = profileRepository;
            UserInAppInAppInitializationFlow = userInAppInAppInitializationFlow;
            this.commsContainer = commsContainer;
            this.chatContainer = chatContainer;
            this.profileBroadcast = profileBroadcast;
            this.socialServicesContainer = socialServicesContainer;
            this.profileContainer = profileContainer;
            this.bannedNotificationHandler = bannedNotificationHandler;
            this.multiplayerContainer = multiplayerContainer;
            this.communitiesContainer = communitiesContainer;
            this.voiceChatContainer = voiceChatContainer;
            this.upscalingController = upscalingController;
            this.lobbyStagePresetCatalog = lobbyStagePresetCatalog;
            ItemPurchaseFlow = itemPurchaseFlow;
            this.shopCart = shopCart;
            this.cartCheckoutService = cartCheckoutService;
            this.nameClaimService = nameClaimService;
        }

        public override void Dispose()
        {
            // Reverse creation order
            cartCheckoutService.Dispose();
            shopCart.Dispose();
            nameClaimService.Dispose();
            ItemPurchaseFlow.Dispose();
            lobbyStagePresetCatalog.Dispose();
            upscalingController.Dispose();
            voiceChatContainer.Dispose(); // disposes JoinedCommunitiesVoiceLiveTracker, which unsubscribes from CommunityDataService
            socialServicesContainer.Dispose();
            bannedNotificationHandler.Dispose();
            chatContainer.Dispose();
            communitiesContainer.Dispose(); // disposes CommunityDataService
            profileBroadcast.Dispose();
            multiplayerContainer.Dispose();
            commsContainer.Dispose();
            profileContainer.Dispose();
        }

        [SuppressMessage("ReSharper", "MethodHasAsyncOverloadWithCancellation")]
        public static async UniTask<(DynamicWorldContainer? container, bool success)> CreateAsync(
            BootstrapContainer bootstrapContainer,
            DynamicWorldDependencies dynamicWorldDependencies,
            DynamicWorldParams dynamicWorldParams,
            AudioClipConfig backgroundMusic,
            World globalWorld,
            Entity playerEntity,
            IAppArgs appArgs,
            ICoroutineRunner coroutineRunner,
            DCLVersion dclVersion,
            RealmUrls realmUrls,
            CancellationToken ct)
        {
            DynamicSettings dynamicSettings = dynamicWorldDependencies.DynamicSettings;
            StaticContainer staticContainer = dynamicWorldDependencies.StaticContainer;
            IWeb3IdentityCache identityCache = dynamicWorldDependencies.Web3IdentityCache;
            IAssetsProvisioner assetsProvisioner = dynamicWorldDependencies.AssetsProvisioner;
            IDebugContainerBuilder debugBuilder = dynamicWorldDependencies.DebugContainerBuilder;
            var placesAndEventsContainer = PlacesAndEventsContainer.Create(staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource);

            var wearableContainer = WearableContainer.Create(staticContainer, bootstrapContainer, identityCache, globalWorld, appArgs, dynamicWorldParams.EnableAnalytics);

            NotificationsBusController.Initialize(new NotificationsBusController());

            DefaultTexturesContainer defaultTexturesContainer = null!;
            LODContainer lodContainer = null!;
            MultiplayerContainer multiplayerContainer = null!;

            UIShellContainer uiShellContainer = await UIShellContainer
                                                     .CreateAsync(dynamicWorldDependencies.SettingsContainer, assetsProvisioner, bootstrapContainer, dynamicWorldParams.EnableAnalytics, ct)
                                                     .ThrowOnFail();

            staticContainer.QualityContainer.AddDebugViews(debugBuilder);

            var realmSamplingData = new RealmSamplingData();

            ExposedGlobalDataContainer exposedGlobalDataContainer = staticContainer.ExposedGlobalDataContainer;

            var nftInfoApiClient = new OpenSeaAPIClient(staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource);
            var characterPreviewFactory = new CharacterPreviewFactory(staticContainer.ComponentsContainer.ComponentPoolsRegistry, appArgs);
            UnityAppWebBrowser webBrowser = bootstrapContainer.WebBrowser;

            IEmoteStorage emotesCache = staticContainer.EmoteStorage;

            IProfileRepository profilesRepository = staticContainer.ProfilesContainer.Repository;
            IProfileCache profileCache = staticContainer.ProfilesContainer.Cache;

            var profileContainer = ProfileContainer.Create(staticContainer, bootstrapContainer, identityCache, globalWorld, playerEntity, wearableContainer);

            //TODO should be unified with LaunchMode
            bool localSceneDevelopment = !string.IsNullOrEmpty(dynamicWorldParams.LocalSceneDevelopmentRealm);

            var realmContainer = RealmContainer.Create(
                staticContainer,
                dynamicWorldParams.StaticLoadPositions,
                debugBuilder,
                uiShellContainer.MvcManager,
                localSceneDevelopment,
                bootstrapContainer.DecentralandUrlsSource,
                appArgs,
                bootstrapContainer.Environment,
                globalWorld,
                playerEntity);

            TerrainMode terrainMode = staticContainer.TerrainMode;
            var terrainContainer = new TerrainContainer(staticContainer, realmContainer, terrainMode);

            // One fetch of the dev server’s entity id, shared by both transports: the gatekeeper scene room
            // keys its room on it and Pulse derives its realm from it, so two instances would double the start-up requests.
            var localSceneEntityIdSource = new LocalSceneEntityIdSource(staticContainer.WebRequestsContainer.WebRequestController, dynamicWorldParams.LocalSceneDevelopmentRealm);

            var commsContainer = CommsContainer.Create(
                staticContainer,
                bootstrapContainer,
                identityCache,
                globalWorld,
                appArgs,
                dynamicWorldParams.IsolateScenesCommunication,
                dynamicWorldParams.EnableAnalytics,
                localSceneDevelopment,
                localSceneEntityIdSource);

            // Pulse partitions visibility by exact realm string. Local scene development has no realm of its own,
            // so each dev process derives one from the entity id its dev server serves, keeping concurrent previews apart.
            var pulseRealm = new PulseRealm(staticContainer.RealmData,
                localSceneDevelopment ? localSceneEntityIdSource : null);

            IFriendsEventBus friendsEventBus = new DefaultFriendsEventBus();

            IUserBlockingCache userBlockingCache = FeaturesRegistry.Instance.IsEnabled(FeatureId.FriendsUserBlocking)
                ? new UserBlockingCache(friendsEventBus)
                : new NullUserBlockingCache();

            async UniTask InitializeContainersAsync(IPluginSettingsContainer settingsContainer, CancellationToken cancellationToken)
            {
                // Init other containers
                defaultTexturesContainer =
                    await DefaultTexturesContainer
                         .CreateAsync(
                              settingsContainer,
                              assetsProvisioner,
                              appArgs,
                              cancellationToken
                          )
                         .ThrowOnFail();

                lodContainer =
                    await LODContainer
                         .CreateAsync(
                              assetsProvisioner,
                              staticContainer,
                              settingsContainer,
                              staticContainer.RealmData,
                              defaultTexturesContainer.TextureArrayContainerFactory,
                              debugBuilder,
                              dynamicWorldParams.EnableLOD,
                              staticContainer.GPUInstancingService,
                              bootstrapContainer.DecentralandUrlsSource,
                              cancellationToken
                          )
                         .ThrowOnFail();

                multiplayerContainer = await MultiplayerContainer.CreateAsync(
                    settingsContainer,
                    pulseRealm,
                    identityCache,
                    commsContainer.MovementInbox,
                    staticContainer.QualityContainer.LandscapeData,
                    bootstrapContainer.DecentralandUrlsSource,
                    commsContainer.RoomHub,
                    commsContainer.MessagePipesHub,
                    dynamicSettings.MultiplayerDebugSettings,
                    userBlockingCache,
                    profileContainer.SelfProfile,
                    cancellationToken);
            }

            try { await InitializeContainersAsync(dynamicWorldDependencies.SettingsContainer, ct); }
            catch (Exception) { return (null, false); }

            CommunitiesContainer communitiesContainer = CommunitiesContainer.Create(staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource, identityCache, staticContainer.ProfilesContainer.Repository, appArgs, ct);

            var realmNavigatorContainer = RealmNavigationContainer.Create
                (staticContainer, bootstrapContainer, lodContainer, realmContainer, commsContainer.RemoteEntities, globalWorld, commsContainer.RoomHub, terrainContainer.Landscape, exposedGlobalDataContainer, realmContainer.LoadingScreen, placesAndEventsContainer.PlacesAPIService, identityCache, communitiesContainer.DataProvider, uiShellContainer.MvcManager, dynamicWorldParams.StartParcel);

            IRealmNavigator realmNavigator = realmNavigatorContainer.RealmNavigator;

            dynamicWorldDependencies.WorldInfoTool.Initialize(realmNavigatorContainer.WorldInfoHub);

            var chatReactionsConfig = dynamicWorldDependencies.SettingsContainer.GetSettings<ChatPluginSettings>().ReactionsConfig;

            var chatContainer = ChatContainer.Create(
                staticContainer,
                bootstrapContainer,
                uiShellContainer,
                commsContainer,
                profileContainer,
                identityCache,
                userBlockingCache,
                chatReactionsConfig,
                realmNavigatorContainer.WorldInfoHub,
                realmContainer.ReloadSceneController,
                realmContainer.TeleportController,
                realmNavigator,
                dynamicWorldParams.StartParcel,
                debugBuilder,
                dclVersion,
                appArgs,
                globalWorld,
                playerEntity,
                localSceneDevelopment,
                dynamicWorldParams.EnableAnalytics);

            // Deferred: CommunityDataService needs chat history (only available now) but is owned by CommunitiesContainer.
            CommunityDataService communitiesDataService = communitiesContainer.CreateDataService(chatContainer.ChatHistory, uiShellContainer.MvcManager, identityCache);

            bool includeCameraReel = FeaturesRegistry.Instance.IsEnabled(FeatureId.CameraReel);
            bool includeFriends = FeaturesRegistry.Instance.IsEnabled(FeatureId.Friends);
            bool includeMarketplaceCredits = FeaturesRegistry.Instance.IsEnabled(FeatureId.MarketplaceCredits);
            bool includeBannedUsersFromScene = FeaturesRegistry.Instance.IsEnabled(FeatureId.BannedUsersFromScene);
            bool includeBugReport = FeaturesRegistry.Instance.IsEnabled(FeatureId.BugReport);

            var shopOpener = new ShopOpener(uiShellContainer.MvcManager, webBrowser, FeaturesRegistry.Instance.IsEnabled(FeatureId.InGameShop));

            var moderationDataProvider = new ModerationDataProvider(staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource);

            var bannedNotificationHandler = new BannedNotificationHandler(
                staticContainer.WebRequestsContainer.WebRequestController,
                bootstrapContainer.DecentralandUrlsSource,
                bootstrapContainer.IdentityCache!,
                moderationDataProvider,
                uiShellContainer.MvcManager,
                bootstrapContainer.WebBrowser);

            var initializationFlowContainer = InitializationFlowContainer.Create(staticContainer,
                bootstrapContainer,
                realmContainer,
                realmNavigatorContainer,
                terrainContainer,
                realmContainer.LoadingScreen,
                commsContainer.LivekitHealthCheck,
                uiShellContainer.MvcManager,
                profileContainer.SelfProfile,
                dynamicWorldParams,
                appArgs,
                backgroundMusic,
                commsContainer.RoomHub,
                localSceneDevelopment,
                staticContainer.CharacterContainer,
                moderationDataProvider,
                multiplayerContainer.PulseMultiplayerService,
                multiplayerContainer.ProfilePropagation,
                multiplayerContainer.PulseActivation,
                multiplayerContainer.PulseRealm,
                realmNavigatorContainer.WorldPermissionsService,
                chatContainer.ChatHistory);

            MapRendererContainer mapRendererContainer =
                await MapRendererContainer
                   .CreateAsync(
                        dynamicWorldDependencies.SettingsContainer,
                        staticContainer,
                        bootstrapContainer.DecentralandUrlsSource,
                        assetsProvisioner,
                        placesAndEventsContainer.PlacesAPIService,
                        placesAndEventsContainer.EventsApiService,
                        placesAndEventsContainer.MapPathEventBus,
                        staticContainer.MapPinsEventBus,
                        realmNavigator,
                        staticContainer.RealmData,
                        placesAndEventsContainer.NavmapBus,
                        placesAndEventsContainer.OnlineUsersProvider,
                        identityCache,
                        placesAndEventsContainer.HomePlaceEventBus,
                        chatContainer.ChatEventBus,
                        ct
                    );

            var socialServiceContainer = new SocialServicesContainer(
                bootstrapContainer.DecentralandUrlsSource,
                identityCache,
                appArgs,
                staticContainer.ScenesCache,
                staticContainer.EthereumApi,
                staticContainer.WebRequestsContainer.WebRequestController,
                staticContainer.RealmData,
                placesAndEventsContainer.PlacesAPIService,
                bootstrapContainer.EthereumNetwork,
                bootstrapContainer.Analytics.Controller,
                localSceneDevelopment,
                dynamicWorldParams.EnableAnalytics);

            IDonationsService donationsService = socialServiceContainer.DonationsService;

            var voiceChatContainer = new VoiceChatContainer(
                socialServiceContainer.socialServicesRPC,
                socialServiceContainer.EventBus,
                commsContainer.RoomHub,
                identityCache,
                staticContainer.WebRequestsContainer.WebRequestController,
                staticContainer.ScenesCache,
                realmNavigator,
                staticContainer.RealmData,
                bootstrapContainer.DecentralandUrlsSource,
                chatContainer.ChatEventBus,
                chatContainer.CurrentChannelService,
                communitiesDataService
            );

            IEmotesMessageBus multiplayerEmotesMessageBus = multiplayerContainer.EmotesMessageBus;

            // Scene-world plugins that depend on services which exist only in this container.
            // They join StaticContainer.ECSWorldPlugins for initialization and scene-world injection.
            var worldPlugins = new List<IDCLWorldPlugin>
            {
                new DCL.PluginSystem.World.MultiplayerPlugin(globalWorld, playerEntity, staticContainer.CharacterDataPropagationUtility, wearableContainer.WearableCatalog, wearableContainer.WearablesProvider),
                new AvatarAttachPlugin(globalWorld, staticContainer.MainPlayerAvatarBaseProxy, staticContainer.ComponentsContainer.ComponentPoolsRegistry, commsContainer.EntityParticipantTable, staticContainer.CharacterContainer.Transform),
                new SceneMaskedEmotePlugin(globalWorld, playerEntity, staticContainer.MainPlayerAvatarBaseProxy, staticContainer.EmotesContainer.EmotePlayer, staticContainer.EmoteStorage, multiplayerEmotesMessageBus),
                new SceneWearablesPlugin(wearableContainer.WearableCatalog, globalWorld, localSceneDevelopment, bootstrapContainer.UseLocalAssetBundles),
                new RealmInfoPlugin(staticContainer.RealmData, commsContainer.RoomHub),
                new AvatarNametagWorldPlugin(globalWorld),
            };

            var characterPreviewEventBus = new CharacterPreviewEventBus();
            var upscaleController = new UpscalingController(characterPreviewEventBus);
            AudioMixer generalAudioMixer = (await assetsProvisioner.ProvideMainAssetAsync(dynamicSettings.GeneralAudioMixer, ct)).Value;
            var audioMixerVolumesController = new AudioMixerVolumesController(generalAudioMixer);

            var inWorldCameraToggle = new InWorldCameraToggle(globalWorld);

            var badgesApiClient = new BadgesAPIClient(staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource);
            MarketplaceCreditsAPIClient marketplaceCreditsApiClient = new MarketplaceCreditsAPIClient(staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource);

            var marketplaceShopApiClient = new MarketplaceShopAPIClient(staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource);
            var itemPurchaseFlow = new SceneItemPurchaseFlow(uiShellContainer.MvcManager, marketplaceShopApiClient, staticContainer.ImageControllerProvider, bootstrapContainer.DecentralandUrlsSource);
            var creditsChainConfig = new CreditsChainConfig(bootstrapContainer.EthereumNetwork);

            CreditsFeatureAccess.Initialize(new CreditsFeatureAccess(identityCache, ct));

            var creditsMetaTxRelayer = new MetaTxRelayer(dynamicWorldDependencies.CompositeWeb3Provider, staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource, creditsChainConfig);
            var creditsSettlementPoller = new PolygonSettlementPoller(dynamicWorldDependencies.CompositeWeb3Provider, creditsChainConfig);
            var useCreditsExecutor = new UseCreditsExecutor(marketplaceCreditsApiClient, creditsMetaTxRelayer, creditsSettlementPoller, creditsChainConfig);
            var manaUsdRateReader = new ManaUsdRateReader(dynamicWorldDependencies.CompositeWeb3Provider, creditsChainConfig);
            var manaTokenReader = new ManaTokenReader(dynamicWorldDependencies.CompositeWeb3Provider, creditsChainConfig);
            var manaRail = new ManaRail(manaTokenReader, creditsMetaTxRelayer, creditsSettlementPoller, creditsChainConfig);
            var paymentOptionsProvider = new PaymentOptionsProvider(marketplaceCreditsApiClient, manaTokenReader, manaUsdRateReader, creditsChainConfig,
                FeaturesRegistry.Instance.IsEnabled(FeatureId.ManaPayments));
            var relayedPurchaseGate = new RelayedPurchaseGate();
            bool isCreditsPurchaseEnabled = FeaturesRegistry.Instance.IsEnabled(FeatureId.CreditsWearablePurchase) && FeaturesRegistry.Instance.IsEnabled(FeatureId.UserCredits);

            ICreditsPurchaseService creditsPurchaseService = new CreditsPurchaseService(
                marketplaceShopApiClient,
                marketplaceCreditsApiClient,
                useCreditsExecutor,
                manaRail,
                paymentOptionsProvider,
                relayedPurchaseGate,
                manaUsdRateReader,
                creditsChainConfig,
                identityCache,
                CreditsFeatureAccess.Instance,
                isCreditsPurchaseEnabled);

            var nameClaimService = new NameClaimService(
                marketplaceCreditsApiClient,
                dynamicWorldDependencies.CompositeWeb3Provider,
                useCreditsExecutor,
                manaRail,
                paymentOptionsProvider,
                relayedPurchaseGate,
                manaUsdRateReader,
                new AcrossBridgeStatusPoller(staticContainer.WebRequestsContainer.WebRequestController, creditsChainConfig),
                creditsChainConfig,
                identityCache,
                CreditsFeatureAccess.Instance,
                isCreditsPurchaseEnabled);

            var shopCart = new ShopCart(identityCache);

            var cartCheckoutService = new CreditsCartCheckoutService(
                shopCart,
                creditsPurchaseService,
                marketplaceShopApiClient,
                marketplaceCreditsApiClient,
                useCreditsExecutor,
                manaRail,
                paymentOptionsProvider,
                relayedPurchaseGate,
                manaUsdRateReader,
                creditsChainConfig,
                identityCache,
                CreditsFeatureAccess.Instance,
                isCreditsPurchaseEnabled);
            var cameraReelContainer = CameraReelContainer.Create(staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource, identityCache.Identity?.Address);

            var userCalendar = new GoogleUserCalendar(webBrowser);
            ITextFormatter hyperlinkTextFormatter = new HyperlinkTextFormatter(profileCache, profileContainer.SelfProfile);

            NotificationsRequestController notificationsRequestController = new (staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource, identityCache);

            FriendsServicesContainer? friendsServices = includeFriends
                ? new FriendsServicesContainer(
                    profileContainer.SelfProfile,
                    socialServiceContainer.socialServicesRPC,
                    friendsEventBus,
                    dynamicWorldParams.EnableAnalytics,
                    bootstrapContainer.Analytics.Controller)
                : null;

            GenericUserProfileContextMenuSettings genericUserProfileContextMenuSettingsSo = (await assetsProvisioner.ProvideMainAssetAsync(dynamicSettings.GenericUserProfileContextMenuSettings, ct)).Value;
            CommunityVoiceChatContextMenuConfiguration communityVoiceChatContextMenuSettingsSo = (await assetsProvisioner.ProvideMainAssetAsync(dynamicSettings.CommunityVoiceChatContextMenuSettings, ct)).Value;

            // Deep link listening stays alive in every mode so browser sign-in can complete; local scene
            // development only opts out of navigation routing (teleports would break the scene under test).
            var deepLinkHandleImplementation = new DeepLinkHandle(chatContainer.ChatTeleporter, ct, communitiesDataService, uiShellContainer.MvcManager, staticContainer.LoadingStatus, bootstrapContainer.DeeplinkSigninIdentityId,
                bootstrapContainer.DeeplinkLoginAwaitingSigninRequestId, routeNavigationDeepLinks: !appArgs.HasFlag(AppArgsFlags.LOCAL_SCENE));

            deepLinkHandleImplementation.StartListenForDeepLinksAsync(ct).Forget();

            IMVCManagerMenusAccessFacade menusAccessFacade = new MVCManagerMenusAccessFacade(
                uiShellContainer.MvcManager,
                profileCache,
                friendsServices?.FriendsService,
                chatContainer.ChatEventBus,
                genericUserProfileContextMenuSettingsSo,
                bootstrapContainer.Analytics.Controller,
                placesAndEventsContainer.OnlineUsersProvider,
                realmNavigator,
                friendsServices?.ConnectivityStatusTracker,
                profilesRepository,
                communityVoiceChatContextMenuSettingsSo,
                voiceChatContainer.VoiceChatOrchestrator,
                communitiesContainer.IncludeCommunities,
                communitiesContainer.DataProvider,
                bootstrapContainer.WebBrowser,
                bootstrapContainer.DecentralandUrlsSource,
                profileContainer.SelfProfile,
                identityCache,
                voiceChatContainer.NearbyMuteService);

            ViewDependencies.Initialize(new ViewDependencies(
                uiShellContainer.EventSystem,
                menusAccessFacade,
                uiShellContainer.ClipboardManager,
                uiShellContainer.Cursor,
                new ContextMenuOpener(uiShellContainer.MvcManager),
                identityCache,
                new ConfirmationDialogOpener(uiShellContainer.MvcManager)));

            var realmNftNamesProvider = new RealmNftNamesProvider(staticContainer.WebRequestsContainer.WebRequestController,
                bootstrapContainer.DecentralandUrlsSource);

            var bannedSceneController = new ECSBannedScene(staticContainer.ScenesCache, globalWorld, playerEntity);

            var springBoneSimulationSettings = new SpringBoneSimulationSettings();

            var userLogout = new UserLogout(identityCache, dynamicWorldDependencies.CompositeWeb3Provider, profileCache, initializationFlowContainer.InitializationFlow, globalWorld, playerEntity);

            // Read here because Settings needs the names and backdrops even in a session without the lobby plugin
            FeatureFlagsConfiguration.Instance.TryGetJsonPayload(FeatureFlagsStrings.LOBBY_BACKGROUNDS, FeatureFlagsStrings.CONFIG_VARIANT, out LobbyStagePresetAvailability.Config? stagePresetsConfig);

            LobbyPlugin.LobbyPluginSettings.StagePresetEntry[] stagePresets = LobbyStagePresetAvailability.Resolve(
                dynamicWorldDependencies.SettingsContainer.GetSettings<LobbyPlugin.LobbyPluginSettings>().StagePresets, stagePresetsConfig);

            var stagePresetNames = new string[stagePresets.Length];

            for (var i = 0; i < stagePresets.Length; i++)
                stagePresetNames[i] = stagePresets[i].Name;

            var lobbyStagePresetSetting = new LobbyStagePresetSetting(stagePresetNames);

            var lobbyStagePresetCatalog = new LobbyStagePresetCatalog(stagePresets, lobbyStagePresetSetting, assetsProvisioner);
            lobbyStagePresetCatalog.Start();

            var globalPlugins = new List<IDCLGlobalPlugin>
            {
                new ResourceUnloadingPlugin(staticContainer.SingletonSharedDependencies.MemoryBudget, staticContainer.CacheCleaner, staticContainer.SceneLoadingLimit),
                new AdaptivePerformancePlugin(staticContainer.Profiler, staticContainer.LoadingStatus),
                new LightSourceDebugPlugin(staticContainer.DebugContainerBuilder, globalWorld),
                commsContainer.CreateMultiplayerPlugin(staticContainer, assetsProvisioner, debugBuilder, multiplayerContainer),
                staticContainer.ProfilesContainer.CreatePlugin(),
                new WorldInfoPlugin(realmNavigatorContainer.WorldInfoHub, debugBuilder, chatContainer.ChatHistory),
                new CharacterMotionPlugin(staticContainer.RealmData, staticContainer.CharacterContainer.CharacterObject, debugBuilder, staticContainer.ComponentsContainer.ComponentPoolsRegistry,
                    staticContainer.SceneReadinessReportQueue, terrainContainer.Landscape, staticContainer.ScenesCache, assetsProvisioner, identityCache, friendsServices?.FriendsCache, multiplayerContainer.MovementMessageBus),
                uiShellContainer.CreateInputPlugin(assetsProvisioner, wearableContainer.EmoteWheelShortcutHandler, staticContainer.CurrentSceneUiOnly),
                new GlobalInteractionPlugin(assetsProvisioner, staticContainer.EntityCollidersGlobalCache, exposedGlobalDataContainer.GlobalInputEvents, uiShellContainer.EventSystem, staticContainer.ScenesCache, uiShellContainer.MvcManager, menusAccessFacade, exposedGlobalDataContainer.ExposedCameraData.CameraEntityProxy),
                new CharacterCameraPlugin(assetsProvisioner, realmSamplingData, exposedGlobalDataContainer.ExposedCameraData, debugBuilder, dynamicWorldDependencies.CommandLineArgs),
                wearableContainer.CreateWearablePlugin(staticContainer, bootstrapContainer),
                wearableContainer.CreateEmotePlugin(staticContainer, bootstrapContainer, assetsProvisioner, uiShellContainer, profileContainer, commsContainer,
                    multiplayerEmotesMessageBus, globalWorld, playerEntity),
                new ProfilingPlugin(staticContainer.Profiler, staticContainer.RealmData,
                    staticContainer.SingletonSharedDependencies.MemoryBudget, debugBuilder,
                    staticContainer.ScenesCache, dclVersion, dynamicSettings.AdaptivePhysicsSettings,
                    staticContainer.SceneLoadingLimit, appArgs, staticContainer.LoadingStatus,
                    bootstrapContainer.Analytics.Controller),
#if UNITY_EDITOR
                new RenderingSystemPlugin(debugBuilder),
#endif
                new AvatarPlugin(
                    staticContainer.ComponentsContainer.ComponentPoolsRegistry,
                    assetsProvisioner,
                    staticContainer.SingletonSharedDependencies.FrameTimeBudget,
                    staticContainer.SingletonSharedDependencies.MemoryBudget,
                    staticContainer.QualityContainer.RendererFeaturesCache,
                    staticContainer.RealmData,
                    staticContainer.MainPlayerAvatarBaseProxy,
                    debugBuilder,
                    staticContainer.CacheCleaner,
                    dynamicSettings.NametagsData,
                    defaultTexturesContainer.TextureArrayContainerFactory,
                    wearableContainer.WearableCatalog,
                    userBlockingCache,
                    includeBannedUsersFromScene),
                uiShellContainer.CreateMainUIPlugin(includeFriends),
                profileContainer.CreateProfilePlugin(staticContainer),
                mapRendererContainer.CreatePlugin(),
                new SidebarPlugin(
                    assetsProvisioner,
                    uiShellContainer.MvcManager,
                    uiShellContainer.MainUIView,
                    notificationsRequestController,
                    identityCache,
                    profilesRepository,
                    staticContainer.WebRequestsContainer.WebRequestController,
                    webBrowser,
                    userLogout,
                    profileContainer.ProfileRepositoryWrapper,
                    profileContainer.ProfileChangesBus,
                    profileContainer.SelfProfile,
                    bootstrapContainer.DecentralandUrlsSource,
                    uiShellContainer.PassportBridge,
                    chatContainer.ChatEventBus,
                    staticContainer.SmartWearableCache,
                    uiShellContainer.SupportRequestService,
                    placesAndEventsContainer.EventsApiService,
                    voiceChatContainer.JoinedCommunitiesVoiceLiveTracker,
                    marketplaceCreditsApiClient,
                    inWorldCameraToggle,
                    generalAudioMixer,
                    bootstrapContainer.VolumeBus,
                    uiShellContainer.Clipboard),
                uiShellContainer.CreateErrorPopupPlugin(assetsProvisioner),
                new PrivateWorldsPlugin(
                    uiShellContainer.MvcManager,
                    assetsProvisioner,
                    commsContainer.RoomHub,
                    realmNavigatorContainer.WorldPermissionsService,
                    staticContainer.InputBlock,
                    staticContainer.RealmData,
                    realmNavigator,
                    chatContainer.ChatHistory,
                    chatContainer.ChatEventBus),
                new MinimapPlugin(
                    uiShellContainer.MainUIView.MinimapView.EnsureNotNull(),
                    mapRendererContainer.MapRenderer,
                    uiShellContainer.MvcManager,
                    placesAndEventsContainer.PlacesAPIService,
                    staticContainer.RealmData,
                    realmNavigator,
                    staticContainer.ScenesCache,
                    placesAndEventsContainer.MapPathEventBus,
                    staticContainer.SceneRestrictionBusController,
                    dynamicWorldParams.StartParcel.Peek(),
                    uiShellContainer.Clipboard,
                    bootstrapContainer.DecentralandUrlsSource,
                    chatContainer.ChatMessagesBus,
                    chatContainer.ReloadSceneChatCommand,
                    commsContainer.RoomHub,
                    staticContainer.LoadingStatus,
                    includeBannedUsersFromScene,
                    placesAndEventsContainer.HomePlaceEventBus,
                    donationsService,
                    chatContainer.ChatEventBus),
                chatContainer.CreatePlugin(staticContainer, bootstrapContainer, assetsProvisioner, uiShellContainer, commsContainer, profileContainer, communitiesContainer,
                    voiceChatContainer, socialServiceContainer, menusAccessFacade, dynamicSettings.NametagsData, hyperlinkTextFormatter, identityCache, userBlockingCache,
                    friendsEventBus, friendsServices?.FriendsService, communitiesDataService, globalWorld, playerEntity),
                new ExplorePanelPlugin(
                    chatContainer.ChatEventBus,
                    assetsProvisioner,
                    uiShellContainer.MvcManager,
                    mapRendererContainer,
                    placesAndEventsContainer.PlacesAPIService,
                    staticContainer.WebRequestsContainer.WebRequestController,
                    identityCache,
                    cameraReelContainer.StorageService,
                    uiShellContainer.Clipboard,
                    bootstrapContainer.DecentralandUrlsSource,
                    wearableContainer.WearableCatalog,
                    characterPreviewFactory,
                    profilesRepository,
                    userLogout,
                    profileContainer.SelfProfile,
                    profileContainer.EquippedWearables,
                    profileContainer.EquippedEmotes,
                    webBrowser,
                    shopOpener,
                    emotesCache,
                    staticContainer.RealmData,
                    characterPreviewEventBus,
                    placesAndEventsContainer.MapPathEventBus,
                    wearableContainer.BackpackEventBus,
                    wearableContainer.ThirdPartyNftProviderSource,
                    wearableContainer.WearablesProvider,
                    uiShellContainer.Cursor,
                    staticContainer.InputBlock,
                    wearableContainer.EmoteProvider,
                    globalWorld,
                    playerEntity,
                    chatContainer.ChatTeleporter,
                    staticContainer.MemoryCap,
                    bootstrapContainer.VolumeBus,
                    placesAndEventsContainer.EventsApiService,
                    userCalendar,
                    uiShellContainer.Clipboard,
                    placesAndEventsContainer.NavmapBus,
                    placesAndEventsContainer.NavmapCommandFactory,
                    appArgs,
                    userBlockingCache,
                    profileContainer.ProfileChangesBus,
                    staticContainer.SceneLoadingLimit,
                    uiShellContainer.MainUIView.WarningNotification,
                    profileContainer.ProfileRepositoryWrapper,
                    upscaleController,
                    communitiesContainer.DataProvider,
                    realmNftNamesProvider,
                    voiceChatContainer.VoiceChatOrchestrator,
                    cameraReelContainer.GalleryEventBus,
                    wearableContainer.ThumbnailProvider,
                    uiShellContainer.PassportBridge,
                    placesAndEventsContainer.HomePlaceEventBus,
                    staticContainer.SmartWearableCache,
                    staticContainer.ImageControllerProvider,
                    bootstrapContainer.Analytics.Controller,
                    communitiesDataService,
                    staticContainer.LoadingStatus,
                    donationsService,
                    realmNavigator,
                    friendsServices?.FriendsService,
                    staticContainer.PublishIpfsEntityCommand,
                    realmNavigatorContainer.WorldPermissionsService,
                    staticContainer.QualityContainer.RendererFeaturesCache,
                    springBoneSimulationSettings,
                    voiceChatContainer.JoinedCommunitiesVoiceLiveTracker,
                    profileContainer.PendingTransferService,
                    marketplaceCreditsApiClient,
                    marketplaceShopApiClient,
                    shopCart,
                    creditsPurchaseService,
                    cartCheckoutService,
                    manaTokenReader,
                    nameClaimService,
                    lobbyStagePresetSetting
                ),
                profileContainer.CreateGiftingPlugin(staticContainer, bootstrapContainer, assetsProvisioner, uiShellContainer, wearableContainer, chatContainer.ChatEventBus, identityCache),
                new CharacterPreviewPlugin(staticContainer.ComponentsContainer.ComponentPoolsRegistry, assetsProvisioner, staticContainer.CacheCleaner),
                staticContainer.WebRequestsContainer.CreatePlugin(localSceneDevelopment),
                new Web3AuthenticationPlugin(assetsProvisioner, dynamicWorldDependencies.CompositeWeb3Provider, debugBuilder, uiShellContainer.MvcManager, profileContainer.SelfProfile, webBrowser, staticContainer.RealmData, identityCache, characterPreviewFactory, dynamicWorldDependencies.SplashScreen, audioMixerVolumesController, staticContainer.InputBlock, characterPreviewEventBus, backgroundMusic, globalWorld, bootstrapContainer.AppArgs, staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource, profileContainer.ProfileChangesBus, profilesRepository, donationsService),
                new SkyboxPlugin(assetsProvisioner, dynamicSettings.DirectionalLight, staticContainer.ScenesCache, staticContainer.SceneRestrictionBusController, staticContainer.RealmData, staticContainer.QualityContainer.RendererFeaturesCache, debugBuilder, !appArgs.HasFlagWithValueFalse(AppArgsFlags.SKYBOX_TIME_ENABLED)),
                new LoadingScreenPlugin(assetsProvisioner, uiShellContainer.MvcManager, audioMixerVolumesController,
                    staticContainer.InputBlock, debugBuilder, staticContainer.LoadingStatus),
                new ExternalUrlPromptPlugin(assetsProvisioner, webBrowser, uiShellContainer.MvcManager, uiShellContainer.Cursor),
                new TeleportPromptPlugin(
                    assetsProvisioner,
                    uiShellContainer.MvcManager,
                    staticContainer.ImageControllerProvider,
                    placesAndEventsContainer.PlacesAPIService,
                    uiShellContainer.Cursor,
                    chatContainer.ChatMessagesBus
                ),
                new ChangeRealmPromptPlugin(
                    assetsProvisioner,
                    uiShellContainer.MvcManager,
                    uiShellContainer.Cursor,
                    (realmUrl, position) =>
                    {
                        // In-world without a parcel the switch goes through the chat command so its result surfaces in nearby chat
                        // TODO: surface the teleporter result (chat bus / notification) on the direct paths too.
                        if (position.HasValue)
                            chatContainer.ChatTeleporter.TeleportToRealmAsync(realmUrl, position.Value, ct).Forget();
                        else if (!dynamicWorldParams.StartParcel.HasLanded)
                            chatContainer.ChatTeleporter.TeleportToRealmAsync(realmUrl, ct).Forget();
                        else
                            chatContainer.ChatMessagesBus.SendWithUtcNowTimestamp(ChatChannel.NEARBY_CHANNEL, $"/{ChatCommandsUtils.COMMAND_GOTO} {realmUrl}", ChatMessageOrigin.RestrictedActionApi);
                    }),
                new NftPromptPlugin(assetsProvisioner, webBrowser, uiShellContainer.MvcManager, nftInfoApiClient, staticContainer.ImageControllerProvider, uiShellContainer.Cursor),
                staticContainer.CharacterContainer.CreateGlobalPlugin(),
                staticContainer.QualityContainer.CreatePlugin(),
                multiplayerContainer.CreatePlugin(staticContainer, assetsProvisioner, debugBuilder, commsContainer, dynamicSettings.MultiplayerDebugSettings, appArgs),
                new AudioPlaybackPlugin(terrainContainer.GenesisTerrain, terrainContainer.WorldsTerrain, assetsProvisioner, dynamicWorldParams.EnableLandscape, audioMixerVolumesController, staticContainer.RealmData),
                new RealmDataDirtyFlagPlugin(staticContainer.RealmData),
                new NotificationPlugin(
                    assetsProvisioner,
                    uiShellContainer.MvcManager,
                    staticContainer.ImageControllerProvider,
                    notificationsRequestController,
                    identityCache,
                    profilesRepository),
                new RewardPanelPlugin(uiShellContainer.MvcManager, assetsProvisioner, staticContainer.ImageControllerProvider),
                new PassportPlugin(
                    assetsProvisioner,
                    uiShellContainer.MvcManager,
                    uiShellContainer.Cursor,
                    profilesRepository,
                    characterPreviewFactory,
                    characterPreviewEventBus,
                    profileContainer.SelfProfile,
                    webBrowser,
                    shopOpener,
                    bootstrapContainer.DecentralandUrlsSource,
                    badgesApiClient,
                    staticContainer.InputBlock,
                    commsContainer.RemoteMetadata,
                    cameraReelContainer.StorageService,
                    globalWorld,
                    playerEntity,
                    friendsServices?.FriendsService,
                    friendsServices?.ConnectivityStatusTracker,
                    placesAndEventsContainer.OnlineUsersProvider,
                    realmNavigator,
                    identityCache,
                    realmNftNamesProvider,
                    profileContainer.ProfileChangesBus,
                    communitiesContainer.IncludeCommunities,
                    voiceChatContainer.VoiceChatOrchestrator,
                    cameraReelContainer.GalleryEventBus,
                    uiShellContainer.Clipboard,
                    communitiesContainer.DataProvider,
                    wearableContainer.ThumbnailProvider,
                    staticContainer.ImageControllerProvider,
                    staticContainer.WebRequestsContainer.WebRequestController,
                    marketplaceShopApiClient,
                    upscaleController,
                    staticContainer.DebugContainerBuilder
                ),
                new CreditPurchasePlugin(
                    assetsProvisioner,
                    uiShellContainer.MvcManager,
                    creditsPurchaseService,
                    marketplaceCreditsApiClient,
                    identityCache,
                    webBrowser,
                    shopOpener,
                    staticContainer.ImageControllerProvider,
                    characterPreviewFactory,
                    characterPreviewEventBus,
                    profileContainer.SelfProfile,
                    profileContainer.ProfileRepositoryWrapper,
                    globalWorld,
                    wearableContainer.WearableCatalog,
                    shopCart,
                    cartCheckoutService,
                    nameClaimService,
                    staticContainer.WebRequestsContainer.WebRequestController),
                uiShellContainer.CreateGenericPopupsPlugin(assetsProvisioner, dynamicWorldDependencies.CompositeWeb3Provider, profileContainer.SelfProfile, staticContainer.InputBlock,
                    identityCache, profileCache, initializationFlowContainer.InitializationFlow, globalWorld, playerEntity),
                uiShellContainer.CreateColorPickerPlugin(assetsProvisioner),
                uiShellContainer.CreateGenericContextMenuPlugin(assetsProvisioner, profileContainer.ProfileRepositoryWrapper),
                realmNavigatorContainer.CreatePlugin(),
                new GPUInstancingPlugin(staticContainer.GPUInstancingService, assetsProvisioner, staticContainer.RealmData, staticContainer.LoadingStatus, exposedGlobalDataContainer.ExposedCameraData),
                uiShellContainer.CreateConfirmationDialogPlugin(assetsProvisioner, profileContainer.ProfileRepositoryWrapper),
                new BannedUsersPlugin(commsContainer.RoomHub, staticContainer.RealmData, bannedSceneController, staticContainer.LoadingStatus, includeBannedUsersFromScene),
                new SmartWearablesGlobalPlugin(wearableContainer.WearableCatalog,
                    wearableContainer.BackpackEventBus,
                    staticContainer.PortableExperiencesController,
                    staticContainer.ScenesCache,
                    staticContainer.SmartWearableCache,
                    assetsProvisioner,
                    staticContainer.LoadingStatus,
                    uiShellContainer.MvcManager,
                    wearableContainer.ThumbnailProvider,
                    identityCache),
                new AvatarLocomotionOverridesGlobalPlugin(),
                new JumpIndicatorPlugin(assetsProvisioner),
                new SpringBonesPlugin(springBoneSimulationSettings),
                new EnsureClockSyncPlugin(realmNavigator, uiShellContainer.MvcManager, bootstrapContainer.RealmClock, staticContainer.WebRequestsContainer.WebRequestController, bootstrapContainer.DecentralandUrlsSource),
            };

            if (donationsService.DonationFeatureEnabled)
                globalPlugins.Add(new DonationsPlugin(
                    uiShellContainer.MvcManager,
                    assetsProvisioner,
                    donationsService,
                    staticContainer.ProfilesContainer.Repository,
                    playerEntity,
                    globalWorld,
                    webBrowser,
                    bootstrapContainer.DecentralandUrlsSource,
                    staticContainer.InputBlock,
                    identityCache));

            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            if (FeaturesRegistry.Instance.IsEnabled(FeatureId.StopOnDuplicateIdentity))
                globalPlugins.Add(new DuplicateIdentityPlugin(commsContainer.RoomHub, uiShellContainer.MvcManager, assetsProvisioner));

            // No comms/internet popup while developing against a local scene.
            if (!localSceneDevelopment)
                globalPlugins.Add(new MultiplayerConnectionWatchdogPlugin(
                    commsContainer.RoomHub,
                    multiplayerContainer.PulseTransport,
                    staticContainer.WebRequestsContainer.WebRequestController,
                    uiShellContainer.MvcManager,
                    bootstrapContainer.DecentralandUrlsSource));

            globalPlugins.Add(new AnalyticsDiskFullPopupPlugin(bootstrapContainer.Analytics.EventBus, uiShellContainer.MvcManager));

            if (FeaturesRegistry.Instance.IsEnabled(FeatureId.Lobby))
                globalPlugins.Add(new LobbyPlugin(assetsProvisioner, uiShellContainer.MvcManager, shopOpener, staticContainer.InputBlock, uiShellContainer.Cursor, staticContainer.LoadingStatus, debugBuilder,
                    profileContainer.SelfProfile, profileContainer.ProfileChangesBus, characterPreviewFactory, characterPreviewEventBus, globalWorld,
                    placesAndEventsContainer.PlacesAPIService, staticContainer.RealmData, placesAndEventsContainer.HomePlaceEventBus, placesAndEventsContainer.EventsApiService, realmNavigator, bootstrapContainer.DecentralandUrlsSource, chatContainer.ChatMessagesBus, uiShellContainer.Clipboard, dynamicWorldParams.StartParcel, staticContainer.WebRequestsContainer.WebRequestController,
                    identityCache, profilesRepository, profileContainer.ProfileRepositoryWrapper, uiShellContainer.PassportBridge, webBrowser,
                    userLogout, marketplaceCreditsApiClient, notificationsRequestController,
                    FeaturesRegistry.Instance.IsEnabled(FeatureId.FriendsConnectivityStatus) ? friendsServices?.ConnectivityStatusTracker : null, friendsServices?.FriendsService, placesAndEventsContainer.OnlineUsersProvider,
                    communitiesContainer.IncludeCommunities ? communitiesContainer.DataProvider : null, includeCameraReel ? cameraReelContainer : null, lobbyStagePresetSetting, lobbyStagePresetCatalog));

            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            if (FeaturesRegistry.Instance.IsEnabled(FeatureId.VoiceChat))
                globalPlugins.Add(
                    new VoiceChatPlugin(
                        commsContainer.RoomHub,
                        uiShellContainer.MainUIView.ChatMainView.VoiceChatPanelView,
                        voiceChatContainer,
                        profileContainer.ProfileRepositoryWrapper,
                        commsContainer.EntityParticipantTable,
                        globalWorld,
                        playerEntity,
                        communitiesContainer.DataProvider,
                        staticContainer.ImageControllerProvider,
                        assetsProvisioner,
                        chatContainer.ChatSharedAreaEventBus,
                        debugBuilder,
                        staticContainer.LoadingStatus,
                        staticContainer.ScenesCache,
                        staticContainer.SceneRestrictionBusController,
                        uiShellContainer.MainUIView.SidebarView.NearbyVoiceChatButton,
                        uiShellContainer.MainUIView.SidebarView.NearbyVoiceWidget,
                        uiShellContainer.MainUIView.SidebarView.NearbyVoiceTip,
                        bootstrapContainer.VolumeBus,
                        userBlockingCache,
                        identityCache,
                        voiceChatContainer.NearbyMuteService,
                        voiceChatContainer.NearbyStateModel)
                );

            if (terrainMode != TerrainMode.Disabled)
                globalPlugins.Add(terrainContainer.CreatePlugin(staticContainer, bootstrapContainer, mapRendererContainer, debugBuilder));

            if (localSceneDevelopment)
            {
                globalPlugins.Add(new LocalSceneDevelopmentPlugin(realmContainer.ReloadSceneController, realmUrls));
            }
            else
            {
                globalPlugins.Add(lodContainer.LODPlugin);
                globalPlugins.Add(lodContainer.RoadPlugin);
            }

            // The locomotion recorder (debug only) is wanted by its launch flags or, with the MCP server on, by its MCP tools.
            LocomotionRecorderPlugin? locomotionRecorderPlugin = null;

            if (appArgs.HasDebugFlag())
            {
                bool launchedForRecorder = LocomotionRecorderOptions.TryCreate(appArgs, out LocomotionRecorderOptions? locomotionRecorderOptions);

                if (launchedForRecorder || FeaturesRegistry.Instance.IsEnabled(FeatureId.McpServer))
                    locomotionRecorderPlugin = new LocomotionRecorderPlugin(locomotionRecorderOptions, debugBuilder, staticContainer.LoadingStatus, staticContainer.ScenesCache,
                        staticContainer.RealmData);
            }

            bool syntheticInputEnabled = FeaturesRegistry.Instance.IsEnabled(FeatureId.McpServer);

#if ALTTESTER
            syntheticInputEnabled = syntheticInputEnabled || appArgs.HasFlag(AppArgsFlags.ALTTESTER);
#endif

            if (syntheticInputEnabled)
            {
                var syntheticInputAgent = new SyntheticInputAgent(globalWorld, playerEntity, new SyntheticReticleReader(globalWorld, staticContainer.ScenesCache).Read);

                var uiAutomation = new UiAutomationServices(globalWorld, playerEntity,
                    UnityEngine.EventSystems.EventSystem.current.EnsureNotNull(), staticContainer.ScenesCache);

#if ALTTESTER
                DCL.SyntheticInput.AltTester.WorldAutomationProbe.Install(syntheticInputAgent, globalWorld, playerEntity);
                DCL.SyntheticInput.AltTester.UiAutomationProbe.Install(uiAutomation);
                DCL.SyntheticInput.AltTester.NavigationAutomationProbe.Install(realmNavigator, staticContainer.RealmData, bootstrapContainer.DecentralandUrlsSource,
                    staticContainer.ScenesCache, staticContainer.LoadingStatus, bootstrapContainer.Environment);
#endif

                globalPlugins.Add(new SyntheticInputPlugin(staticContainer.ScenesCache, staticContainer.EntityCollidersGlobalCache, uiAutomation));

                if (FeaturesRegistry.Instance.IsEnabled(FeatureId.McpServer))
                    globalPlugins.Add(new McpServerPlugin(
                        appArgs,
                        new GlobalWorldActions(globalWorld, playerEntity, localSceneDevelopment, FeaturesRegistry.Instance.IsEnabled(FeatureId.SelfPreviewBuilderCollections)),
                        chatContainer.ChatMessagesBus,
                        chatContainer.ChatHistory,
                        chatContainer.MessageReactionService,
                        chatReactionsConfig.SafeTotalTiles,
                        staticContainer.ScenesCache,
                        commsContainer.CurrentSceneInfo,
                        staticContainer.LoadingStatus,
                        realmNavigatorContainer.WorldInfoHub,
                        realmContainer.ReloadSceneController,
                        bootstrapContainer.DiagnosticsContainer,
                        exposedGlobalDataContainer.ExposedCameraData,
                        dynamicSettings.NametagsData,
                        syntheticInputAgent,
                        uiAutomation,
                        coroutineRunner,
                        globalWorld,
                        localSceneDevelopment,
                        locomotionRecorderPlugin?.CreateMcpTools() ?? Array.Empty<McpTool>()));
            }

            if (locomotionRecorderPlugin != null)
                globalPlugins.Add(locomotionRecorderPlugin);

            if (FeaturesRegistry.Instance.IsEnabled(FeatureId.LocalSceneDevelopment) || FeaturesRegistry.Instance.IsEnabled(FeatureId.SelfPreviewBuilderCollections))
                globalPlugins.Add(new GlobalGLTFLoadingPlugin(staticContainer.WebRequestsContainer.WebRequestController, staticContainer.RealmData, wearableContainer.BuilderContentUrl.Value, localSceneDevelopment, staticContainer.ComponentsContainer.ComponentPoolsRegistry.RootContainerTransform()));

            globalPlugins.AddRange(staticContainer.SharedPlugins);

            if (includeFriends)
            {
                var friendsContainer = new FriendsContainer(
                    uiShellContainer.MainUIView,
                    uiShellContainer.MvcManager,
                    assetsProvisioner,
                    identityCache,
                    profilesRepository,
                    staticContainer.LoadingStatus,
                    staticContainer.InputBlock,
                    profileContainer.SelfProfile,
                    uiShellContainer.PassportBridge,
                    placesAndEventsContainer.OnlineUsersProvider,
                    realmNavigator,
                    socialServiceContainer.EventBus,
                    friendsEventBus,
                    friendsServices!,
                    userBlockingCache,
                    profileContainer.ProfileRepositoryWrapper,
                    voiceChatContainer.VoiceChatOrchestrator,
                    bootstrapContainer.WebBrowser,
                    bootstrapContainer.DecentralandUrlsSource
                );

                globalPlugins.Add(friendsContainer);
            }

            if (includeCameraReel)
                globalPlugins.Add(new InWorldCameraPlugin(
                    profileContainer.SelfProfile,
                    staticContainer.RealmData,
                    playerEntity,
                    placesAndEventsContainer.PlacesAPIService,
                    staticContainer.CharacterContainer.CharacterObject,
                    coroutineRunner,
                    cameraReelContainer.StorageService,
                    cameraReelContainer.StorageService,
                    uiShellContainer.MvcManager,
                    uiShellContainer.Clipboard,
                    bootstrapContainer.DecentralandUrlsSource,
                    webBrowser,
                    shopOpener,
                    profilesRepository,
                    realmNavigator,
                    assetsProvisioner,
                    wearableContainer.WearableCatalog,
                    wearableContainer.WearablesProvider,
                    uiShellContainer.Cursor,
                    globalWorld,
                    inWorldCameraToggle,
                    debugBuilder,
                    dynamicSettings.NametagsData,
                    profileContainer.ProfileRepositoryWrapper,
                    identityCache,
                    wearableContainer.ThumbnailProvider,
                    cameraReelContainer.GalleryEventBus
                ));

            if (includeBugReport)
                globalPlugins.Add(new BugReportPlugin(
                    assetsProvisioner,
                    uiShellContainer.MvcManager,
                    staticContainer.WebRequestsContainer.WebRequestController,
                    bootstrapContainer.DecentralandUrlsSource,
                    profileContainer.SelfProfile,
                    staticContainer.InputBlock,
                    globalWorld,
                    playerEntity,
                    new BugReportSessionContext(staticContainer.ScenesCache, appArgs),
                    debugBuilder,
                    staticContainer.LoadingStatus));

            if (includeMarketplaceCredits)
            {
                globalPlugins.Add(new MarketplaceCreditsPlugin(
                    uiShellContainer.MainUIView,
                    assetsProvisioner,
                    webBrowser,
                    shopOpener,
                    staticContainer.InputBlock,
                    profileContainer.SelfProfile,
                    staticContainer.WebRequestsContainer.WebRequestController,
                    bootstrapContainer.DecentralandUrlsSource,
                    uiShellContainer.MvcManager,
                    staticContainer.RealmData,
                    identityCache,
                    staticContainer.LoadingStatus,
                    hyperlinkTextFormatter,
                    staticContainer.ImageControllerProvider,
                    marketplaceCreditsApiClient));
            }

            if (communitiesContainer.IncludeCommunities)
                globalPlugins.Add(new CommunitiesPlugin(
                    uiShellContainer.MvcManager,
                    assetsProvisioner,
                    staticContainer.InputBlock,
                    cameraReelContainer.StorageService,
                    profileContainer.ProfileRepositoryWrapper,
                    friendsServices?.FriendsService,
                    communitiesContainer.DataProvider,
                    staticContainer.WebRequestsContainer.WebRequestController,
                    placesAndEventsContainer.PlacesAPIService,
                    profileContainer.SelfProfile,
                    realmNavigator,
                    uiShellContainer.Clipboard,
                    webBrowser,
                    shopOpener,
                    placesAndEventsContainer.EventsApiService,
                    chatContainer.ChatEventBus,
                    cameraReelContainer.GalleryEventBus,
                    communitiesContainer.EventBus,
                    socialServiceContainer.socialServicesRPC,
                    profilesRepository,
                    bootstrapContainer.DecentralandUrlsSource,
                    identityCache,
                    voiceChatContainer.VoiceChatOrchestrator,
                    bootstrapContainer.Analytics.Controller,
                    placesAndEventsContainer.HomePlaceEventBus,
                    socialServiceContainer.EventBus,
                    realmNavigatorContainer.WorldPermissionsService));

            if (dynamicWorldParams.EnableAnalytics)
                globalPlugins.Add(new AnalyticsPlugin(
                        bootstrapContainer.Analytics.Controller,
                        staticContainer.Profiler,
                        staticContainer.LoadingStatus,
                        staticContainer.RealmData,
                        staticContainer.MainPlayerAvatarBaseProxy,
                        identityCache,
                        debugBuilder,
                        cameraReelContainer.StorageService,
                        commsContainer.EntityParticipantTable,
                        staticContainer.ScenesCache,
                        chatContainer.ChatEventBus,
                        chatContainer.TranslationSettings,
                        voiceChatContainer.NearbyStateModel,
                        voiceChatContainer.NearbyMuteService
                    )
                );

            if (localSceneDevelopment || appArgs.HasFlag(AppArgsFlags.SCENE_CONSOLE))
                globalPlugins.Add(new DebugMenuPlugin(
                    bootstrapContainer.DiagnosticsContainer,
                    staticContainer.InputBlock,
                    assetsProvisioner,
                    debugBuilder,
                    staticContainer.ScenesCache,
                    bootstrapContainer.AbgenConversionMetrics
                ));

            if (!localSceneDevelopment)
                globalPlugins.Add(commsContainer.CreateConnectionStatusPanelPlugin(assetsProvisioner, appArgs));

            var globalWorldFactory = new GlobalWorldFactory(
                in staticContainer,
                exposedGlobalDataContainer.CameraSamplingData,
                realmSamplingData,
                bootstrapContainer.DecentralandUrlsSource,
                staticContainer.RealmData,
                globalPlugins,
                debugBuilder,
                staticContainer.ScenesCache,
                commsContainer.CurrentSceneInfo,
                lodContainer.LodCache,
                lodContainer.RoadCoordinates,
                lodContainer.LODSettings,
                globalWorld,
                staticContainer.SceneReadinessReportQueue,
                profilesRepository,
                bootstrapContainer.UseLocalAssetBundles,
                bootstrapContainer.AbgenConversionMetrics,
                lodContainer.RoadAssetsPool,
                staticContainer.SceneLoadingLimit,
                bootstrapContainer.Analytics.EntitiesAnalytics,
                commsContainer.RoomHub.SceneRoom()
            );

            var container = new DynamicWorldContainer(
                uiShellContainer,
                realmContainer.RealmController,
                globalWorldFactory,
                globalPlugins,
                worldPlugins,
                profilesRepository,
                initializationFlowContainer.InitializationFlow,
                chatContainer,
                commsContainer,
                multiplayerContainer.ProfileBroadcast,
                socialServiceContainer,
                profileContainer,
                bannedNotificationHandler,
                multiplayerContainer,
                communitiesContainer,
                voiceChatContainer,
                upscaleController,
                lobbyStagePresetCatalog,
                itemPurchaseFlow,
                shopCart,
                cartCheckoutService,
                nameClaimService
            );

            // Init itself
            await dynamicWorldDependencies.SettingsContainer.InitializePluginAsync(container, ct)!.ThrowOnFail();

            return (container, true);
        }
    }
}
