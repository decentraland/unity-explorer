using DCL.UI.Buttons;
using System.Diagnostics.CodeAnalysis;

namespace DCL.SyntheticInput.UiSimulation
{
    /// <summary>Pauses synthesized UI gestures while an <see cref="ApprovalButton" /> is on screen.</summary>
    public static class UiApprovalGuard
    {
        private const string REFUSAL = "an approval window is open and waits for device input; UI gestures run again once it is closed";

        public static bool TryGetRefusal([NotNullWhen(true)] out string? reason)
        {
            reason = ApprovalButton.IsAnyShown ? REFUSAL : null;
            return reason != null;
        }
    }
}
