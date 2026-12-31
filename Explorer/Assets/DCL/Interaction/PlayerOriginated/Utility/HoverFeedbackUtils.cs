using Arch.Core;
using DCL.ECSComponents;
using DCL.Interaction.PlayerOriginated.Components;
using DCL.Interaction.Utility;
using System.Collections.Generic;

namespace DCL.Interaction.PlayerOriginated.Utility
{
    public static class HoverFeedbackUtils
    {
        /// <summary>
        ///     Issues the hover leave for the entity hovered until now. The leave is not re-qualified by distance:
        ///     the ray of this frame points elsewhere, so a tight maxDistance would keep the hover open forever.
        /// </summary>
        public static void TryIssueLeaveHoverEventForPreviousEntity(in GlobalColliderSceneEntityInfo previousSceneEntityInfo, bool previousHoverEnterIssued)
        {
            if (!previousHoverEnterIssued)
                return;

            World world = previousSceneEntityInfo.EcsExecutor.World;

            // Entity died or PointerEvents component was removed, nothing to do
            if (!world.IsAlive(previousSceneEntityInfo.ColliderSceneEntityInfo.EntityReference) ||
                !world.TryGet(previousSceneEntityInfo.ColliderSceneEntityInfo.EntityReference, out PBPointerEvents? pbPointerEvents))
                return;

            AppendHoverInput(ref pbPointerEvents!, PointerEventType.PetHoverLeave);
        }

        private static void AppendHoverInput(ref PBPointerEvents pbPointerEvents, PointerEventType type)
        {
            for (var i = 0; i < pbPointerEvents.PointerEvents.Count; i++)
                pbPointerEvents.AppendPointerEventResultsIntent.AppendPointerInputIfQualified(type, pbPointerEvents.PointerEvents[i], i);
        }

        /// <summary>
        ///     Creating hover tooltips is completely separated from creating Event Results components
        ///     as it does not require information about raycast hit
        /// </summary>
        public static bool TryAppendHoverFeedback(IReadOnlyDictionary<InputAction, UnityEngine.InputSystem.InputAction> sdkInputActionsMap,
            in PBPointerEvents.Types.Entry pointerEventEntry, ref HoverFeedbackComponent hoverFeedbackComponent,
            bool anyButtonIsDown, bool buttonHasPressHint)
        {
            if (!pointerEventEntry.EventInfo.ShowFeedback)
                return false;

            if (!sdkInputActionsMap.TryGetValue(pointerEventEntry.EventInfo.Button, out UnityEngine.InputSystem.InputAction unityInputAction))
                return false;

            bool isPressed = pointerEventEntry.EventInfo.Button == InputAction.IaAny ? anyButtonIsDown : unityInputAction.IsPressed();

            // A button with both hints swaps from the press one to the release one while it is held.
            // A button with a release hint only has nothing to swap with, so the hint is always shown.
            bool isShown = pointerEventEntry.EventType switch
                           {
                               PointerEventType.PetDown => !isPressed,
                               PointerEventType.PetUp => isPressed || !buttonHasPressHint,
                               _ => false,
                           };

            if (!isShown)
                return false;

            hoverFeedbackComponent.Add(new HoverFeedbackComponent.Tooltip(pointerEventEntry.EventInfo.HoverText, unityInputAction));
            return true;
        }
    }
}
