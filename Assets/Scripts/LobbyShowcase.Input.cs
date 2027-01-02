using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using System.Collections.Generic;

// Local lobby hangar input: jump, crouch, emote and decorative fire requests (sent to the host
// through LobbyRoom), touch and mouse aim, and pointer inspection of drones. Runs on every peer for its own drone.
public sealed partial class LobbyShowcase
{
    private bool CanInteract => !EmoteWheel.IsOpen && CanEmote;

    private bool CanEmote => room != null && room.Active && room.LocalRegistered && localVisible &&
                                room.State.countdown < 0 && !room.State.deploying && image != null && StageVisible && !MenuDialog.IsOpen && !LobbyRoomUI.Typing && !GameInput.Blocked;

    internal bool LocalCrouched => LocalSlot()?.crouched ?? false;

    private Slot LocalSlot()
    {
        foreach (Slot slot in slots)
            if (slot != null && slot.local && slot.actor >= 0 && slot.avatar != null && !slot.pendingArrival) return slot;
        return null;
    }

    private float JumpTravel(Slot slot)
    {
        if (view == null || !slot.fitValid) return 1f;
        if (!GameSettings.ReducedMotion) return 1f; // live pose projection keeps jumps safely in frame
        // Fit the actual remaining headroom instead of reserving a full jump for every drone.
        Vector3 vertical = view.transform.InverseTransformDirection(rig.up);
        float topSlope = view.orthographic ? 0f : .98f * Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f);
        float room = float.PositiveInfinity;
        Bounds b = MotionEnvelope(slot, slot.fitBounds, false);
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = slot.displayHome + b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            Vector3 v = view.transform.InverseTransformPoint(rig.TransformPoint(p));
            float ceiling = view.orthographic ? view.orthographicSize * .98f : v.z * topSlope;
            float perUnit = vertical.y - vertical.z * topSlope;
            if (perUnit > .001f) room = Mathf.Min(room, (ceiling - v.y - .03f) / perUnit);
        }
        return LobbyShowcaseRules.JumpTravel(room);
    }

    private void PlayPose(Slot slot, int action)
    {
        if (slot == null || slot.avatar == null) return;
        float now = Time.unscaledTime;
        if (action == LobbyShowcaseRules.Jump)
        {
            slot.jumpTravel = JumpTravel(slot);
            slot.jumpAt = now;
        }
        else if (action == LobbyShowcaseRules.Cheer || LobbyShowcaseRules.IsEmote(action))
        {
            slot.emote = action == LobbyShowcaseRules.Cheer ? -1 : action - LobbyShowcaseRules.EmoteBase;
            // Your own plays before the host has counted it
            slot.emoteSeed = slot.actor * 31 + slot.cheerRevision + (slot.local ? 1 : 0);
            slot.cheerAt = now;
            slot.shell?.Celebrate(1.2f);
        }
        else if (action == LobbyShowcaseRules.Fire)
        {
            slot.shotAt = now;
            slot.recoil = LobbyShowcaseRules.RecoilDegrees;
            slot.satellites?.FireDisplayShot();
            slot.shell?.Celebrate(.35f);
            // Every drone's display shot draws its tracers; only your own plays the sound.
            slot.tracePending = true;
            if (slot.local)
            {
                if (slot.sounds == null) slot.sounds = slot.avatar.GetComponent<PlayerSounds>() ?? slot.avatar.gameObject.AddComponent<PlayerSounds>();
                Gun gun = HeldForm(slot);
                if (gun != null) slot.sounds.PlayShot(gun);
            }
        }
        visualDirty = true;
    }

    private Gun HeldForm(Slot slot) => (slot.satellites != null ? slot.satellites.DisplayForm : null) ?? slot.shownForm ?? displayForm;

    private void FireDisplayTracers(Slot slot)
    {
        Gun form = HeldForm(slot);
        LineRenderer muzzle = slot.satellites != null ? slot.satellites.DisplayMuzzle : null;
        if (form == null || muzzle == null || slot.gun == null) return;
        Vector3 start = muzzle.transform.position;
        int pellets = Mathf.Clamp(form.pellets, 1, stageBeams.Length);
        for (int i = 0; i < pellets; i++)
        {
            int index = nextStageBeam++ % stageBeams.Length;
            BeamFade beam = stageBeams[index];
            if (beam == null) continue;
            float angle = i * 2.39996f, spread = pellets > 1 ? .055f * Mathf.Sqrt(i / (float)pellets) : 0f;
            Vector3 direction = (slot.gun.forward + slot.gun.right * (Mathf.Cos(angle) * spread) + slot.gun.up * (Mathf.Sin(angle) * spread)).normalized;
            Weapon.StartTracer(beam, muzzle, form, start + direction * 5f, Weapon.TracerColor(slot.color), start);
            beam.enabled = false;
            stageBeamTimes[index] = Time.unscaledTime;
        }
    }

    private void ClearDisplayTracers()
    {
        foreach (BeamFade beam in stageBeams)
            if (beam != null) beam.Line.enabled = false;
    }

    // Set once the player has used an action, so the lobby can retire its key hint.
    internal static bool PoseUsed;

    internal void RequestLocalPose(int action)
    {
        if (!CanInteract) return;
        Slot slot = LocalSlot();
        if (slot == null) return;
        float now = Time.unscaledTime;
        bool inAir = now - slot.jumpAt < JumpDuration;
        if ((action == LobbyShowcaseRules.Jump || action == LobbyShowcaseRules.Crouch) && inAir) return;
        if (action == LobbyShowcaseRules.Fire)
        {
            if (now < nextLocalShot) return;
            Gun gun = HeldForm(slot);
            if (gun == null) return;
            nextLocalShot = now + LobbyShowcaseRules.ShotInterval(gun.fireRate);
            PlayPose(slot, action);
            room.RequestPose(action);
            PoseUsed = true;
            return;
        }
        bool stance = action == LobbyShowcaseRules.Jump || action == LobbyShowcaseRules.Crouch;
        bool nextStance = LobbyShowcaseRules.NextCrouch(slot.crouched, action);
        int expected = predictedActor == slot.actor && now < predictedCrouchUntil
                           ? Mathf.Max(predictedStanceRevision, slot.stanceRevision) + 1
                           : slot.stanceRevision + 1;
        if (!room.RequestPose(action)) return;
        if (stance)
        {
            predictedActor = slot.actor;
            predictedStanceRevision = expected;
            predictedCrouchUntil = now + .9f;
            slot.crouched = nextStance;
            GetComponent<LobbyRoomUI>()?.SetCrouchLabel(nextStance);
        }
        PlayPose(slot, action);
        PoseUsed = true;
    }

    private void PlayEmote(int gesture) => RequestLocalPose(LobbyShowcaseRules.EmoteBase + gesture);

    // The touch button, which has no key to hold
    internal void OpenEmoteWheel()
    {
        if (CanInteract) EmoteWheel.Open(image, PlayEmote);
    }

    private void Update()
    {
        if (!hasStage) return;
        EmoteWheel.Listen(image, PlayEmote, CanEmote && LocalSlot() != null);
        if (!CanInteract) ResetPoseInput();
        if (TryInspectPointer())
        {
            mouseFireCaptured = false;
            touchAimFinger = int.MinValue;
            localAim = Vector2.zero;
            if (room != null) room.RequestAim(0, 0);
            return;
        }
        if (CanInteract) UpdateTouchAim();
        Vector2 nextAim = CanInteract ? ReadAim() : Vector2.zero;
        if (nextAim != localAim) visualDirty = true;
        localAim = nextAim;
        if (room != null && room.Active) room.RequestAim(localAim.x, localAim.y);
        if (!CanInteract) return;
        Slot slot = LocalSlot();
        if (slot != null && predictedActor == slot.actor && predictedCrouchUntil > 0f && Time.unscaledTime >= predictedCrouchUntil)
        {
            predictedCrouchUntil = 0f;
            foreach (var member in room.State.members)
                if (member.actor == slot.actor)
                {
                    slot.crouched = member.crouched;
                    GetComponent<LobbyRoomUI>()?.SetCrouchLabel(slot.crouched);
                    visualDirty = true;
                    break;
                }
        }
        // Keyboard actions are independent of pointer position; fire must originate on the stage.
        if (TouchControls.UsingTouch)
        {
            mouseFireCaptured = false;
            // An up/cancel can be lost if the UI closes; verify a live touch remains.
            if (touchFirePointer != int.MinValue)
            {
                bool held = false;
                if (Touchscreen.current != null)
                    foreach (var finger in Touchscreen.current.touches)
                        if (finger.press.isPressed && finger.touchId.ReadValue() == touchFirePointer)
                        {
                            held = true;
                            break;
                        }
                if (held)
                    RequestLocalPose(LobbyShowcaseRules.Fire);
                else
                    touchFirePointer = touchFireEvent = int.MinValue;
            }
        }
        else
        {
            // A controller's A and B are the menus' submit and back here, so the drone jumps on Y
            // and crouches on X instead (LobbyPadJump / LobbyPadCrouch); keys keep the game binding.
            Gamepad pad = Gamepad.current;
            if ((GameInput.Pressed(GameInput.Jump) && !(pad != null && pad.buttonSouth.wasPressedThisFrame)) || LobbyPadJump(pad))
                RequestLocalPose(LobbyShowcaseRules.Jump);
            if ((GameInput.Pressed(GameInput.Crouch) && !(pad != null && pad.buttonEast.wasPressedThisFrame)) || LobbyPadCrouch(pad))
                RequestLocalPose(LobbyShowcaseRules.Crouch);
            var mouse = Mouse.current;
            if (MenuNavigation.UsingGamepad)
            {
                mouseFireCaptured = false;
                if (GameInput.Pressed(GameInput.Fire) || GameInput.Held(GameInput.Fire)) RequestLocalPose(LobbyShowcaseRules.Fire);
            }
            else
            {
                if (GameInput.Pressed(GameInput.Fire))
                    mouseFireCaptured = mouse != null && RectTransformUtility.RectangleContainsScreenPoint(aimRect, mouse.position.ReadValue()) && !PointerHitsUi(mouse.position.ReadValue());
                if (!GameInput.Held(GameInput.Fire) && !GameInput.Pressed(GameInput.Fire)) mouseFireCaptured = false;
                if (mouseFireCaptured && mouse != null && !PointerHitsUi(mouse.position.ReadValue()))
                    RequestLocalPose(LobbyShowcaseRules.Fire);
            }
        }
    }

    private static bool LobbyPadJump(Gamepad pad) => pad != null && pad.buttonNorth.wasPressedThisFrame;
    private static bool LobbyPadCrouch(Gamepad pad) => pad != null && pad.buttonWest.wasPressedThisFrame;

    internal void SetTouchFire(int pointer, Vector2 screenPoint, bool held)
    {
        if (!held)
        {
            if (touchFireEvent == pointer)
            {
                touchFireEvent = touchFirePointer = int.MinValue;
            }
            return;
        }
        if (!CanInteract || touchFirePointer != int.MinValue) return;
        touchFireEvent = pointer;
        // EventSystem pointer ids are not guaranteed to equal InputSystem touch ids.
        if (Touchscreen.current != null)
        {
            float best = float.PositiveInfinity;
            foreach (var finger in Touchscreen.current.touches)
            {
                if (!finger.press.isPressed) continue;
                float distance = (finger.position.ReadValue() - screenPoint).sqrMagnitude;
                if (distance < best)
                {
                    best = distance;
                    touchFirePointer = finger.touchId.ReadValue();
                }
            }
        }
        RequestLocalPose(LobbyShowcaseRules.Fire);
    }

    private void ResetPoseInput()
    {
        mouseFireCaptured = false;
        touchFirePointer = touchFireEvent = touchAimFinger = int.MinValue;
        touchAim = Vector2.zero;
        touchAimMoved = false;
    }

    private void UpdateTouchAim()
    {
        if (!TouchControls.UsingTouch || Touchscreen.current == null)
        {
            touchAimFinger = int.MinValue;
            touchAim = Vector2.zero;
            return;
        }
        bool found = false;
        foreach (var finger in Touchscreen.current.touches)
        {
            if (!finger.press.isPressed) continue;
            Vector2 point = finger.position.ReadValue();
            if (touchAimFinger == int.MinValue && finger.press.wasPressedThisFrame &&
                RectTransformUtility.RectangleContainsScreenPoint(aimRect, point) && !PointerHitsUi(point))
            {
                touchAimFinger = finger.touchId.ReadValue();
                touchAimStart = point;
                touchAimMoved = false;
            }
            if (finger.touchId.ReadValue() != touchAimFinger) continue;
            if ((point - touchAimStart).sqrMagnitude > 64f) touchAimMoved = true;
            Vector2 delta = finger.delta.ReadValue();
            float units = 180f / Mathf.Max(240f, Screen.height);
            touchAim.x = Mathf.Clamp(touchAim.x - delta.x * units / 55f, -1f, 1f);
            touchAim.y = Mathf.Clamp(touchAim.y + delta.y * units / 35f, -1f, 1f);
            found = true;
            break;
        }
        if (!found) touchAimFinger = int.MinValue;
    }

    // Raycast at the actual mouse/touch position. InputSystem's cached generic pointer can
    // refer to the mouse or previous frame when a finger first touches the screen.
    private bool PointerHitsUi(Vector2 position)
    {
        var events = UnityEngine.EventSystems.EventSystem.current;
        if (events == null) return false;
        if (pointerEvent == null || pointerSystem != events)
        {
            pointerSystem = events;
            pointerEvent = new UnityEngine.EventSystems.PointerEventData(events);
        }
        pointerEvent.Reset();
        pointerEvent.position = position;
        pointerHits.Clear();
        events.RaycastAll(pointerEvent, pointerHits);
        foreach (var hit in pointerHits)
            if (hit.module is GraphicRaycaster) return true;
        return false;
    }

    private bool TryInspectPointer()
    {
        if (room == null || !room.Active || MenuDialog.IsOpen || LoadingScreen.Visible || room.State.countdown >= 0 ||
            !StageVisible || MenuNavigation.UsingGamepad) return false;
        Vector2 position;
        var touch = Touchscreen.current;
        if (TouchControls.UsingTouch && touch != null)
        {
            if (touchAimFinger == int.MinValue || touchAimMoved) return false;
            bool released = false;
            position = Vector2.zero;
            foreach (var finger in touch.touches)
                if (finger.touchId.ReadValue() == touchAimFinger && finger.press.wasReleasedThisFrame)
                {
                    position = finger.position.ReadValue();
                    released = true;
                    break;
                }
            if (!released || (position - touchAimStart).sqrMagnitude > 64f) return false;
        }
        else if (!TouchControls.UsingTouch && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            position = Mouse.current.position.ReadValue();
        else
            return false;
        if (PointerHitsUi(position)) return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(inputRect, position, null, out Vector2 local)) return false;
        Rect rect = inputRect.rect;
        var uv = new Vector2((local.x - rect.xMin) / Mathf.Max(1, rect.width), (local.y - rect.yMin) / Mathf.Max(1, rect.height));
        if (!DisplayRegion.Contains(uv)) return false;
        Ray ray = view.ViewportPointToRay(new Vector3(uv.x, uv.y, 0));
        int nearest = -1;
        float best = float.PositiveInfinity;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            if (slot.actor < 0 || slot.pendingArrival || slot.departingAt >= 0f || slot.avatar == null || !slot.avatar.gameObject.activeInHierarchy) continue;
            fitRenderers.Clear();
            slot.avatar.GetComponentsInChildren<Renderer>(false, fitRenderers);
            foreach (Renderer renderer in fitRenderers)
            {
                if (renderer == null || !renderer.enabled || renderer.forceRenderingOff || !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer) || (slot.shell != null && slot.shell.IsJetEffect(renderer))) continue;
                string name = renderer.name;
                if (name.IndexOf("flash", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("spark", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("flame", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (!renderer.bounds.IntersectRay(ray)) continue;
                // Test local bounds of the actually displayed parts rather than the much
                // larger animated envelope. Select the frontmost hit, even if it is local.
                Transform t = renderer.transform;
                Ray localRay = new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformVector(ray.direction));
                if (!renderer.localBounds.IntersectRay(localRay, out float enter)) continue;
                float distance = Vector3.Dot(t.TransformPoint(localRay.GetPoint(enter)) - ray.origin, ray.direction);
                if (distance >= 0f && distance < best)
                {
                    best = distance;
                    nearest = i;
                }
            }
        }
        if (nearest < 0 || slots[nearest].local) return false;
        Inspect(nearest);
        return true;
    }

    private Vector2 ReadAim()
    {
        if (TouchControls.UsingTouch) return touchAim;
        if (MenuNavigation.UsingGamepad)
        {
            var stick = Gamepad.current != null ? Gamepad.current.rightStick.ReadValue() : Vector2.zero;
            return new Vector2(-stick.x, stick.y);
        }
        var mouse = Mouse.current;
        Slot slot = LocalSlot();
        if (mouse == null || TouchControls.UsingTouch || slot == null || slot.gun == null || view == null) return Vector2.zero;
        Ray ray;
        Vector2 point = mouse.position.ReadValue();
        if (direct)
            ray = view.ScreenPointToRay(point);
        else
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(inputRect, point, null, out Vector2 local)) return Vector2.zero;
            Rect rect = inputRect.rect;
            ray = view.ViewportPointToRay(new Vector3((local.x - rect.xMin) / Mathf.Max(1f, rect.width), (local.y - rect.yMin) / Mathf.Max(1f, rect.height), 0));
        }
        Quaternion rest = slot.gun.parent.rotation * slot.gunRotation;
        return MenuRules.PreviewAim(ray, view.transform.position, view.transform.forward, slot.gun.position, rest);
    }
}
