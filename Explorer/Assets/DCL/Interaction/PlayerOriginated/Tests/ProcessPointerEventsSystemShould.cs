using Arch.Core;
using CRDT;
using DCL.CharacterCamera;
using DCL.ECSComponents;
using DCL.Input;
using DCL.Interaction.PlayerOriginated.Components;
using DCL.Interaction.Systems;
using DCL.Interaction.Utility;
using NSubstitute;
using NUnit.Framework;
using SceneRunner.Scene;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using InputAction = DCL.ECSComponents.InputAction;
using PointerEventType = DCL.ECSComponents.PointerEventType;
using RaycastHit = UnityEngine.RaycastHit;

namespace DCL.Interaction.PlayerOriginated.Tests
{
    public class ProcessPointerEventsSystemShould : InputTestFixture
    {
        private const int TARGET_CRDT_ID = 640;

        private World world = null!;
        private World sceneWorld = null!;
        private Entity pipelineEntity;
        private Entity targetEntity;

        private GameObject cameraGo = null!;
        private GameObject targetGo = null!;
        private BoxCollider targetCollider = null!;

        private ProcessPointerEventsSystem system = null!;
        private Keyboard keyboard = null!;
        private UnityEngine.InputSystem.InputAction primaryAction = null!;
        private UnityEngine.InputSystem.InputAction secondaryAction = null!;

        [SetUp]
        public void SetUp()
        {
            base.Setup();

            world = World.Create();
            sceneWorld = World.Create();

            cameraGo = new GameObject("pointer-events-test-camera");
            world.Create(new CameraComponent(cameraGo.AddComponent<Camera>()));

            keyboard = InputSystem.AddDevice<Keyboard>();
            primaryAction = new UnityEngine.InputSystem.InputAction(binding: "<Keyboard>/e");
            primaryAction.Enable();
            secondaryAction = new UnityEngine.InputSystem.InputAction(binding: "<Keyboard>/f");
            secondaryAction.Enable();

            var actionsMap = new Dictionary<InputAction, UnityEngine.InputSystem.InputAction>
            {
                { InputAction.IaPrimary, primaryAction },
                { InputAction.IaSecondary, secondaryAction },
            };

            pipelineEntity = world.Create(
                new SyntheticPointerInput(),
                new PlayerOriginRaycastResultForSceneEntities(),
                new ProximityResultForSceneEntities(),
                new HoverStateComponent(),
                new HoverFeedbackComponent(4));

            targetGo = new GameObject("pointer-events-test-target")
                {
                    transform = { position = new Vector3(0f, 0f, 5f) },
                };

            targetCollider = targetGo.AddComponent<BoxCollider>();

            var targetPointerEvents = new PBPointerEvents
            {
                PointerEvents = { Entry(PointerEventType.PetDown, InputAction.IaPrimary, 10f) },
            };

            targetPointerEvents.AppendPointerEventResultsIntent.InitializeWithAlloc();
            targetEntity = sceneWorld.Create(targetPointerEvents, new CRDTEntity(TARGET_CRDT_ID));

            IEventSystem eventSystem = Substitute.For<IEventSystem>();
            eventSystem.IsPointerOverGameObject().Returns(false);

            // The entity hovered on the previous frame is resolved through the colliders cache, so the leave path
            // needs the cache to know the target's collider.
            IEntityCollidersGlobalCache collidersCache = Substitute.For<IEntityCollidersGlobalCache>();

            collidersCache.TryGetSceneEntity(Arg.Any<Collider>(), out Arg.Any<GlobalColliderSceneEntityInfo>())
                          .Returns(call =>
                           {
                               if (call.ArgAt<Collider>(0) != targetCollider)
                                   return false;

                               call[1] = TargetEntityInfo();
                               return true;
                           });

            system = new ProcessPointerEventsSystem(world, actionsMap, collidersCache, eventSystem);
            system.Initialize();
        }

        [TearDown]
        public void DisposeWorlds()
        {
            primaryAction.Disable();
            secondaryAction.Disable();
            Object.DestroyImmediate(cameraGo);
            Object.DestroyImmediate(targetGo);
            world.Dispose();
            sceneWorld.Dispose();
        }

        private static PBPointerEvents.Types.Entry Entry(PointerEventType eventType, InputAction button, float maxDistance) =>
            new ()
            {
                EventType = eventType,
                EventInfo = new PBPointerEvents.Types.Info
                {
                    Button = button,
                    MaxDistance = maxDistance,
                },
            };

