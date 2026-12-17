using DCL.Passport;
using Newtonsoft.Json.Linq;
using System;
using UnityEngine;

namespace DCL.PerformanceAndDiagnostics.Analytics.EventBased
{
    public class PassportAnalytics : IDisposable
    {
        private readonly IAnalyticsController analytics;
        private readonly PassportController passportController;

        public PassportAnalytics(IAnalyticsController analytics, PassportController passportController)
        {
            this.analytics = analytics;
            this.passportController = passportController;

            this.passportController.PassportOpened += OnPassportOpened;
            this.passportController.BadgesSectionOpened += OnBadgesSectionOpened;
            this.passportController.BadgeSelected += OnBadgeSelected;
            this.passportController.JumpToFriendClicked += JumpToFriendClicked;
            this.passportController.NameClaimRequested += OnNameClaimRequested;
            this.passportController.CreditsBuyFellBackToWeb += OnCreditsBuyFellBackToWeb;
            this.passportController.CreditsBuyFellBackToShop += OnCreditsBuyFellBackToShop;
        }

        public void Dispose()
        {
            passportController.PassportOpened -= OnPassportOpened;
            passportController.BadgesSectionOpened -= OnBadgesSectionOpened;
            passportController.BadgeSelected -= OnBadgeSelected;
            passportController.JumpToFriendClicked -= JumpToFriendClicked;
            passportController.NameClaimRequested -= OnNameClaimRequested;
            passportController.CreditsBuyFellBackToWeb -= OnCreditsBuyFellBackToWeb;
            passportController.CreditsBuyFellBackToShop -= OnCreditsBuyFellBackToShop;
        }

        private void JumpToFriendClicked(string targetAddress, Vector2Int parcel) =>
            analytics.Track(AnalyticsEvents.Friends.JUMP_TO_FRIEND_CLICKED, new JObject
            {
                {"receiver_id", targetAddress},
                {"friend_position", parcel.ToString()},
                {"source", "passport"},
            });

        private void OnBadgeSelected(string id, bool isOwnPassport)
        {
            analytics.Track(AnalyticsEvents.Profile.BADGE_UI_CLICK, new JObject
            {
                { "badge_id", id }, {"own_passport", isOwnPassport}
            });
        }

        private void OnBadgesSectionOpened(string userId, bool isOwnPassport, string origin)
        {
            analytics.Track(AnalyticsEvents.Profile.BADGES_TAB_OPENED, new JObject
            {
                { "receiver_id", userId }, {"own_passport", isOwnPassport}, {"origin", origin},
            });
        }

        private void OnPassportOpened(string userId, bool isOwnPassport)
        {
            string eventName = isOwnPassport ? AnalyticsEvents.Profile.OWN_PROFILE_OPENED : AnalyticsEvents.Profile.PASSPORT_OPENED;

            analytics.Track(eventName, new JObject
            {
                { "receiver_id", userId },
            }, isInstant: eventName == AnalyticsEvents.Profile.PASSPORT_OPENED);
        }

        private void OnNameClaimRequested() =>
            analytics.Track(AnalyticsEvents.Profile.NAME_CLAIM_REQUESTED);

        private void OnCreditsBuyFellBackToWeb(string reason, string itemUrn, string source)
        {
            // Instant: the external browser opens right after this and the app may lose focus.
            analytics.Track(AnalyticsEvents.MarketplaceCredits.CREDITS_BUY_FALLBACK_WEB, CreditsBuyFallbackPayload(reason, itemUrn, source), isInstant: true);
        }

        private void OnCreditsBuyFellBackToShop(string reason, string itemUrn, string source) =>
            analytics.Track(AnalyticsEvents.MarketplaceCredits.CREDITS_BUY_FALLBACK_SHOP, CreditsBuyFallbackPayload(reason, itemUrn, source));

        private static JObject CreditsBuyFallbackPayload(string reason, string itemUrn, string source) =>
            new ()
            {
                { "reason", reason },
                { "item_urn", itemUrn },
                { "source", source },
                { AnalyticsEvents.MarketplaceCredits.PLATFORM_KEY, AnalyticsEvents.MarketplaceCredits.PLATFORM_VALUE },
            };
    }
}
