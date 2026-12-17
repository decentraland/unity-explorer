namespace DCL.PerformanceAndDiagnostics.Analytics
{

    public static class AnalyticsEvents
    {
        public static class General
        {
            public const string SYSTEM_INFO_REPORT = "system_info_report";
            public const string INITIAL_LOADING = "initial_loading";
            public const string PERFORMANCE_REPORT = "performance_report";
            public const string PLUGINS_INIT = "plugins_init";
            public const string ERROR = "error";
            public const string LOADING_ERROR = "loading_error";
            public const string MEETS_MINIMUM_REQUIREMENTS = "meets_minimum_requirements";
            public const string TELEPORT_OPERATION_DURATION = "teleport_operation_duration";
        }

        public static class World
        {
            public const string MOVE_TO_PARCEL = "move_to_parcel";
            public const string TIME_SPENT_IN_WORLD = "time_spent_in_world";
        }

        public static class Wearables
        {
            public const string USED_EMOTE = "used_emote";
        }

        public static class Backpack
        {
            // 'source' tells which surface showed it: the explore panel or the lobby's modal.
            public const string BACKPACK_OPENED = "backpack_opened";

            // A profile published from the backpack with a different avatar; 'source' is the surface the backpack was shown in.
            public const string AVATAR_CHANGED = "avatar_changed";
        }

        public static class Ui
        {
            public const string MESSAGE_SENT = "chat_message_sent";
            public const string BUBBLE_SWITCHED = "chat_bubble_switched";
            public const string CHAT_CONVERSATION_OPENED = "chat_conversation_opened";
            public const string CHAT_CONVERSATION_CLOSED = "chat_conversation_closed";
            public const string OPEN_SUPPORT = "open_support";
            public const string MINIMUM_REQUIREMENTS_SCREEN_SHOWN = "minimum_requirements_screen_shown";
            public const string SKIP_MINIMUM_REQUIREMENTS_SCREEN = "skip_minimum_requirements_screen";
            public const string HOME_POSITION_SET = "home_position_set";
        }

        public static class Profile
        {
            public const string OWN_PROFILE_OPENED = "profile_opened";
            public const string PASSPORT_OPENED = "passport_opened";
            public const string BADGES_TAB_OPENED = "badges_tab_opened";
            public const string BADGE_UI_CLICK = "badge_ui_click";
            public const string NAME_CLAIM_REQUESTED = "name_claim_requested";
            public const string NAME_CHANGED = "profile_name_changed";
        }

        public static class Map
        {
            public const string JUMP_IN = "map_jump_in";
        }

        public static class Minimap
        {
            public const string EXPANDED = "minimap_expanded";
            public const string COLLAPSED = "minimap_collapsed";
            public const string MAP_CLICKED = "minimap_map_clicked";
            public const string FAVORITE_CLICKED = "minimap_favorite_clicked";
            public const string CONTEXT_MENU_OPENED = "minimap_context_menu_opened";
            public const string SKYBOX_WIDGET_TOGGLED = "minimap_skybox_widget_toggled";
            public const string SKYBOX_TIME_CHANGED = "minimap_skybox_time_changed";
            public const string SKYBOX_DAY_CYCLE_TOGGLED = "minimap_skybox_day_cycle_toggled";
        }

        public static class Badges
        {
            public const string WALKED_DISTANCE = "walked_distance";
            public const string HEIGHT_REACHED = "vertical_height_reached";
        }

        public static class CameraReel
        {
            public const string CAMERA_OPEN = "open_camera";
            public const string TAKE_PHOTO = "take_photo";

            public const string CAMERA_REEL_OPEN = "open_camera_reel";

            public const string OPEN_PHOTO = "open_photo";
            public const string SHARE_PHOTO = "share_photo";
            public const string DOWNLOAD_PHOTO = "download_photo";
            public const string DELETE_PHOTO = "delete_photo";
            public const string PHOTO_TO_MARKETPLACE = "photo_to_marketplace";
            public const string PHOTO_JUMP_TO = "photo_jump_to";
        }

        public static class Livekit
        {
            public const string LIVEKIT_HEALTH_CHECK_FAILED = "livekit_health_check_failed"; // 🔴 - needs testing
        }

        public static class VoiceChat
        {
            public const string NEARBY_VOICE_SPEAK_BUTTON = "nearby_voice_speak_button";
            public const string NEARBY_VOICE_SPEAK_PTT = "nearby_voice_speak_ptt";
            public const string NEARBY_VOICE_TOGGLE = "nearby_voice_toggle";
            public const string NEARBY_VOICE_USER_MUTE = "nearby_voice_user_mute";
        }

        public static class Authentication
        {
            public const string CLICK_COMMUNITY_GUIDANCE = "click_community_guidance";

            // Auto login with token file analytics events
            public const string AUTOLOGIN_INITIATED = "autologin_initiated";
            public const string AUTOLOGIN_SUCCESS = "autologin_success";
            public const string AUTOLOGIN_FAILURE = "autologin_failure";

            // 0. ENTRY SCREEN
            public const string ENTRY_SCREEN = "entry_screen";

            // 1. LOGIN SELECTION SCREEN
            public const string LOGIN_SELECTION_SCREEN = "login_selection_screen";
            public const string LOGIN_REQUESTED = "login_requested";

            // 2. IDENTITY VERIFICATION SCREEN
            public const string VERIFICATION_REQUESTED = "verification_requested";
            public const string OTP_VERIFICATION_SUCCESS = "otp_verification_success";
            public const string OTP_VERIFICATION_FAILURE = "otp_verification_failure";
            public const string OTP_RESEND = "otp_resend";

            // 3. PROFILE FETCHING
            public const string PROFILE_FETCHING = "profile_fetching";
            public const string PROFILE_FETCHING_CACHED = "profile_fetching_cached";

            // Fires after authentication succeeds and the flow transitions into ProfileFetching.
            // Companion to LOGIN_REQUESTED so we can measure the auth-attempt → auth-success conversion.
            public const string AUTH_COMPLETED = "auth_completed";

            // 4. LOBBY
            public const string LOGGED_IN = "logged_in";
            public const string LOGGED_IN_CACHED = "logged_in_cached";

            // Fires when a new-account user reaches the avatar-customization lobby (LobbyForNewAccountAuthState).
            // Companion to PROFILE_FINALIZED for measuring the in-Explorer onboarding step.
            public const string NEW_ACCOUNT_ONBOARDING_STARTED = "new_account_onboarding_started";

            // Fires when a new-account user successfully publishes their profile (FinalizeNewUser succeeds).
            // Marks the end of the onboarding step that today is invisible to analytics.
            public const string PROFILE_FINALIZED = "profile_finalized";

            // Fires when the avatar preset screen is shown to a new account
            public const string AVATAR_SELECTION_SCREEN = "avatar_selection_screen";
            public const string AVATAR_COMPLETE = "avatar_complete";

            // 5. GUEST UPGRADE
            // A guest hit a gated feature and was offered the upgrade. Carries the trigger, so the funnel
            // can be split by what motivated the upgrade.
            public const string GUEST_UPGRADE_PROMPT = "guest_upgrade_prompt";

            // The guest submitted an email address to link.
            public const string GUEST_UPGRADE_STARTED = "guest_upgrade_started";

            // The email was linked and the profile is no longer a guest one.
            public const string GUEST_UPGRADE_COMPLETED = "guest_upgrade_completed";

            // The upgrade could not be completed. 'reason' separates a recoverable step failure
            // (invalid_email, invalid_code) from a terminal one (email_already_linked, link_error).
            public const string GUEST_UPGRADE_FAILED = "guest_upgrade_failed";
        }

        public static class Friends
        {
            public const string OPEN_FRIENDS_PANEL = "friends_panel_opened";
            public const string ONLINE_FRIEND_CLICKED = "online_friend_clicked";
            public const string JUMP_TO_FRIEND_CLICKED = "jump_to_friend_clicked";
            public const string FRIENDSHIP_NOTIFICATION_CLICKED = "notification_clicked";

            public const string REQUEST_SENT = "friend_request_sent";
            public const string REQUEST_CANCELED = "friend_request_canceled";
            public const string REQUEST_ACCEPTED = "friend_request_accepted";
            public const string REQUEST_REJECTED = "friend_request_rejected";
            public const string FRIENDSHIP_DELETED = "friendship_deleted";

            public const string BLOCK_USER = "block_user";
            public const string UNBLOCK_USER = "unblock_user";
        }

        /// <summary>
        ///     Events related to endpoint performance
        /// </summary>
        public static class Endpoints
        {
            /// <summary>
            ///     The whole path to resolve an avatar:
            ///     <list type="bullet">
            ///         <item> wearables_count: total number of wearables equipped by the avatar </item>
            ///         <item> visible_wearables_count: total number of not hidden wearables </item>
            ///         <item> new_pointers: the pointers number to request (not cached yet) </item>
            ///         <item> wearables_resolution_duration: time to load network objects</item>
            ///         <item> instantiation_duration: time passed from the wearables resolution to the avatar instantiation</item>
            ///         <item> total_duration: to aggregate in metabase</item>
            ///     </list>
            /// </summary>
            public const string AVATAR_RESOLVED = "avatar_resolved";

            /// <summary>
            ///     Complemented with:
            ///     user_id (needed for the further aggregation)
            ///     duration
            /// </summary>
            public const string PROFILE_RETRIEVED = "profile_retrieved";

            /// <summary>
            ///     user_id
            ///     duration
            /// </summary>
            public const string PROFILE_FAILED = "profile_retrieval_failed";

            /// <summary>
            ///     count
            ///     failed_count
            ///     duration
            /// </summary>
            public const string SCENE_ENTITIES_RETRIEVED = "scene_entities_retrieved";

            /// <summary>
            ///     <inheritdoc cref="SCENE_ENTITIES_RETRIEVED" />
            /// </summary>
            public const string AVATAR_ATTACHMENT_RETRIEVED = "avatar_attachment_retrieved";
        }

        public static class Donations
        {
            public const string DONATION_STARTED = "donation_started";
            public const string DONATION_ENDED = "donation_ended";
        }

        public static class MarketplaceCredits
        {
            // Every credits event carries this property so the warehouse can split client events
            // from the web shop's Segment events even where the event names are shared.
            public const string PLATFORM_KEY = "platform";
            public const string PLATFORM_VALUE = "explorer";

            public const string MARKETPLACE_CREDITS_OPENED = "marketplace_credits_opened";

            // Credits top-up funnel: event names and property keys are shared with the web shop so
            // both clients land in one unified Segment funnel.
            public const string SHOP_STARTED_BUY_CREDITS = "Shop Started Buy Credits";
            public const string SHOP_REDIRECTED_TO_STRIPE = "Shop Redirected To Stripe";
            public const string SHOP_COMPLETED_BUY_CREDITS = "Shop Completed Buy Credits";
            public const string SHOP_BUY_CREDITS_PENDING = "Shop Buy Credits Pending";
            public const string SHOP_BUY_CREDITS_FAILED = "Shop Buy Credits Failed";
            public const string SHOP_BUY_CREDITS_CANCELLED = "Shop Buy Credits Cancelled";

            // Buy-with-credits item purchase funnel: names shared with the web shop where a web
            // counterpart exists; the rest follow the same style so the funnel reads as one.
            public const string SHOP_STARTED_CHECKOUT = "Shop Started Checkout";
            public const string SHOP_BUY_CREDITS_PROMPTED = "Shop Buy Credits Prompted";
            public const string SHOP_STARTED_PURCHASE = "Shop Started Purchase";
            public const string SHOP_COMPLETED_PURCHASE = "Shop Completed Purchase";
            public const string SHOP_PURCHASE_FAILED = "Shop Purchase Failed";
            public const string SHOP_PURCHASE_CANCELLED = "Shop Purchase Cancelled";

            // Client-only auxiliary moments with no web counterpart.
            public const string CREDITS_TOPUP_OPENED = "credits_topup_opened";
            public const string CREDITS_TOPUP_RETRY_CLICKED = "credits_topup_retry_clicked";
            public const string CREDITS_TOPUP_PACKS_LOAD_FAILED = "credits_topup_packs_load_failed";
            public const string CREDITS_PURCHASE_NAV_CLICKED = "credits_purchase_nav_clicked";
            public const string CREDITS_PURCHASE_RETRY_CLICKED = "credits_purchase_retry_clicked";
            public const string CREDITS_BUY_FALLBACK_WEB = "credits_buy_fallback_web";
            public const string CREDITS_BUY_FALLBACK_SHOP = "credits_buy_fallback_shop";
        }

        public static class Shop
        {
            // Names and page ids shared with the web shop's Segment funnel.
            public const string SHOP_VIEWED_PAGE = "Shop Viewed Page";
            public const string SHOP_SEARCHED = "Shop Searched";
            public const string SHOP_APPLIED_FILTER = "Shop Applied Filter";
            public const string SHOP_ADDED_TO_CART = "Shop Added To Cart";
            public const string SHOP_REMOVED_FROM_CART = "Shop Removed From Cart";
            public const string SHOP_OUTFIT_ADDED_TO_CART = "Shop Outfit Added To Cart";
            public const string SHOP_ADDED_TO_FAVORITES = "Shop Added To Favorites";
            public const string SHOP_REMOVED_FROM_FAVORITES = "Shop Removed From Favorites";
            public const string PAGE_OVERVIEW = "overview";
            public const string PAGE_WEARABLES = "wearables";
            public const string PAGE_EMOTES = "emotes";
            public const string PAGE_NAMES = "names";
            public const string PAGE_LANDS = "lands";
            public const string PAGE_FAVORITES = "favorites";

            // Client-only moments with no web counterpart.
            public const string SHOP_SECTION_OPENED = "shop_section_opened";
            public const string SHOP_CART_OPENED = "shop_cart_opened";
        }

        public static class Settings
        {
            public const string CHAT_BUBBLES_VISIBILITY_CHANGED = "chat-bubbles-visibility-changed";
            public const string QUALITY_SETTINGS_REPORT = "quality_settings_report";

            // Carries the toggle's value before and after the change.
            public const string LOBBY_SETTING_CHANGED = "lobby_setting_changed";
        }

        public static class Reactions
        {
            public const string REACT_CHAT_MESSAGE = "react_chat_message";
            public const string REACT_SITUATION = "react_situation";
            public const string REACTION_VISUALIZATION = "reaction_visualization";
        }

        public static class FeatureFlags
        {
            public const string ENABLED_FEATURES = "feature_flags";
        }

        public static class AutoTranslate
        {
            public const string CHOOSE_PREFERRED_LANGUAGE = "choose_preferred_language";
            public const string TRANSLATE_MESSAGE_MANUALLY = "translate_message_manually";
            public const string SEE_ORIGINAL_MESSAGE = "see_original_message";
            public const string SWITCH_AUTOTRANSLATE = "switch_autotranslate";
        }

        public static class Outfits
        {
            public const string SAVE_OUTFIT = "save_outfit";
            public const string EQUIP_OUTFIT = "equip_outfit";
            public const string OUTFIT_CLICK_NAME = "outfit_click_name";
        }

        public static class Gifts
        {
            public const string SENT_GIFT = "sent_gift";
            public const string SUCCESSFULL_GIFT = "successful_gift";
            public const string FAILED_GIFT = "failed_gift";
            public const string CANCELED_GIFT = "canceled_gift";
        }

        public static class Communities
        {
            public const string OPEN_COMMUNITY_PROFILE = "open_community_profile";
            public const string OPEN_COMMUNITY_BROWSERS = "open_community_browsers";
        }

        public static class Media
        {
            public const string MEDIA_STREAM_OPENED = "media_stream_opened";
        }

        public static class Events
        {
            public const string EVENTS_SECTION_OPENED = "events_section_opened";
            public const string EVENTS_BY_DAY_OPENED = "events_by_day_opened";
            public const string EVENT_CREATION_OPENED = "event_creation_opened";
            public const string EVENT_CARD_CLICKED = "event_card_clicked";
            public const string EVENT_SET_AS_INTERESTED = "event_set_as_interested";
            public const string EVENT_ADDED_TO_CALENDAR = "event_added_to_calendar";
            public const string EVENT_JUMPED_IN = "event_jumped_in";
            public const string EVENT_SHARED = "event_shared";
            public const string EVENT_LINK_COPIED = "event_link_copied";
        }

        /// <summary>
        ///     Lifecycle of the lobby panel; what the user does inside it is reported through the mirrored surface's events with 'source' set to lobby.
        /// </summary>
        public static class Lobby
        {
            // Both events carry the raw remote flag and whether the lobby setting was already stored when the session resolved it.
            public const string LOBBY_OPENED = "lobby_opened";

            // Carries how long the panel stayed on screen, in seconds.
            public const string LOBBY_CLOSED = "lobby_closed";
        }

        public static class Places
        {
            public const string PLACES_SECTION_OPENED = "places_section_opened";
            public const string PLACES_SEARCHED = "places_searched";
            public const string PLACES_FILTERED = "places_filtered";
            public const string PLACE_CARD_CLICKED = "place_card_clicked";
            public const string PLACE_SET_AS_LIKED = "place_set_as_liked";
            public const string PLACE_SET_AS_DISLIKED = "place_set_as_disliked";
            public const string PLACE_SET_AS_FAVORITE = "place_set_as_favorite";
            public const string PLACE_SET_AS_HOME = "place_set_as_home";
            public const string PLACE_JUMPED_IN = "place_jumped_in";
            public const string PLACE_SHARED = "place_shared";
            public const string PLACE_LINK_COPIED = "place_link_copied";
            public const string PLACE_NAVIGATION_STARTED = "place_navigation_started";
        }

        public static class Profiling
        {
            public const string LOADING_TIMES = "synthetic_loading_times";
        }

        public static class LocalSceneDevelopment
        {
            // 'result' is success or failed.
            public const string AB_CONVERSION = "lsd_ab_conversion";
        }
    }
}
