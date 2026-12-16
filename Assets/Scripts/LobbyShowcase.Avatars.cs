using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using System.Collections.Generic;

// Lobby hangar drones: mapping roster members onto pads, applying their poses and aim,
// the Customize preview (hat, face, gun form, turning) and building or returning avatar models. Local presentation only.
public sealed partial class LobbyShowcase
{
    private void Inspect(int index)
    {
        if (index < 0 || index >= slots.Length) return;
        if (room == null || !room.Active || MenuDialog.IsOpen || room.State.countdown >= 0 || stageReleased) return;
        int actor = slots[index].actor;
        if (actor < 0 && NetworkSession.RoomCode != null)
        {
            RoomInviteDialog.Open(NetworkSession.RoomCode);
            return;
        }
        foreach (LobbyRoom.Member member in room.StageState.members)
        {
            if (member.actor != actor || !member.registered) continue;
            bool bot = LobbyRoom.IsBot(member);
            // Player card: face and cap pictures with their names, the shared profile facts (XP, career,
            // main gun, Outbreak record in co-op; Member.card), matches played together on this device,
            // then small ADD FRIEND / MUTE / REMOVE actions. A fill bot's card has its looks only: it joins when the match starts.
            string state = (bot ? "FILL BOT  ·  " : member.host ? "HOST  ·  " : "") + "LEVEL " + member.level + (member.host || bot ? "" : member.ready ? "  ·  READY" : "  ·  WAITING") +
                           (member.team >= 0 && member.team <= 1 ? "  ·  " + Manager.TeamNames[member.team] : "");
            var modal = MenuDialog.Open(TextRules.Escape(member.name), state, "CLOSE", UITheme.ButtonStyle.Secondary, null, null, null, 560f);
            var looks = UITheme.NewRect("Cosmetics", modal.Content);
            UITheme.Columns(looks.gameObject, UITheme.Space3);
            UITheme.Size(looks, 150f);
            CosmeticTile(looks, CosmeticIcons.Face(member.face), "FACE", Faces.Name(member.face));
            CosmeticTile(looks, CosmeticIcons.Hat(member.hat), "CAP", Hats.Name(member.hat));
            PlayerCard card = bot ? null : PlayerCardRules.Decode(member.card);
            bool other = member.actor != room.LocalActor && !bot;
            if (card != null) CardFacts(modal.Content, card, member.level, room.Setup != null && room.Setup.coop);
            int together = other ? Data.PlayedWith(member.name) : 0;
            if (together > 0)
                CardLine(modal.Content, "PLAYED TOGETHER  ·  " + together + (together == 1 ? " MATCH" : " MATCHES"), UITheme.MutedText, UITheme.MenuCaptionSize);
            if (other)
            {
                var actions = UITheme.NewRect("Actions", modal.Content);
                UITheme.Columns(actions.gameObject, UITheme.Space2);
                UITheme.Size(actions, 44f);
                if (card != null && card.Tag.Length > 0 && Friends.Available) FriendButton(actions, card.Tag);
                UITheme.NewButton(actions, room.IsMuted(member) ? "UNMUTE CHAT" : "MUTE CHAT", UITheme.ButtonStyle.Secondary, () =>
                {
                    room.ToggleMute(member);
                    modal.Close();
                }, 17, 44f);
                if (room.CanManage)
                    UITheme.NewButton(actions, "REMOVE PLAYER", UITheme.ButtonStyle.Danger, () => LobbySocialDialog.ConfirmRemoveMember(room, member, modal), UITheme.MenuBodySize, 44f);
            }
            break;
        }
    }

    private void RemapVisibleActors(LobbyRoom.Roster state, int first, int visible)
    {
        // Keep a surviving actor's existing model, pad, callsign and transform when
        // earlier members leave. Reordering roster indices must not respawn the squad.
        System.Array.Clear(remapUsed, 0, remapUsed.Length);
        System.Array.Clear(remappedSlots, 0, remappedSlots.Length);
        void Assign(int destination, int source)
        {
            remapUsed[source] = true;
            remappedSlots[destination] = slots[source];
            remappedPlates[destination] = nameplates[source];
            remappedCallsigns[destination] = callsigns[source];
        }
        for (int i = 0; i < visible && first + i < state.members.Length; i++)
        {
            int actor = state.members[first + i].actor;
            for (int j = 0; j < slots.Length; j++)
                if (!remapUsed[j] && slots[j].actor == actor)
                {
                    Assign(i, j);
                    break;
                }
        }
        for (int i = 0; i < slots.Length; i++)
        {
            if (remappedSlots[i] != null) continue;
            for (int j = 0; j < slots.Length; j++)
                if (!remapUsed[j])
                {
                    Assign(i, j);
                    break;
                }
        }
        System.Array.Copy(remappedSlots, slots, slots.Length);
        System.Array.Copy(remappedPlates, nameplates, slots.Length);
        System.Array.Copy(remappedCallsigns, callsigns, slots.Length);
    }