        private GlobalColliderSceneEntityInfo TargetEntityInfo() =>
            new (new SceneEcsExecutor(sceneWorld),
                new ColliderSceneEntityInfo(targetEntity, new CRDTEntity(TARGET_CRDT_ID), ColliderLayer.ClPointer));

        private void DeclarePointerEvents(params PBPointerEvents.Types.Entry[] entries)
        {
            PBPointerEvents pointerEvents = sceneWorld.Get<PBPointerEvents>(targetEntity);
            pointerEvents.PointerEvents.Clear();

            foreach (PBPointerEvents.Types.Entry entry in entries)
                pointerEvents.PointerEvents.Add(entry);
        }

        private AppendPointerEventResultsIntent TargetIntent() =>
            sceneWorld.Get<PBPointerEvents>(targetEntity).AppendPointerEventResultsIntent;

        /// <summary>Points the pipeline ray at the target through a real raycast, so the hit carries a live collider. <paramref name="distance" /> overrides the hit distance the qualification reads.</summary>
        private void HoverTarget(float? distance = null)
        {
            Physics.SyncTransforms();

            var ray = new Ray(Vector3.zero, Vector3.forward);
            Assert.That(Physics.Raycast(ray, out RaycastHit hit, 100f), Is.True, "test precondition: the ray must hit the target collider");
            Assert.That(hit.collider, Is.EqualTo(targetCollider), "test precondition: the ray must hit the target collider");

            ref PlayerOriginRaycastResultForSceneEntities raycastResult = ref world.Get<PlayerOriginRaycastResultForSceneEntities>(pipelineEntity);
            raycastResult.SetRay(ray);
            raycastResult.SetupHit(hit, TargetEntityInfo(), distance ?? hit.distance, distance ?? hit.distance);
        }

        private void LookAway() =>
            world.Get<PlayerOriginRaycastResultForSceneEntities>(pipelineEntity).Reset();

        private void PostSyntheticPress(InputAction button)
        {
            world.Get<SyntheticPointerInput>(pipelineEntity) = new SyntheticPointerInput
            {
                AimPoint = targetGo.transform.position,
                PressButton = button,
                PostedAtFrame = UnityEngine.Time.frameCount,
            };
        }

        private void PostSyntheticPressTargeting(InputAction button, World targetWorld, Entity target)
        {
            world.Get<SyntheticPointerInput>(pipelineEntity) = new SyntheticPointerInput
            {
                AimPoint = targetGo.transform.position,
                PressButton = button,
                TargetWorld = targetWorld,
                TargetEntity = target,
                PostedAtFrame = UnityEngine.Time.frameCount,
            };
        }

        [Test]
        public void MergeAnUntargetedSyntheticEdgeIntoTheHoveredEntity()
        {
            HoverTarget();
            PostSyntheticPress(InputAction.IaPrimary);

            system.Update(0);

            Assert.That(TargetIntent().ValidInputActions,
                Is.EqualTo(new[] { (InputAction.IaPrimary, PointerEventType.PetDown) }),
                "the edge must land entity-bound on the hovered entity");
        }

        [Test]
        public void NotDuplicateASyntheticEdgeTheRealActionFiredTheSameFrame()
        {
            HoverTarget();
            Press(keyboard.eKey);
            Assert.That(primaryAction.WasPressedThisFrame(), Is.True, "test precondition: the real press must be visible this frame");
            PostSyntheticPress(InputAction.IaPrimary);

            system.Update(0);

            Assert.That(TargetIntent().ValidInputActions,
                Is.EqualTo(new[] { (InputAction.IaPrimary, PointerEventType.PetDown) }),
                "one real and one synthetic press of the same button must land as a single edge");
        }

        [Test]
        public void MergeASyntheticEdgeIntoTheEntityItNamed()
        {
            HoverTarget();
            PostSyntheticPressTargeting(InputAction.IaPrimary, sceneWorld, targetEntity);

            system.Update(0);

            Assert.That(TargetIntent().ValidInputActions,
                Is.EqualTo(new[] { (InputAction.IaPrimary, PointerEventType.PetDown) }),
                "the ray reached the entity the edge was promised to, so it must be delivered");
        }

