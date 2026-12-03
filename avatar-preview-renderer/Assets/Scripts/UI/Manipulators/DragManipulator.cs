using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UI.Manipulators
{
    /// <summary>
    /// Reports a drag once per scheduler tick, as the distance moved since the last tick in panel
    /// heights, so the same gesture covers the same share of the view on any screen, scale or input
    /// device.
    /// </summary>
    public class DragManipulator : PointerManipulator
    {
        private readonly Action<Vector2, float> _dragged;
        private readonly Action<bool> _activeChanged;

        private bool active;
        private Vector2 _pendingDelta;

        /// <param name="activeChanged">
        /// Raised true when a drag starts and false when it ends, for callers reflecting the drag
        /// elsewhere - a cursor, say. Fires off the same activation filter the drag itself uses.
        /// </param>
        public DragManipulator(Action<Vector2, float> dragged, MouseButton activatorButton = MouseButton.LeftMouse,
            Action<bool> activeChanged = null)
        {
            _dragged = dragged;
            _activeChanged = activeChanged;

            activators.Add(new ManipulatorActivationFilter
            {
                button = activatorButton
            });
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(OnPointerDown);
            target.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            target.RegisterCallback<PointerUpEvent>(OnPointerUp);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<PointerDownEvent>(OnPointerDown);
            target.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
            target.UnregisterCallback<PointerUpEvent>(OnPointerUp);
        }

        private void OnPointerDown(PointerDownEvent evt)
        {
            if (!CanStartManipulation(evt))
                return;

            active = true;
            _pendingDelta = Vector2.zero;
            target.CapturePointer(evt.pointerId);
            _activeChanged?.Invoke(true);

            target.schedule.Execute(OnUpdate).Until(() => !active);
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (!active)
                return;

            // Pointer moves outpace the scheduler draining this - a 1000Hz mouse fires ~16 per frame at
            // 60fps, a trackpad one or two - so every move is summed, or most of a fast mouse's travel
            // would be thrown away.
            _pendingDelta += (Vector2)evt.deltaPosition;
            evt.StopPropagation();
        }

        private void OnPointerUp(PointerUpEvent evt)
        {
            if (!active || !CanStopManipulation(evt))
                return;

            active = false;
            target.ReleasePointer(evt.pointerId);
            _activeChanged?.Invoke(false);

            evt.StopPropagation();
        }

        private void OnUpdate(TimerState ts)
        {
            // UI Toolkit deltas are in panel points, and the panel settings scale with the screen, so a
            // point is not a pixel. Dividing by the panel height cancels that; points are square, so the
            // same divisor suits both axes.
            var panelHeight = target.panel?.visualTree.layout.height ?? 0f;
            var delta = panelHeight > 0f ? _pendingDelta / panelHeight : Vector2.zero;
            _pendingDelta = Vector2.zero;

            _dragged(delta, ts.deltaTime / 1000f);
        }
    }
}
