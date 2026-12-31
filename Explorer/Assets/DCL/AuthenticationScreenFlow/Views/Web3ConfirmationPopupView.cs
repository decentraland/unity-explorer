using Cysharp.Threading.Tasks;
using DCL.UI.Buttons;
using DCL.Web3;
using DCL.Web3.Authenticators;
using MVC;
using System;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DCL.AuthenticationScreenFlow
{
    [Serializable]
    public class Web3ConfirmationPopupConfig
    {
        public string ConfirmButtonText = null!;
        public string Title = null!;
        [Multiline]
        public string Description = null!;
    }

    public class Web3ConfirmationPopupView : ViewBase
    {
        [Space]
        [SerializeField] private TMP_Text title = null!;
        [SerializeField] private TMP_Text description = null!;

        [Space]
        [SerializeField] private Button cancelButton = null!;
        [SerializeField] private ApprovalButton continueButton = null!;
        [SerializeField] private TMP_Text continueButtonText = null!;

        [Header("TRANSACTION")]
        [SerializeField] private GameObject transactionInfoPanel = null!;
        [Space]
        [SerializeField] private TMP_Text balanceValue = null!;
        [SerializeField] private TMP_Text costValue = null!;
        [SerializeField] private TMP_Text estimatedGasFeeValue = null!;

        [Header("RAW REQUEST")]
        [SerializeField] private GameObject rawRequestPanel = null!;
        [SerializeField] private ScrollRect rawRequestScroll = null!;
        [SerializeField] private TMP_Text rawRequestText = null!;

        [Space]
        [SerializeField] private Web3ConfirmationPopupConfig transactionConfig = null!;
        [SerializeField] private Web3ConfirmationPopupConfig signingConfig = null!;

        // Not the confirm label: the button must not read as the last word on a request that still has a
        // second step to review.
        [SerializeField] private string nextStepButtonText = "CONTINUE";

        [Header("RECIPIENT CONFIRMATION")]
        [SerializeField] private TransactionRecipientPopupView recipientPopup = null!;

        /// <summary>
        ///     Confirms the transaction or signature, then the recipient when
        ///     <paramref name="recipientDescription" /> is given. <paramref name="summary" /> replaces the generic
        ///     description, also for a request that hides it. <paramref name="rawPayload" /> is the
        ///     text of the request, shown when it is given.
        /// </summary>
        public async UniTask<bool> ShowForResultAsync(TransactionConfirmationRequest request, string? summary, string? recipientDescription, string? rawPayload, CancellationToken ct)
        {
            gameObject.SetActive(true);

            try
            {
                if (!await ShowDefaultAsync(request, summary, rawPayload, recipientDescription != null, ct))
                    return false;

                if (recipientDescription == null)
                    return true;

                return await recipientPopup.ShowForResultAsync(recipientDescription, ct);
            }
            finally { gameObject.SetActive(false); }
        }

        private async UniTask<bool> ShowDefaultAsync(TransactionConfirmationRequest request, string? summary, string? rawPayload, bool hasNextStep, CancellationToken ct)
        {
            UseConfig(request.IsTransaction ? transactionConfig : signingConfig);

            if (hasNextStep)
                continueButtonText.text = nextStepButtonText;

            // Hide the generic description and details panel for internal features (Gifting, Donations)
            // since they already display this information in their own UI
            description.gameObject.SetActive(summary != null || !request.HideDescription);

            if (summary != null)
                description.text = summary;

            bool showDetails = request.IsTransaction && !request.HideDetailsPanel;
            transactionInfoPanel.SetActive(showDetails);

            if (showDetails)
            {
                string feeEth = string.IsNullOrEmpty(request.EstimatedGasFeeEth) ? "0.0" : request.EstimatedGasFeeEth!;
                string balanceEth = string.IsNullOrEmpty(request.BalanceEth) ? "0.0" : request.BalanceEth!;

                estimatedGasFeeValue.text = $"{feeEth} ETH";
                balanceValue.text = $"{balanceEth} ETH";
                costValue.text = TransactionRecipientUtils.NativeAmount(DecodedTransaction.ParseHex(request.Value));
            }

            if (rawPayload == null)
                rawRequestPanel.SetActive(false);
            else
                ShowRawPayload(rawPayload);

            // The button that was not clicked stays subscribed until its token is cancelled.
            using var clickCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            try
            {
                int clickedIndex = await UniTask.WhenAny(continueButton.WaitForApprovalAsync(clickCts.Token), cancelButton.OnClickAsync(clickCts.Token));
                return clickedIndex == 0;
            }
            finally { clickCts.Cancel(); }
        }

        private void ShowRawPayload(string rawPayload)
        {
            rawRequestPanel.SetActive(true);
            rawRequestText.text = rawPayload;

            // The panel keeps the offset it was left at, so every request starts from the top of its own text.
            rawRequestScroll.StopMovement();
            rawRequestScroll.content.anchoredPosition = Vector2.zero;
        }

        private void UseConfig(Web3ConfirmationPopupConfig config)
        {
            title.text = config.Title;
            description.text = config.Description;
            continueButtonText.text = config.ConfirmButtonText;
        }
    }
}