        [Test]
        public void NotMergeASyntheticEdgeIntoAnEntityItDidNotName()
        {
            Entity otherEntity = sceneWorld.Create(new CRDTEntity(TARGET_CRDT_ID + 1));

            HoverTarget();
            PostSyntheticPressTargeting(InputAction.IaPrimary, sceneWorld, otherEntity);

            system.Update(0);

            Assert.That(TargetIntent().ValidInputActions, Is.Empty,
                "no button edge may reach an entity the post did not name");
        }

        [Test]
        public void StillIssueHoverEnterToTheEntityTheRayReached()
        {
            DeclarePointerEvents(
                Entry(PointerEventType.PetHoverEnter, InputAction.IaPointer, 100f),
                Entry(PointerEventType.PetDown, InputAction.IaPrimary, 10f));

            Entity otherEntity = sceneWorld.Create(new CRDTEntity(TARGET_CRDT_ID + 1));

            HoverTarget();
            PostSyntheticPressTargeting(InputAction.IaPrimary, sceneWorld, otherEntity);

            system.Update(0);

            Assert.That(TargetIntent().ValidIndicesCount(), Is.EqualTo(1),
                "the hover entry of the entity under the ray must still be appended");
        }

        [Test]
        public void NotMergeASyntheticEdgeWhoseTargetBelongsToAnotherWorld()
        {
            World otherWorld = World.Create();

            try
            {
                HoverTarget();
                PostSyntheticPressTargeting(InputAction.IaPrimary, otherWorld, targetEntity);

                system.Update(0);

                Assert.That(TargetIntent().ValidInputActions, Is.Empty,
                    "an entity of the same id in another world is not the named target");
            }
            finally
            {
                World.Destroy(otherWorld);
            }
        }

        /// <summary>The tight-range entry must be declared last: the qualification for button input follows the last entry iterated.</summary>
        [Test]
        public void IssueTheHoverLeaveWhenOnlyAnEarlierEntryQualified()
        {
            DeclarePointerEvents(
                Entry(PointerEventType.PetHoverEnter, InputAction.IaPointer, 100f),
                Entry(PointerEventType.PetHoverLeave, InputAction.IaPointer, 100f),
                Entry(PointerEventType.PetDown, InputAction.IaPrimary, 1f));

            HoverTarget();
            system.Update(0);

            AppendPointerEventResultsIntent afterEnter = TargetIntent();
            Assert.That(afterEnter.ValidIndicesCount(), Is.EqualTo(1), "the enter of the entry in range is issued");
            Assert.That(afterEnter.ValidIndexAt(0), Is.EqualTo(0));
            afterEnter.Clear();

            LookAway();
            system.Update(0);

            AppendPointerEventResultsIntent afterLeave = TargetIntent();
            Assert.That(afterLeave.ValidIndicesCount(), Is.EqualTo(1), "the leave completing that enter must follow");
            Assert.That(afterLeave.ValidIndexAt(0), Is.EqualTo(1));
        }

        [Test]
        public void IssueTheHoverLeaveWhenTheHoverLeftRangeBeforeTheRayMovedOn()
        {
            DeclarePointerEvents(
                Entry(PointerEventType.PetHoverEnter, InputAction.IaPointer, 10f),
                Entry(PointerEventType.PetHoverLeave, InputAction.IaPointer, 10f));

            HoverTarget();
            system.Update(0);
            Assert.That(TargetIntent().ValidIndicesCount(), Is.EqualTo(1), "test precondition: the enter is issued in range");
            TargetIntent().Clear();

            HoverTarget(distance: 50f);
            system.Update(0);
            Assert.That(TargetIntent().ValidIndicesCount(), Is.EqualTo(0), "the same entity is still hovered: no leave yet");

            LookAway();
            system.Update(0);

            AppendPointerEventResultsIntent afterLeave = TargetIntent();
            Assert.That(afterLeave.ValidIndicesCount(), Is.EqualTo(1), "the enter was issued, so the leave must follow");
            Assert.That(afterLeave.ValidIndexAt(0), Is.EqualTo(1));
        }

        [Test]
        public void NotIssueAHoverLeaveForAHoverThatNeverQualified()
        {
            DeclarePointerEvents(
                Entry(PointerEventType.PetHoverEnter, InputAction.IaPointer, 1f),
                Entry(PointerEventType.PetHoverLeave, InputAction.IaPointer, 1f));

            HoverTarget();
            system.Update(0);
            Assert.That(TargetIntent().ValidIndicesCount(), Is.EqualTo(0), "test precondition: out of range, so no enter");

            LookAway();
            system.Update(0);

            Assert.That(TargetIntent().ValidIndicesCount(), Is.EqualTo(0), "no enter was issued, so no leave may complete it");
        }

