using Arch.Core;
using Arch.System;
using Arch.SystemGroups;
using Arch.SystemGroups.DefaultSystemGroups;
using DCL.CharacterCamera;
using DCL.Diagnostics;
using DCL.ECSComponents;
using DCL.Input;
using DCL.Interaction.PlayerOriginated.Components;
using DCL.Interaction.PlayerOriginated.Utility;
using DCL.Interaction.Raycast.Components;
using DCL.Interaction.Utility;
using ECS.Abstract;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DCL.Interaction.Systems
{
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    [UpdateAfter(typeof(PlayerOriginatedRaycastSystem))]
    [LogCategory(ReportCategory.INPUT)]
    public partial class ProcessPointerEventsSystem : BaseUnityLoopSystem
    {
        private readonly IEntityCollidersGlobalCache entityCollidersGlobalCache;
        private readonly IEventSystem eventSystem;
        private readonly IReadOnlyDictionary<InputAction, UnityEngine.InputSystem.InputAction> sdkInputActionsMap;
        private readonly QueryDescription highlightQuery = new QueryDescription().WithAll<HighlightComponent>();

        private SingleInstanceEntity playerCamera;

        internal ProcessPointerEventsSystem(World world,
            IReadOnlyDictionary<InputAction, UnityEngine.InputSystem.InputAction> sdkInputActionsMap,
            IEntityCollidersGlobalCache entityCollidersGlobalCache,
            IEventSystem eventSystem) : base(world)
        {
            this.sdkInputActionsMap = sdkInputActionsMap;
            this.entityCollidersGlobalCache = entityCollidersGlobalCache;

            this.eventSystem = eventSystem;
        }

        public override void Initialize()
        {
            playerCamera = World.CacheCamera();
        }

        protected override void Update(float t)
        {
            ProcessPointerEventsQuery(World!);
        }

        [Query]
        private void ProcessPointerEvents(ref PlayerOriginRaycastResultForSceneEntities raycastResultForSceneEntities,
            ref ProximityResultForSceneEntities proximityResultForSceneEntities,
            ref HoverFeedbackComponent hoverFeedbackComponent,
            ref HoverStateComponent hoverStateComponent,
            ref SyntheticPointerInput syntheticPointerInput)
        {
            // Synthetic instructions apply to exactly this frame: a post that survived from an earlier frame
            // (this system did not run since it was made) is discarded unread, and consuming the component
            // here guarantees a driver that stops re-posting leaves no residue.
            SyntheticPointerInput synthetic = syntheticPointerInput.IsPostedThisFrame ? syntheticPointerInput : default(SyntheticPointerInput);
            syntheticPointerInput = default(SyntheticPointerInput);

            // Process all PBPointerEvents components to see if any of them is qualified
            hoverFeedbackComponent.Clear();
            bool candidateForHoverLeaveIsValid = TryGetPreviousEntityInfo(in hoverStateComponent, out GlobalColliderSceneEntityInfo previousEntityInfo);

            bool previousHoverEnterIssued = hoverStateComponent.HoverEnterIssued;
            hoverStateComponent.Clear();

            if (
                TryGetInteractableEntity(
                    in raycastResultForSceneEntities,
                    in proximityResultForSceneEntities,
                    synthetic.AimPoint.HasValue,
                    out GlobalColliderSceneEntityInfo entityInfo,
                    out PBPointerEvents? pbPointerEvents,
                    out Collider? collider)
            )
            {
                bool newEntityIsSelected = NewEntityWasHovered(candidateForHoverLeaveIsValid, previousEntityInfo, entityInfo);

                // Signal to stop issuing hover leave event for the previous entity as it's equal to the current one
                if (candidateForHoverLeaveIsValid && newEntityIsSelected == false)
                    candidateForHoverLeaveIsValid = false;

                SetupPointerEvents(
                    entityInfo,
                    raycastResultForSceneEntities,
                    proximityResultForSceneEntities,
                    ref hoverFeedbackComponent,
                    pbPointerEvents,
                    newEntityIsSelected,
                    in synthetic,
                    out bool isAtDistance,
                    out bool hoverEntryAtDistance);

                hoverStateComponent.AssignCollider(collider, isAtDistance, hoverFeedbackComponent.ScreenPositionOverride == null);

                hoverStateComponent.HoverEnterIssued = newEntityIsSelected ? hoverEntryAtDistance : previousHoverEnterIssued;
            }

            if (candidateForHoverLeaveIsValid)
                ResetPreviousEntity(in proximityResultForSceneEntities, in previousEntityInfo, previousHoverEnterIssued);
        }

        private bool TryGetPreviousEntityInfo(in HoverStateComponent stateComponent, out GlobalColliderSceneEntityInfo globalColliderSceneEntityInfo)
        {
            if (!stateComponent.LastHitCollider) // collider was destroyed, nothing to do
            {
                globalColliderSceneEntityInfo = default(GlobalColliderSceneEntityInfo);
                return false;
            }

            return entityCollidersGlobalCache.TryGetSceneEntity(stateComponent.LastHitCollider!, out globalColliderSceneEntityInfo); // scene was destroyed, collider was returned to the pool, nothing to do
        }

        private bool TryGetInteractableEntity(in PlayerOriginRaycastResultForSceneEntities raycastResultForSceneEntities,
            in ProximityResultForSceneEntities proximityResultForSceneEntities,
            bool syntheticAim,
            out GlobalColliderSceneEntityInfo entityInfo,
            [NotNullWhen(true)] out PBPointerEvents? pbPointerEvents,
            [NotNullWhen(true)] out Collider? collider
        )
        {
            // Check cursor type first
            if (TryGetInteractableEntityFromCursor(
                    in raycastResultForSceneEntities,
                    syntheticAim,
                    out GlobalColliderSceneEntityInfo cursorEntityInfo,
                    out PBPointerEvents? cursorPointerEvents,
                    out Collider? cursorCollider))
            {
                entityInfo = cursorEntityInfo;
                pbPointerEvents = cursorPointerEvents;
                collider = cursorCollider;
                return true;
            }

            // Otherwise check proximity next
            if (TryGetInteractableEntityFromProximity(
                    in proximityResultForSceneEntities,
                    out GlobalColliderSceneEntityInfo proximityEntityInfo,
                    out PBPointerEvents? proximityPointerEvents,
                    out Collider? proximityCollider))
            {
                entityInfo = proximityEntityInfo;
                pbPointerEvents = proximityPointerEvents;
                collider = proximityCollider;
                return true;
            }

            entityInfo = default(GlobalColliderSceneEntityInfo);
            pbPointerEvents = null;
            collider = null;
            return false;
        }

        private bool TryGetInteractableEntityFromCursor(in PlayerOriginRaycastResultForSceneEntities raycastResultForSceneEntities,
            bool syntheticAim,
            out GlobalColliderSceneEntityInfo entityInfo,
            [NotNullWhen(true)] out PBPointerEvents? pbPointerEvents,
            [NotNullWhen(true)] out Collider? cursorCollider)
        {
            if (
                IsPointingOnEntity(in raycastResultForSceneEntities, syntheticAim, out GlobalColliderSceneEntityInfo pointedEntityInfo)
                && pointedEntityInfo.TryGetPointerEvents(out PBPointerEvents? foundPointerEvents)
                && HasCursorEvent(foundPointerEvents))
            {
                entityInfo = pointedEntityInfo;
                pbPointerEvents = foundPointerEvents;
                cursorCollider = raycastResultForSceneEntities.Collider;
                return true;
            }

            entityInfo = default(GlobalColliderSceneEntityInfo);
            pbPointerEvents = null;
            cursorCollider = null;
            return false;
        }

        private bool IsPointingOnEntity(in PlayerOriginRaycastResultForSceneEntities raycastResultForSceneEntities, bool syntheticAim, out GlobalColliderSceneEntityInfo entityInfo)
        {
            // A synthetic ray does not originate from the OS cursor, so UI under the cursor cannot occlude it
            bool canHover = syntheticAim || eventSystem.IsPointerOverGameObject() == false;
            entityInfo = raycastResultForSceneEntities.EntityInfo ?? default(GlobalColliderSceneEntityInfo);
            return raycastResultForSceneEntities.IsValidHit && canHover && raycastResultForSceneEntities.EntityInfo != null;
        }

        private static bool HasCursorEvent(PBPointerEvents pointerEvents)
        {
            int count = pointerEvents.PointerEvents.Count;

            for (int i = 0; i < count; i++)
                if (pointerEvents.PointerEvents[i].InteractionType == InteractionType.Cursor)
                    return true;

            return false;
        }

        private bool TryGetInteractableEntityFromProximity(in ProximityResultForSceneEntities proximityResultForSceneEntities,
            out GlobalColliderSceneEntityInfo entityInfo,
            [NotNullWhen(true)] out PBPointerEvents? pbPointerEvents,
            [NotNullWhen(true)] out Collider? cursorCollider)
        {
            if (
                proximityResultForSceneEntities.EntityInfo.HasValue
                && proximityResultForSceneEntities.EntityInfo.Value.TryGetPointerEvents(out PBPointerEvents? pointerEvents)
            )
            {
                entityInfo = proximityResultForSceneEntities.EntityInfo.Value;
                pbPointerEvents = pointerEvents;
                cursorCollider = proximityResultForSceneEntities.Collider!;
                return true;
            }

            entityInfo = default(GlobalColliderSceneEntityInfo);
            pbPointerEvents = null;
            cursorCollider = null;
            return false;
        }

        private void ResetPreviousEntity(
            in ProximityResultForSceneEntities proximityResultForSceneEntities,
            in GlobalColliderSceneEntityInfo previousEntityInfo,
            bool previousHoverEnterIssued
        )
        {
            ResetHighlightComponentQuery(previousEntityInfo.EcsExecutor.World);
            HoverFeedbackUtils.TryIssueLeaveHoverEventForPreviousEntity(in previousEntityInfo, previousHoverEnterIssued);
            ProximityFeedbackUtils.TryIssueProximityLeaveEventForPreviousEntity(in proximityResultForSceneEntities, in previousEntityInfo);
        }

        private void HighlightNewEntity(GlobalColliderSceneEntityInfo entityInfo, bool isAtDistance)
        {
            World world = entityInfo.EcsExecutor.World;
            Entity entityRef = entityInfo.ColliderSceneEntityInfo.EntityReference;
            int count = world.CountEntities(highlightQuery);

            if (count > 0)
                SetupHighlightComponentQuery(world, isAtDistance, entityRef);
            else
                world.Create(HighlightComponent.NewEntityHighlightComponent(isAtDistance, entityRef));
        }

        [Pure]
        private static bool NewEntityWasHovered(
            bool candidateForHoverLeaveIsValid,
            in GlobalColliderSceneEntityInfo previousEntityInfo,
            in GlobalColliderSceneEntityInfo entityInfo
        ) =>
            candidateForHoverLeaveIsValid == false
            || previousEntityInfo.IsSameEntity(entityInfo) == false;

        [Pure]
        private static PointerEventType GetEnterEventType(InteractionType interactionType) =>
            interactionType == InteractionType.Cursor ? PointerEventType.PetHoverEnter : PointerEventType.PetProximityEnter;

        [Query]
        private void SetupHighlightComponent([Data] bool isAtDistance, [Data] Entity nextEntityRef, ref HighlightComponent highlightComponent)
        {
            highlightComponent.Setup(isAtDistance, nextEntityRef);
        }

        [Query]
        private void ResetHighlightComponent(ref HighlightComponent highlightComponent)
        {
            highlightComponent.Reset();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetupPointerEvents(
            GlobalColliderSceneEntityInfo entityInfo,
            in PlayerOriginRaycastResultForSceneEntities raycastResultForSceneEntities,
            in ProximityResultForSceneEntities proximityResultForSceneEntities,
            ref HoverFeedbackComponent hoverFeedbackComponent,
            PBPointerEvents pbPointerEvents,
            bool newEntityIsSelected,
            in SyntheticPointerInput synthetic,
            out bool isAtDistance,
            out bool hoverEntryAtDistance
        )
        {
            isAtDistance = false;
            hoverEntryAtDistance = false;
            bool highlightEnabled = true;
            var anyInputInfo = sdkInputActionsMap.Values.GatherAnyInputInfo();

            if (synthetic.PressButton.HasValue || synthetic.ReleaseButton.HasValue)
                anyInputInfo = new InteractionInputUtils.AnyInputInfo(
                    anyInputInfo.AnyButtonWasPressedThisFrame || synthetic.PressButton.HasValue,
                    anyInputInfo.AnyButtonWasReleasedThisFrame || synthetic.ReleaseButton.HasValue,
                    anyInputInfo.AnyButtonIsPressed || synthetic.PressButton.HasValue);

            Vector2? screenPositionOverride = null;

            pbPointerEvents.AppendPointerEventResultsIntent.Initialize(raycastResultForSceneEntities.RaycastHit, raycastResultForSceneEntities.OriginRay);

            for (var i = 0; i < pbPointerEvents.PointerEvents!.Count; i++)
            {
                PBPointerEvents.Types.Entry pointerEvent = pbPointerEvents.PointerEvents[i]!;
                InteractionType interactionType = pointerEvent.InteractionType;
                PBPointerEvents.Types.Info info = pointerEvent.EventInfo!;
                bool isCursor = interactionType == InteractionType.Cursor;

                if (info is { HasShowFeedback: true, ShowFeedback: false }
                    or { HasShowHighlight: true, ShowHighlight: false })
                    highlightEnabled = false;

                info.PrepareDefaultValues();

                isAtDistance = IsQualifiedByDistance(in raycastResultForSceneEntities, in proximityResultForSceneEntities, pointerEvent);

                if (!isAtDistance) continue;

                // Only a hover entry in range opens a hover the leave has to close; a qualified press or release entry does not.
                if (pointerEvent.EventType is PointerEventType.PetHoverEnter or PointerEventType.PetHoverLeave)
                    hoverEntryAtDistance = true;

                if (newEntityIsSelected)
                    pbPointerEvents.AppendPointerEventResultsIntent.AppendPointerInputIfQualified(GetEnterEventType(interactionType), pointerEvent, i);

                if (!isCursor)
                    screenPositionOverride = GetColliderCenterScreenPosition(proximityResultForSceneEntities.Collider!);

                if (info.HasHoverText && !string.IsNullOrEmpty(info.HoverText))
                    HoverFeedbackUtils.TryAppendHoverFeedback(
                        sdkInputActionsMap,
                        pointerEvent,
                        ref hoverFeedbackComponent,
                        anyInputInfo.AnyButtonIsPressed,
                        pointerEvent.EventType == PointerEventType.PetUp
                        && HasPressHint(pbPointerEvents, info.Button, in raycastResultForSceneEntities, in proximityResultForSceneEntities));
            }

            hoverFeedbackComponent.ScreenPositionOverride = screenPositionOverride;

            if (highlightEnabled)
                HighlightNewEntity(entityInfo, isAtDistance);

            if (isAtDistance)
            {
                // Add all inputs that were pressed/unpressed this frame
                InteractionInputUtils.TryAppendButtonAction(sdkInputActionsMap, ref pbPointerEvents.AppendPointerEventResultsIntent);

                // The delivery rule gates only the button edge; hover and highlight follow the ray, as for real input.
                synthetic.DeliverableEdgesFor(entityInfo.EcsExecutor.World, entityInfo.ColliderSceneEntityInfo.EntityReference, sdkInputActionsMap,
                    out InputAction? syntheticPress, out InputAction? syntheticRelease);

                if (syntheticPress is { } pressed)
                    pbPointerEvents.AppendPointerEventResultsIntent.AddInputAction(pressed, PointerEventType.PetDown);

                if (syntheticRelease is { } released)
                    pbPointerEvents.AppendPointerEventResultsIntent.AddInputAction(released, PointerEventType.PetUp);
            }
        }

        private static bool IsQualifiedByDistance(
            in PlayerOriginRaycastResultForSceneEntities raycastResultForSceneEntities,
            in ProximityResultForSceneEntities proximityResultForSceneEntities,
            PBPointerEvents.Types.Entry pointerEvent
        ) =>
            pointerEvent.InteractionType == InteractionType.Cursor
                ? InteractionInputUtils.IsQualifiedByDistance(raycastResultForSceneEntities, pointerEvent.EventInfo)
                : InteractionInputUtils.IsQualifiedByDistance(proximityResultForSceneEntities, pointerEvent.EventInfo);

        /// <summary>
        ///     Whether an entry in range describes what pressing the button does
        /// </summary>
        private static bool HasPressHint(
            PBPointerEvents pbPointerEvents,
            InputAction button,
            in PlayerOriginRaycastResultForSceneEntities raycastResultForSceneEntities,
            in ProximityResultForSceneEntities proximityResultForSceneEntities
        )
        {
            for (var i = 0; i < pbPointerEvents.PointerEvents.Count; i++)
            {
                PBPointerEvents.Types.Entry pointerEvent = pbPointerEvents.PointerEvents[i];

                if (pointerEvent.EventType != PointerEventType.PetDown)
                    continue;

                PBPointerEvents.Types.Info info = pointerEvent.EventInfo;
                info.PrepareDefaultValues();

                if (info.Button == button
                    && info.ShowFeedback
                    && !string.IsNullOrEmpty(info.HoverText)
                    && IsQualifiedByDistance(in raycastResultForSceneEntities, in proximityResultForSceneEntities, pointerEvent))
                    return true;
            }

            return false;
        }

        private Vector2 GetColliderCenterScreenPosition(Collider collider)
        {
            CameraComponent cameraComponent = playerCamera.GetCameraComponent(World);
            Camera camera = cameraComponent.Camera;

            return camera.WorldToScreenPoint(collider.bounds.center);
        }
    }
}