    public void Refresh(LobbyRoom.Roster state, int first, int capacity)
    {
        if (!hasStage || state == null) return;
        bool samePage = previousFirst == first;
        if (!samePage)
        {
            if (cameraLeading) FinishCameraLead();
            ResetPoseInput();
            ClearDisplayTracers();
        }
        previousFirst = first;
        int occupied = Mathf.Max(0, state.members.Length - first);
        int newCount = LobbyPresentationRules.HangarPads(LobbyShowcaseRules.SlotsOnPage(first, capacity), occupied, immersive);
        count = newCount; // Fit after all visible slots have been updated.
        if (samePage) RemapVisibleActors(state, first, count);
        int localSlot = -1;
        if (immersive)
            for (int i = 0; i < count && first + i < state.members.Length; i++)
                if (state.members[first + i].actor == room.LocalActor)
                {
                    localSlot = i;
                    break;
                }
        // Team modes stand each side together (BLUE left, RED right) instead of centring the local drone.
        bool teamSides = false;
        for (int i = 0; i < teamKeys.Length; i++)
        {
            LobbyRoom.Member member = i < count && first + i < state.members.Length ? state.members[first + i] : null;
            teamKeys[i] = member != null && member.registered && member.team >= 0 && member.team <= 1 ? member.team : 2;
            if (teamKeys[i] < 2) teamSides = immersive;
        }
        // The full stage has room for three side by side. A lone rear pilot
        // would sit behind the front pair and its own plate. Keep the compact
        // strip's label lanes and the larger squads' staggered rows.
        bool twoRows = LobbyShowcaseRules.TwoRows(count) && !(immersive && count == 3);
        rowsActive = twoRows && immersive;
        rowLayout = twoRows;
        if (twoRows)
        {
            for (int f = 0; f < rowOffsets.Length; f++)
                rowOffsets[f] = f < count ? LobbyShowcaseRules.RowOffset(f, count) : 0f;
            if (teamSides)
            {
                int second = LobbyShowcaseRules.RowStart(1, count);
                for (int i = 0; i < count; i++)
                {
                    int f = LobbyShowcaseRules.RowFormation(LobbyShowcaseRules.TeamFormationIndex(i, count, teamKeys), count);
                    if (LobbyShowcaseRules.FormationRow(f, count) == 1)
                        rowOffsets[f] = LobbyShowcaseRules.TeamBackOffset(f - second, teamKeys[i] == 0);
                }
            }
        }
        // Release any previous physical slot first; otherwise moving the local player
        // to an earlier index could build a clone while the original is still leased.
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].borrowed && (i >= count || first + i >= state.members.Length || state.members[first + i].actor != room.LocalActor))
                ClearAvatar(slots[i]);
        localVisible = false;
        bool localRebound = false;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            bool visible = i < count;
            slot.pad.gameObject.SetActive(visible);
            nameplates[i].gameObject.SetActive(visible);
            if (!visible)
            {
                bool gone = samePage && !slot.pendingArrival && slot.actor >= 0 && slot.avatar != null &&
                            System.Array.FindIndex(state.members, entry => entry.actor == slot.actor) < 0;
                if (gone && !GameSettings.ReducedMotion)
                {
                    BeginDeparture(slot);
                    slot.local = false;
                    slot.pad.gameObject.SetActive(true);
                }
                else
                    ClearAvatar(slot);
                continue;
            }
            int index = first + i;
            LobbyRoom.Member member = index < state.members.Length ? state.members[index] : null;
            bool front = member != null && member.actor == room.LocalActor && immersive && count > 1 && !teamSides && !twoRows;
            int formation;
            if (twoRows)
                formation = LobbyShowcaseRules.RowFormation(teamSides ? LobbyShowcaseRules.TeamFormationIndex(i, count, teamKeys)
                                                                      : LobbyShowcaseRules.LocalFirstRank(i, count, localSlot), count);
            else
                formation = teamSides ? LobbyShowcaseRules.TeamFormationIndex(i, count, teamKeys) : LobbyShowcaseRules.FormationIndex(i, count, localSlot);
            slot.formation = formation;
            slot.row = twoRows ? LobbyShowcaseRules.FormationRow(formation, count) : 0;
            float x = twoRows ? LobbyShowcaseRules.RowSlotX(formation, count, LobbyShowcaseRules.RowGap, rowOffsets)
                              : LobbyShowcaseRules.SlotX(formation, count, Spacing);
            float depth = twoRows ? slot.row * LobbyShowcaseRules.BackRowDepth(count) : immersive ? LobbyShowcaseRules.FormationDepth(formation, count, front) : 0f;
            slot.home = new Vector3(x, RootHeight, depth);
            if (!slot.homeReady)
            {
                slot.displayHome = slot.home;
                slot.homeReady = true;
            }
            slot.pad.localPosition = new Vector3(slot.displayHome.x, 0, slot.displayHome.z);
            slot.pad.localScale = member == null ? Vector3.one * .70f : Vector3.one;
            if (member == null || !member.registered)
            {
                // Animate a vacant pad only when the old actor actually left this roster,
                // not when paging or reordering. Never allocate an extra preview model.
                bool gone = samePage && !slot.pendingArrival && slot.actor >= 0 && slot.avatar != null &&
                            System.Array.FindIndex(state.members, entry => entry.actor == slot.actor) < 0;
                if (gone && !GameSettings.ReducedMotion)
                {
                    BeginDeparture(slot);
                    slot.local = false;
                }
                else if (slot.actor >= 0)
                    ClearAvatar(slot);
                nameplates[i].interactable = member == null && state.countdown < 0 && !state.deploying;
                slot.team = -1;
                SetPlate(slot, callsigns[i], member == null ? "OPEN BAY" : "CONNECTING", UITheme.MutedText, false,
                         member == null ? "INVITE" : null, UITheme.Border, "");
                slot.plateAccent.color = UITheme.Border;
                UpdatePad(slot, UITheme.Border, UITheme.Border);
                continue;
            }
            if (slot.departingAt >= 0) ClearAvatar(slot);
            bool local = member.actor == room.LocalActor;
            if (local) localVisible = true;
            nameplates[i].interactable = state.countdown < 0 && !state.deploying;
            // The host deploys instead of readying up, so its plate carries HOST and no ready state.
            bool team = member.team >= 0 && member.team < Manager.TeamColors.Length;
            slot.team = team ? member.team : -1;
            SetPlate(slot, callsigns[i], TextRules.Truncate(member.name, 18), local ? UITheme.AccentText : UITheme.TextColor, member.host,
                     member.host ? null : LobbyRoom.IsBot(member) ? "BOT" : member.ready ? "READY" : "WAITING", member.ready && !LobbyRoom.IsBot(member) ? UITheme.Success : UITheme.Border,
                     local ? "YOU" : "LV " + member.level);
            slot.plateAccent.color = team ? Manager.TeamColors[member.team] : local ? UITheme.Accent
                                                                                   : UITheme.Border;
            Color desiredColor = member.team >= 0 && member.team < Manager.TeamColors.Length ? Manager.TeamColors[member.team] : local && sharedScene ? PlayerCap.LogoColor
                                                                                                                                                      : PlayerCap.ColorFor(member.actor);
            int hat = local ? (previewing && previewHat >= 0 ? previewHat : GameSettings.Hat) : member.hat;
            int face = local ? (previewing && previewFace >= 0 ? previewFace : GameSettings.Face) : member.face;
            bool lockedHat = previewing && local && previewHatLocked;
            bool lockedFace = previewing && local && previewFaceLocked;
            bool remeasure = slot.actor != member.actor || slot.avatar == null || slot.hat != hat || slot.face != face ||
                             slot.hatLocked != lockedHat || slot.faceLocked != lockedFace;
            bool newArrival = slot.actor != member.actor || slot.avatar == null;
            if (newArrival)
            {
                if (slot.pendingArrival) SetPendingArrival(slot, false, false);
                BindAvatar(slot, member, local, desiredColor);
                if (local) localRebound = true;
            }
            else if (slot.color != desiredColor || slot.teamMode != (member.team >= 0))
                Recolor(slot, desiredColor, member.team >= 0);
            if (slot.hat != hat || slot.hatLocked != lockedHat)
            {
                if (slot.cap != null)
                {
                    slot.cap.gameObject.SetActive(false);
                    Destroy(slot.cap.gameObject);
                }
                slot.cap = PlayerCap.Attach(slot.head, slot.color, false, hat);
                slot.hat = hat;
                slot.hatLocked = lockedHat;
                if (slot.cap != null)
                {
                    if (lockedHat) slot.cap.ShowLocked();
                    SetLayer(slot.cap.transform);
                }
            }
            if (slot.face != face || slot.faceLocked != lockedFace)
            {
                slot.shell.SetFace(face, lockedFace);
                slot.face = face;
                slot.faceLocked = lockedFace;
                SetLayer(slot.body);
            }
            if (member.ready != slot.ready)
            {
                if (member.ready) slot.shell.Celebrate(.9f);
                slot.ready = member.ready;
            }
            ApplyMemberPose(slot, member);
            float scale = immersive ? LobbyShowcaseRules.FormationScale(local && !rowsActive, count) : 1f;
            if (newArrival)
            {
                slot.visualScale = scale;
                slot.avatar.localScale = Vector3.one * scale;
            }
            if (Mathf.Abs(slot.targetScale - scale) > .001f)
            {
                slot.targetScale = scale;
                remeasure = true;
            }
            slot.aim = new Vector2(member.aimX, member.aimY) / LobbyShowcaseRules.AimSteps;
            if (newArrival)
            {
                slot.shownAim = slot.aim;
                slot.shownAimVelocity = Vector2.zero;
            }
            if (remeasure || !slot.fitValid) Measure(slot);
            if (newArrival && samePage && framed && !local && !previewing && !GameSettings.ReducedMotion && state.countdown < 0 && !state.deploying)
                SetPendingArrival(slot, true);
            UpdatePad(slot, (slot.ready ? UITheme.Success : UITheme.Accent) * .75f, slot.ready ? UITheme.Success : UITheme.Accent);
        }
        CompactFormation();
        if (previewing && localRebound)
        {
            PreviewWeaponForm(previewGun);
            PreviewFaceReaction(previewMood);
        }
        SyncLaunchClock(state);
        if (launchCaption != null)
        {
            launchCaption.gameObject.SetActive(launchCount >= 0);
            launchCaption.text = launchCount >= 3 ? "03  /  ENGINE IGNITION" : launchCount == 2 ? "02  /  LIFT-OFF"
                                                                                                : "01  /  FULL THRUST";
        }
        Frame();
        if (gateLight != null) Paint(gateLight, state.countdown >= 0 ? UITheme.Success : outbreak ? UITheme.Warning
                                                                                                  : UITheme.Accent,
                                     true);
        visualDirty = true;
    }

    private void SyncLaunchClock(LobbyRoom.Roster state)
    {
        launchCount = state.countdown;
        if (activeLaunchSerial != state.countdownSerial || (state.countdown < 0 && deploymentAt >= 0f))
        {
            activeLaunchSerial = state.countdownSerial;
            deploymentAt = -1;
            launchSoundPlayed = false;
            launchEnginePlayed = false;
            if (engineAudio != null) engineAudio.Stop();
            if (blastAudio != null) blastAudio.Stop();
            foreach (var slot in slots) SetLaunchEffects(slot, 0f, 0f);
            visualDirty = true;
        }
        if (state.countdown >= 0)
        {
            float elapsed = LobbyPresentationRules.CountdownElapsed(state.countdown, state.countdownRemainingMs);
            float start = Time.unscaledTime - elapsed;
            deploymentAt = deploymentAt < 0 ? start : Mathf.Min(deploymentAt, start);
        }
    }

    private static void SeedPose(Slot slot, LobbyRoom.Member member)
    {
        slot.poseRevision = member.poseRevision;
        slot.jumpRevision = member.jumpRevision;
        slot.fireRevision = member.fireRevision;
        slot.cheerRevision = member.cheerRevision;
        slot.stanceRevision = member.stanceRevision;
    }

    private void ApplyMemberPose(Slot slot, LobbyRoom.Member member)
    {
        int fired = member.fireRevision - slot.fireRevision;
        int changes = LobbyShowcaseRules.PoseChanges(slot.jumpRevision, slot.fireRevision, slot.cheerRevision,
                                                     member.jumpRevision, member.fireRevision, member.cheerRevision);
        bool pending = slot.local && predictedActor == slot.actor && Time.unscaledTime < predictedCrouchUntil &&
                       member.stanceRevision < predictedStanceRevision;
        if (!pending)
        {
            if (slot.crouched != member.crouched)
            {
                visualDirty = true;
                if (slot.local) GetComponent<LobbyRoomUI>()?.SetCrouchLabel(member.crouched);
            }
            slot.crouched = member.crouched;
            if (slot.local) predictedCrouchUntil = 0f;
        }
        SeedPose(slot, member);
        if (slot.local || slot.pendingArrival || slot.departingAt >= 0f || slot.avatar == null || !slot.avatar.gameObject.activeInHierarchy) return;
        if ((changes & 1) != 0) PlayPose(slot, LobbyShowcaseRules.Jump);
        if ((changes & 2) != 0)
        {
            // Fire actions are bounded (ActionInterval), so a repeat soon after the last one, or
            // several at once, means the trigger is held: keep firing at the gun's rate until the
            // repeats stop. A single tap stays a single shot.
            float now = Time.unscaledTime;
            bool replaying = now < slot.autoFireUntil;
            if (fired > 1 || now - slot.fireSeenAt <= LobbyShowcaseRules.HeldFireWindow) slot.autoFireUntil = now + LobbyShowcaseRules.HeldFireWindow;
            slot.fireSeenAt = now;
            // While the held replay runs it owns the rhythm; a repeat only keeps it going.
            Gun held = HeldForm(slot);
            if (!replaying || held == null || now - slot.shotAt >= LobbyShowcaseRules.ShotInterval(held.fireRate)) PlayPose(slot, LobbyShowcaseRules.Fire);
        }
        if ((changes & 4) != 0) PlayPose(slot, LobbyShowcaseRules.Cheer);
    }

    public void RefreshPose(LobbyRoom.Roster state)
    {
        RefreshAim(state);
        foreach (Slot slot in slots)
        {
            if (slot == null || slot.actor < 0) continue;
            foreach (var member in state.members)
                if (member.actor == slot.actor)
                {
                    ApplyMemberPose(slot, member);
                    break;
                }
        }
    }

    public void RefreshAim(LobbyRoom.Roster state)
    {
        SyncLaunchClock(state);
        foreach (Slot slot in slots)
        {
            if (slot == null || slot.actor < 0) continue;
            foreach (var member in state.members)
                if (member.actor == slot.actor)
                {
                    Vector2 next = new Vector2(member.aimX, member.aimY) / LobbyShowcaseRules.AimSteps;
                    if (slot.aim != next)
                    {
                        slot.aim = next;
                        visualDirty = true;
                    }
                    break;
                }
        }
    }

    public void BeginCosmeticPreview(RawImage output, bool docked = false)
    {
        if (previewing || (output == null && !docked)) return;
        if (stageReleased || room == null || !room.Active) return;
        previewing = true;
        dockedPreview = docked;
        previewOutput = output;
        normalAspect = aspect;
        previewFrameLocked = false;
        // Only the local drone is visible in the close-up. Existing avatars are retained.
        previewHat = previewFace = previewGun = -1;
        previewHatLocked = previewFaceLocked = false;
        previewMood = FaceMood.Normal;
        previewYaw = 0;
        inspectionPart = 0;
        if (!dockedPreview) framed = false;
        SetAspect(normalAspect);
        Refresh(room.StageState, Mathf.Max(0, previousFirst), room.Capacity);
        PreviewWeaponForm(-1);
    }

    public void PreviewCosmetic(bool hat, int id, bool locked = false)
    {
        if (!previewing || room == null || stageReleased) return;
        int nextHat = hat && id >= 0 ? id : GameSettings.Hat, nextFace = !hat && id >= 0 ? id : GameSettings.Face;
        bool nextHatLocked = hat && locked, nextFaceLocked = !hat && locked;
        if (nextHat == previewHat && nextFace == previewFace && nextHatLocked == previewHatLocked && nextFaceLocked == previewFaceLocked) return;
        previewHat = nextHat;
        previewFace = nextFace;
        previewHatLocked = nextHatLocked;
        previewFaceLocked = nextFaceLocked;
        Refresh(room.StageState, Mathf.Max(0, previousFirst), room.Capacity);
        foreach (Slot slot in slots)
            if (slot.local && slot.avatar != null)
            {
                slot.shell?.PreviewReaction(previewMood);
            }
        visualDirty = true;
    }

    internal void PreviewWeaponForm(int index)
    {
        if (!previewing || stageReleased) return;
        previewGun = index;
        var weapon = Resources.Load<GameObject>("Player")?.GetComponent<Weapon>();
        if (weapon == null || weapon.loadout == null || weapon.loadout.Length == 0) return;
        int pick = index >= 0 && index < weapon.loadout.Length ? index : weapon.PreferredStartingSlot;
        if (pick < 0 || pick >= weapon.loadout.Length) return;
        Gun form = weapon.loadout[pick];
        if (form == null || form.prefab == null) return;
        foreach (Slot slot in slots)
        {
            if (!slot.local || slot.avatar == null || slot.gun == null || (slot.shownForm == form && slot.satellites != null)) continue;
            if (slot.borrowed)
            {
                if (slot.satellites != null)
                {
                    slot.satellites.ResetDisplayShot();
                    slot.satellites.demoShots = slot.previousDemoShots;
                }
                if (MenuScenery.PreviewLobbyWeapon(this, index, out DroneHands hands, out GunSatellites satellites))
                {
                    slot.hands = hands;
                    slot.satellites = satellites;
                    slot.shownForm = satellites != null ? satellites.DisplayForm : form;
                    slot.recoil = 0f;
                    slot.tracePending = false;
                    nextLocalShot = 0f;
                    if (satellites != null)
                    {
                        slot.previousDemoShots = satellites.demoShots;
                        satellites.demoShots = false;
                        satellites.SetColor(slot.color);
                    }
                    hands?.SetColor(slot.color);
                    SetLayer(slot.avatar);
                    Measure(slot);
                }
                else if (slot.satellites != null)
                    slot.satellites.demoShots = false;
            }
            else
            {
                SetFallbackWeapon(slot, form);
                SetLayer(slot.avatar);
                Measure(slot);
            }
        }
        Frame();
        visualDirty = true;
    }

    private void SetFallbackWeapon(Slot slot, Gun form)
    {
        if (slot.borrowed || slot.gun == null || form == null || form.prefab == null) return;
        if (slot.shownForm != form || slot.weaponModel == null)
        {
            if (slot.shownForm != null && slot.weaponCache.TryGetValue(slot.shownForm, out var previous))
                previous.SetActive(false);
            if (!slot.weaponCache.TryGetValue(form, out var preview))
            {
                GameObject model = Instantiate(form.prefab, slot.gun, false);
                if (sharedScene)
                {
                    model.transform.localPosition = Vector3.zero;
                    model.transform.localRotation = Quaternion.identity;
                    model.transform.localScale = Vector3.one;
                }
                GunModel.Build(model, form);
                foreach (Sway sway in model.GetComponentsInChildren<Sway>(true)) sway.enabled = false;
                foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                foreach (LineRenderer line in model.GetComponentsInChildren<LineRenderer>(true)) line.enabled = false;
                preview = new PreviewWeapon { model = model, hands = DroneHands.AttachToDisplay(slot.avatar, model, slot.color),
                                              satellites = GunSatellites.AttachToDisplay(slot.avatar, model, form, slot.color) };
                preview.satellites.demoShots = false;
                slot.weaponCache.Add(form, preview);
            }
            slot.weaponModel = preview.model;
            slot.hands = preview.hands;
            slot.satellites = preview.satellites;
            slot.shownForm = form;
            preview.SetActive(true);
            slot.fitValid = false;
        }
        slot.hands?.SetColor(slot.color);
        if (slot.satellites != null)
        {
            slot.satellites.demoShots = false;
            slot.satellites.SetColor(slot.color);
        }
    }

    internal void PreviewFaceReaction(FaceMood mood)
    {
        if (!previewing) return;
        previewMood = mood;
        foreach (Slot slot in slots)
            if (slot.local && slot.shell != null) slot.shell.PreviewReaction(mood);
        visualDirty = true;
    }

    internal void PreviewFire()
    {
        if (!previewing) return;
        foreach (Slot slot in slots)
            if (slot.local && slot.satellites != null)
            {
                slot.satellites.PlayPreviewBurst();
                slot.shotAt = Time.unscaledTime;
                slot.recoil = LobbyShowcaseRules.RecoilDegrees;
            }
        visualDirty = true;
    }

    internal void StopPreviewFire()
    {
        if (!previewing) return;
        foreach (Slot slot in slots)
            if (slot.local)
            {
                slot.satellites?.ResetDisplayShot();
                slot.shotAt = -100f;
                if (slot.flash != null) slot.flash.enabled = false;
            }
        visualDirty = true;
    }

    internal void InspectCosmetic(int part)
    {
        if (!previewing || inspectionPart == part) return;
        inspectionPart = part;
        Frame();
        visualDirty = true;
    }

    internal void TurnCosmetic(float degrees)
    {
        if (!previewing || Mathf.Abs(degrees) < .001f) return;
        previewYaw = Mathf.Repeat(previewYaw + degrees, 360f);
        visualDirty = true;
    }

    // The docked Customize panel's right edge, as a share of the screen width.
    internal void SetDockedPreviewLeft(float edge)
    {
        if (Mathf.Abs(edge - dockedPreviewLeft) < .005f) return;
        dockedPreviewLeft = edge;
        if (!dockedPreview) return;
        Frame();
        visualDirty = true;
    }

    internal void SetCosmeticPreviewLayout(RawImage output, bool docked)
    {
        if (!previewing || stageReleased || dockedPreview == docked) return;
        if (previewOutput != null) previewOutput.texture = null;
        dockedPreview = docked;
        previewOutput = docked ? null : output;
        framed = false;
        previewFrameLocked = false;
        SetAspect(normalAspect);
        Frame();
        visualDirty = true;
    }

    public void EndCosmeticPreview()
    {
        if (!previewing) return;
        if (previewOutput != null) previewOutput.texture = null;
        if (stageReleased)
        {
            previewOutput = null;
            previewing = dockedPreview = false;
            return;
        }
        if (room != null && room.Active)
        {
            PreviewCosmetic(true, -1);
            PreviewWeaponForm(-1);
            PreviewFaceReaction(FaceMood.Normal);
        }
        foreach (Slot slot in slots)
            if (slot.local)
            {
                slot.satellites?.ResetDisplayShot();
                slot.shotAt = slot.jumpAt = slot.cheerAt = -100f;
                slot.recoil = 0f;
                slot.tracePending = false;
                if (slot.flash != null) slot.flash.enabled = false;
            }
        previewOutput = null;
        previewing = false;
        dockedPreview = false;
        previewFrameLocked = false;
        previewHat = previewFace = previewGun = -1;
        previewHatLocked = previewFaceLocked = false;
        previewYaw = 0;
        inspectionPart = 0;
        framed = false;
        foreach (Slot slot in slots)
            if (slot.avatar != null && slot.actor >= 0 && slot.pad.gameObject.activeSelf)
            {
                slot.avatar.gameObject.SetActive(true);
                slot.fitValid = false;
            }
        SetAspect(normalAspect);
        if (room != null && room.Active) Refresh(room.StageState, Mathf.Max(0, previousFirst), room.Capacity);
    }

    private void BindAvatar(Slot slot, LobbyRoom.Member member, bool local, Color color)
    {
        if (slot.borrowed || (local && sharedScene && slot.avatar != null))
        {
            if (slot.borrowed)
                ReturnBorrowedAvatar(slot);
            else
            {
                slot.avatar.gameObject.SetActive(false);
                Destroy(slot.avatar.gameObject);
                slot.avatar = null;
                slot.weaponCache.Clear();
                slot.shownForm = null;
                slot.weaponModel = null;
                slot.hatLocked = slot.faceLocked = false;
            }
        }
        if (slot.avatar == null)
        {
            BuildAvatar(slot, member, local, color);
            avatarBuilds++;
            return;
        }
        avatarReuses++;
        slot.actor = member.actor;
        slot.local = local;
        slot.arrived = Time.unscaledTime;
        slot.departingAt = -1;
        slot.ready = member.ready;
        slot.crouched = member.crouched;
        slot.crouch = member.crouched ? 1 : 0;
        slot.appliedStance = -1;
        SeedPose(slot, member);
        slot.jumpAt = slot.shotAt = slot.cheerAt = slot.fireSeenAt = -100;
        slot.autoFireUntil = -1;
        slot.recoil = 0f;
        slot.avatar.localScale = Vector3.one;
        slot.avatar.localPosition = slot.home;
        slot.avatar.localRotation = avatarAngle;
        slot.body.localPosition = slot.bodyPosition;
        slot.body.localScale = slot.bodyScale;
        slot.body.localRotation = slot.bodyRotation;
        slot.head.localPosition = slot.headPosition;
        slot.head.localScale = slot.headScale;
        if (slot.gun != null)
        {
            slot.gun.localPosition = slot.gunPosition;
            slot.gun.localRotation = slot.gunRotation;
        }
        if (slot.flash != null) slot.flash.enabled = false;
        slot.satellites?.ResetDisplayShot();
        slot.shell.ResetDisplayReaction();
        Recolor(slot, color, member.team >= 0);
        SetFallbackWeapon(slot, displayForm);
        slot.avatar.gameObject.SetActive(true);
    }

    private static void Recolor(Slot slot, Color color, bool teamMode)
    {
        if (slot.color == color && slot.teamMode == teamMode) return;
        slot.color = color;
        slot.teamMode = teamMode;
        slot.shell.SetColor(color, teamMode);
        if (slot.cap != null) slot.cap.SetColor(color);
        if (slot.hands != null) slot.hands.SetColor(color);
        if (slot.satellites != null) slot.satellites.SetColor(color);
        if (slot.flash != null) slot.flash.startColor = slot.flash.endColor = color;
    }

    private void BuildAvatar(Slot slot, LobbyRoom.Member member, bool local, Color color)
    {
        slot.actor = member.actor;
        slot.departingAt = -1;
        slot.local = local;
        slot.color = color;
        slot.teamMode = member.team >= 0;
        slot.arrived = Time.unscaledTime;
        slot.ready = false;
        slot.crouched = member.crouched;
        slot.crouch = member.crouched ? 1 : 0;
        slot.appliedStance = -1f;
        SeedPose(slot, member); // don't replay old actions when changing pages
        slot.jumpAt = slot.shotAt = slot.cheerAt = slot.fireSeenAt = -100;
        slot.autoFireUntil = -1;
        slot.recoil = 0f;
        slot.avatar = new GameObject("Display drone " + member.actor).transform;
        slot.avatar.SetParent(rig, false);
        slot.avatar.localPosition = slot.home;
        slot.avatar.localRotation = avatarAngle;
        if (local && sharedScene && MenuScenery.TryBorrowLobbyDrone(this, slot.avatar, out slot.body, out slot.head, out slot.gun, out slot.shell, out slot.hands, out slot.satellites))
        {
            slot.borrowed = true;
            slot.displayHome = slot.avatar.localPosition;
            slot.homeReady = true;
            slot.arrived = Time.unscaledTime - ArrivalDuration;
            slot.cap = slot.head.GetComponentInChildren<PlayerCap>();
            slot.hat = slot.cap != null ? slot.cap.Hat : -1;
            slot.face = -1; // Apply the authoritative face through the regular refresh path.
            slot.bodyPosition = slot.body.localPosition;
            slot.bodyScale = slot.body.localScale;
            slot.bodyRotation = slot.body.localRotation;
            slot.headPosition = slot.head.localPosition;
            slot.headScale = slot.head.localScale;
            if (slot.gun != null)
            {
                slot.gunPosition = slot.gun.localPosition;
                slot.gunRotation = slot.gun.localRotation;
            }
            if (slot.satellites != null)
            {
                slot.previousDemoShots = slot.satellites.demoShots;
                slot.satellites.demoShots = false;
            }
            slot.shell.SetColor(color, slot.teamMode);
            if (slot.cap != null) slot.cap.SetColor(color);
            if (slot.hands != null) slot.hands.SetColor(color);
            if (slot.satellites != null) slot.satellites.SetColor(color);
            slot.flash = null;
            slot.shownForm = slot.satellites != null ? slot.satellites.DisplayForm : displayForm;
            SetLayer(slot.avatar);
            return;
        }
        slot.body = Primitive(PrimitiveType.Capsule, "Standing shell", slot.avatar);
        slot.body.localPosition = new Vector3(0, -.34f, 0);
        slot.body.localScale = new Vector3(1, .61387f, 1);
        slot.head = Primitive(PrimitiveType.Sphere, "Head", slot.body);
        slot.head.localPosition = new Vector3(0, 1.4498f, 0);
        slot.head.localScale = new Vector3(.70853f, 1.1542f, .70853f);
        slot.shell = DroneBody.Dress(slot.body, slot.head, slot.color, member.team >= 0, false, member.face);
        slot.shell.showSparks = false;
        slot.face = member.face;
        slot.cap = PlayerCap.Attach(slot.head, slot.color, false, member.hat);
        slot.hat = member.hat;
        slot.bodyPosition = slot.body.localPosition;
        slot.bodyScale = slot.body.localScale;
        slot.bodyRotation = slot.body.localRotation;
        slot.headPosition = slot.head.localPosition;
        slot.headScale = slot.head.localScale;

        if (displayForm != null && displayForm.prefab != null)
        {
            slot.gun = new GameObject("Display weapon").transform;
            slot.gun.SetParent(slot.avatar, false);
            slot.gun.localPosition = weaponOffset;
            slot.gun.localRotation = weaponAngle;
            slot.gun.localScale = weaponScale;
            slot.gunPosition = slot.gun.localPosition;
            slot.gunRotation = slot.gun.localRotation;
            SetFallbackWeapon(slot, displayForm);

            // A short, strictly local decorative beam; no Weapon, projectile, collision or damage.
            var fx = new GameObject("Display pulse", typeof(LineRenderer));
            fx.transform.SetParent(slot.gun, false);
            slot.flash = fx.GetComponent<LineRenderer>();
            slot.flash.sharedMaterial = DroneBody.GlowMaterial;
            slot.flash.useWorldSpace = false;
            slot.flash.positionCount = 2;
            slot.flash.SetPosition(0, new Vector3(0, 0, .75f));
            slot.flash.SetPosition(1, new Vector3(0, 0, 1.65f));
            slot.flash.startWidth = .045f;
            slot.flash.endWidth = .008f;
            slot.flash.startColor = slot.flash.endColor = slot.color;
            slot.flash.shadowCastingMode = ShadowCastingMode.Off;
            slot.flash.enabled = false;
        }
        SetLayer(slot.avatar);
    }

    private void ReturnBorrowedAvatar(Slot slot)
    {
        if (!slot.borrowed) return;
        slot.borrowed = false;
        // Loading a map over the menu destroys the borrowed drone with it. Rebuilding its cap or gun
        // from here would leave them behind in the map, so only drop the references.
        if (MenuScenery.MenuTearingDown)
        {
            slot.avatar = slot.body = slot.head = slot.gun = null;
            slot.shell = null;
            slot.cap = null;
            slot.hands = null;
            slot.satellites = null;
            slot.flash = null;
            slot.hat = slot.face = -1;
            slot.hatLocked = slot.faceLocked = false;
            slot.weaponModel = null;
            slot.shownForm = null;
            slot.weaponCache.Clear();
            return;
        }
        if (slot.body != null)
        {
            slot.body.localPosition = slot.bodyPosition;
            slot.body.localRotation = slot.bodyRotation;
            slot.body.localScale = slot.bodyScale;
        }
        if (slot.head != null)
        {
            slot.head.localPosition = slot.headPosition;
            slot.head.localScale = slot.headScale;
            if (slot.cap == null || slot.cap.Hat != GameSettings.Hat || slot.hatLocked)
            {
                if (slot.cap != null)
                {
                    slot.cap.gameObject.SetActive(false);
                    Destroy(slot.cap.gameObject);
                }
                slot.cap = PlayerCap.Attach(slot.head, PlayerCap.LogoColor, false, GameSettings.Hat);
            }
            if (slot.cap != null) slot.cap.SetColor(PlayerCap.LogoColor);
        }
        if (slot.shell != null)
        {
            slot.shell.SetThrust(0f, 0f, reset: true);
            slot.shell.SetColor(PlayerCap.LogoColor, false);
            slot.shell.SetFace(GameSettings.Face);
            slot.shell.ResetDisplayReaction();
        }
        if (slot.gun != null)
        {
            slot.gun.localPosition = slot.gunPosition;
            slot.gun.localRotation = slot.gunRotation;
        }
        if (slot.hands != null) slot.hands.SetColor(PlayerCap.LogoColor);
        if (slot.satellites != null)
        {
            slot.satellites.ResetDisplayShot();
            slot.satellites.SetColor(PlayerCap.LogoColor);
            slot.satellites.demoShots = slot.previousDemoShots;
        }
        // Restore the chosen form even when the stage is torn down before a modal's OnDestroy.
        if (MenuScenery.PreviewLobbyWeapon(this, -1, out DroneHands restoredHands, out GunSatellites restoredSatellites))
        {
            restoredHands?.SetColor(PlayerCap.LogoColor);
            if (restoredSatellites != null) restoredSatellites.SetColor(PlayerCap.LogoColor);
        }
        MenuScenery.ReturnLobbyDrone(this);
        if (slot.avatar != null)
        {
            slot.avatar.gameObject.SetActive(false);
            Destroy(slot.avatar.gameObject);
        }
        slot.avatar = slot.body = slot.head = slot.gun = null;
        slot.shell = null;
        slot.cap = null;
        slot.hands = null;
        slot.satellites = null;
        slot.flash = null;
        slot.hat = slot.face = -1;
        slot.hatLocked = slot.faceLocked = false;
        slot.weaponModel = null;
        slot.shownForm = null;
        slot.weaponCache.Clear();
    }

    private void ClearAvatar(Slot slot)
    {
        SetLaunchEffects(slot, 0f, 0f);
        slot.shell?.SetThrust(0f, 0f, reset: true);
        if (slot.local)
        {
            ResetPoseInput();
            ClearDisplayTracers();
            predictedCrouchUntil = 0f;
            nextLocalShot = 0f;
        }
        slot.tracePending = false;
        if (slot.borrowed) ReturnBorrowedAvatar(slot);
        // At most nine constructed models, owned by their physical pad. Hide instead of
        // destroying when paging or leaving. Rebind and recolor the exact same shell and gun.
        if (slot.avatar != null)
        {
            if (slot.flash != null) slot.flash.enabled = false;
            slot.satellites?.ResetDisplayShot();
            if (slot.avatar.gameObject.activeSelf) slot.avatar.gameObject.SetActive(false);
        }
        SetPendingArrival(slot, false, false);
        slot.actor = -1;
        slot.homeReady = false;
        slot.fitValid = false;
        slot.departingAt = -1;
        slot.local = slot.ready = slot.crouched = false;
    }

    // Nameplate content: the name, then left-aligned HOST / state badges and a muted detail (level or YOU).
    private void SetPlate(Slot slot, Text name, string label, Color color, bool host, string state, Color stateColor, string detail)
    {
        name.text = label;
        name.color = color;
        name.alignment = TextAnchor.MiddleLeft;
        float x = 8f, y = immersive ? 5f : 3f, h = immersive ? 16f : 14f;
        slot.hostBadge.gameObject.SetActive(host);
        if (host)
        {
            PlaceBadge(slot.hostBadge.rectTransform, x, y, 42f, h);
            x += 46f;
        }
        slot.stateBadge.gameObject.SetActive(state != null);
        if (state != null)
        {
            slot.stateText.text = state;
            slot.stateBadge.color = stateColor;
            slot.stateText.color = stateColor == UITheme.Border ? UITheme.TextColor : UITheme.AccentInk;
            float width = 12f + 8f * state.Length;
            PlaceBadge(slot.stateBadge.rectTransform, x, y, width, h);
            x += width + 4f;
        }
        slot.plateDetail.text = detail;
        slot.plateDetail.color = detail == "YOU" ? UITheme.AccentText : UITheme.MutedText;
        PlaceBadge(slot.plateDetail.rectTransform, x + 2f, y, 60f, h);
    }

    private static void PlaceBadge(RectTransform rect, float x, float y, float w, float h)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(w, h);
    }
    // XP towards the next level, the career strip, main gun, best streak and time played, and the
    // Outbreak record when the lobby is co-op
    private static void CardFacts(Transform parent, PlayerCard card, int level, bool coop)
    {
        int needed = ProfileData.XpToNextLevel(level);
        CardLine(parent, $"LEVEL {level}  ·  {card.Xp:N0} / {needed:N0} XP", UITheme.AccentText, UITheme.MenuCaptionSize);
        Image track = UITheme.NewImage("XP Bar", parent, UITheme.Track, 3f);
        UITheme.Size(track, 6f);
        Image fill = UITheme.NewImage("Fill", track.transform, UITheme.Accent, 3f);
        UITheme.Stretch(fill.rectTransform);
        fill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.02f, MenuRules.XpProgress(card.Xp, level)), 1f);

        LifetimeStats life = card.Stats;
        Text strip = CardLine(parent, $"MATCHES {life.matches}    WIN RATE {life.WinRate}    K/D {life.KillDeathRatio}    CAPSHOTS {life.capshots}",
            UITheme.TextColor, UITheme.MenuLabelSize, 30f);
        strip.resizeTextForBestFit = true;
        strip.resizeTextMinSize = 11;
        strip.resizeTextMaxSize = UITheme.MenuLabelSize;
        if (card.MainGun >= 0)
            CardLine(parent, $"MAIN GUN  ·  {WeaponMastery.Name(card.MainGun).ToUpperInvariant()}  ·  {card.MainGunKills:N0} KILLS", UITheme.TextColor,
                UITheme.MenuCaptionSize, 24f, FeedbackUI.WeaponIcon(WeaponMastery.Name(card.MainGun)));
        CardLine(parent, $"BEST STREAK {life.bestStreak}  ·  PLAYED {life.TimePlayed}", UITheme.MutedText, UITheme.MenuCaptionSize);
        if (coop)
            CardLine(parent, card.Extractions == 0 ? "OUTBREAK  ·  NO EXTRACTIONS YET"
                : $"OUTBREAK  ·  {card.Extractions} EXTRACTION{(card.Extractions == 1 ? "" : "S")}  ·  HARDEST {PlayerCardRules.DifficultyNames[Mathf.Max(0, card.Hardest)]}",
                UITheme.Success, UITheme.MenuCaptionSize);
    }

    // A centred line of the player card, with an optional icon before the text
    private static Text CardLine(Transform parent, string text, Color color, int size, float height = 20f, Sprite icon = null)
    {
        RectTransform row = UITheme.NewRect("Line", parent);
        UITheme.Size(row, height);
        Text label = UITheme.NewText("Text", row, size, color, TextAnchor.MiddleCenter);
        label.supportRichText = false;
        label.text = text;
        if (icon != null)
        {
            Image picture = UITheme.NewImage("Icon", row, Color.white, 0f);
            picture.sprite = icon;
            picture.preserveAspect = true;
            // Just left of the centred text
            UITheme.Place(picture.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-label.preferredWidth * 0.5f - 22f, 0f), new Vector2(32f, height));
        }
        return label;
    }

    // ADD FRIEND for a member who shared their friend tag; FRIENDS or REQUEST SENT when that's done
    private static void FriendButton(Transform parent, string tag)
    {
        bool friend = Friends.FriendList.Exists(e => string.Equals(e.Tag, tag, System.StringComparison.OrdinalIgnoreCase));
        bool sent = Friends.Outgoing.Exists(e => string.Equals(e.Tag, tag, System.StringComparison.OrdinalIgnoreCase));
        Button button = null;
        button = UITheme.NewButton(parent, friend ? "FRIENDS" : sent ? "REQUEST SENT" : "ADD FRIEND", UITheme.ButtonStyle.Secondary, () =>
        {
            button.interactable = false;
            Friends.Add(tag, problem =>
            {
                if (button == null) return;
                UITheme.SetLabel(button, problem == null ? "REQUEST SENT" : "COULDN'T SEND");
                button.interactable = problem != null;
            });
        }, 17, 44f);
        button.interactable = !friend && !sent;
    }

    private static void CosmeticTile(Transform parent, Sprite icon, string kind, string name)
    {
        Image tile = UITheme.NewImage(kind, parent, UITheme.Surface, UITheme.ControlRadius);
        Image picture = UITheme.NewImage("Icon", tile.transform, Color.white, 0f);
        picture.sprite = icon;
        picture.enabled = icon != null;
        picture.preserveAspect = true;
        picture.rectTransform.anchorMin = new Vector2(0f, .34f);
        picture.rectTransform.anchorMax = Vector2.one;
        picture.rectTransform.offsetMin = new Vector2(10f, 0f);
        picture.rectTransform.offsetMax = new Vector2(-10f, -8f);
        Text label = UITheme.NewText("Name", tile.transform, UITheme.MenuLabelSize, UITheme.TextColor, TextAnchor.MiddleCenter);
        label.supportRichText = false;
        label.text = kind + "  /  " + name;
        label.rectTransform.anchorMax = new Vector2(1f, .34f);
        label.rectTransform.offsetMin = new Vector2(6f, 4f);
        label.rectTransform.offsetMax = new Vector2(-6f, 0f);
    }
}