        [Test]
        public void NotIssueAHoverLeaveWhenOnlyAPressEntryQualified()
        {
            DeclarePointerEvents(
                Entry(PointerEventType.PetDown, InputAction.IaPrimary, 10f),
                Entry(PointerEventType.PetHoverEnter, InputAction.IaPointer, 1f),
                Entry(PointerEventType.PetHoverLeave, InputAction.IaPointer, 1f));

            HoverTarget();
            system.Update(0);
            Assert.That(TargetIntent().ValidIndicesCount(), Is.EqualTo(0), "test precondition: the hover entries are out of range, so no enter");

            LookAway();
            system.Update(0);

            Assert.That(TargetIntent().ValidIndicesCount(), Is.EqualTo(0), "a press entry in range opens no hover, so no leave may follow");
        }

        [Test]
        public void ShowTheHintOfEveryButton()
        {
            DeclarePointerEvents(
                HintEntry(PointerEventType.PetDown, InputAction.IaPrimary, "Buy"),
                HintEntry(PointerEventType.PetDown, InputAction.IaSecondary, "Sell"));

            HoverTarget();
            system.Update(0);

            Assert.That(HintTexts(), Is.EqualTo(new[] { "Buy", "Sell" }));
        }

        [Test]
        public void ShowAReleaseHintWhoseButtonHasNoPressHint()
        {
            DeclarePointerEvents(
                HintEntry(PointerEventType.PetDown, InputAction.IaPrimary, "Buy"),
                HintEntry(PointerEventType.PetUp, InputAction.IaSecondary, "Sell"));

            HoverTarget();
            system.Update(0);
            Assert.That(HintTexts(), Is.EqualTo(new[] { "Buy", "Sell" }));

            Press(keyboard.fKey);
            system.Update(0);
            Assert.That(HintTexts(), Is.EqualTo(new[] { "Buy", "Sell" }), "holding the button must keep its release hint");
        }

        [Test]
        public void SwapThePressHintForTheReleaseHintOfTheSameButtonWhileHeld([Values] bool releaseDeclaredFirst)
        {
            PBPointerEvents.Types.Entry press = HintEntry(PointerEventType.PetDown, InputAction.IaPrimary, "Grab");
            PBPointerEvents.Types.Entry release = HintEntry(PointerEventType.PetUp, InputAction.IaPrimary, "Drop");

            if (releaseDeclaredFirst)
                DeclarePointerEvents(release, press);
            else
                DeclarePointerEvents(press, release);

            HoverTarget();
            system.Update(0);
            Assert.That(HintTexts(), Is.EqualTo(new[] { "Grab" }));

            Press(keyboard.eKey);
            system.Update(0);
            Assert.That(HintTexts(), Is.EqualTo(new[] { "Drop" }));
        }

        [Test]
        public void ShowAReleaseHintWhenThePressEntryOfItsButtonShowsNone([Values] bool pressIsOutOfRange)
        {
            PBPointerEvents.Types.Entry press = HintEntry(PointerEventType.PetDown, InputAction.IaPrimary, "Grab");

            if (pressIsOutOfRange)
                press.EventInfo.MaxDistance = 1f;
            else
                press.EventInfo.ShowFeedback = false;

            DeclarePointerEvents(press, HintEntry(PointerEventType.PetUp, InputAction.IaPrimary, "Drop"));

            HoverTarget();
            system.Update(0);

            Assert.That(HintTexts(), Is.EqualTo(new[] { "Drop" }));
        }

        private static PBPointerEvents.Types.Entry HintEntry(PointerEventType eventType, InputAction button, string hoverText)
        {
            PBPointerEvents.Types.Entry entry = Entry(eventType, button, 10f);
            entry.EventInfo.HoverText = hoverText;
            return entry;
        }

        private List<string> HintTexts()
        {
            var texts = new List<string>();

            foreach (HoverFeedbackComponent.Tooltip tooltip in world.Get<HoverFeedbackComponent>(pipelineEntity).Tooltips)
                texts.Add(tooltip.Text);

            return texts;
        }
    }
}
