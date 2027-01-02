using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Fusion;

// XP and the message popup used for XP, level ups and match messages. Messages take turns in the
// popup by importance (PopupQueue): urgent ones at once, match information before XP, the newest XP
// replacing older XP, so one message never silently wipes out another that matters more. The popup
// sits on a dark announcement plate under the streak callouts: blue for XP and match information,
// gold for a level up (LEVEL UP over the new level), amber for urgent news. Tips (ShowTip) get a drawn
// icon on the left; any message too wide for the screen wraps, and each stays up long enough to read.
// A message less important than the local player's situation allows (HudAttention: XP, tips and minor
// notes in a fight, information while downed) is held back until it eases, or dropped once out of date.
public partial class Manager
{
    [Header("XP")]
    public int xpPerKill = 100;
    // On top of xpPerKill for a cap shot (headshot) kill
    public int xpCapshotBonus = 50;
    public int xpMatchComplete = 150;
    public int xpWin = 300;

    private Text xpPopup;
    private Coroutine xpPopupRoutine;
    private const string StuckWarning = "YOU'RE STUCK!";
    private float stuckUntil;
    private bool StuckExpired => Player.Local == null || Time.time >= stuckUntil || matchEnded;
    private CanvasGroup xpPopupGroup;
    // The popup's plate, a sibling drawn just behind it and sized to its text
    private RectTransform xpPlate;
    private Image xpPlateAccent;
    private const string LevelUpHeading = "LEVEL UP";
    private readonly PopupQueue popups = new PopupQueue();
    // Messages held back by HudAttention, oldest first, with when they arrived
    private readonly List<(PopupQueue.Popup popup, float since)> heldPopups = new List<(PopupQueue.Popup, float)>();
    // Each tip's illustration, by its text (the queue only carries text)
    private readonly Dictionary<string, Sprite> tipIcons = new Dictionary<string, Sprite>();
    private const float PopupIconSize = 40f, PopupIconGap = 12f, PopupMaxWidth = 560f, PhoneTipWidth = 760f;

    public static string UsernameWithLevel(ProfileData profile)
    {
        return $"{profile.username}  LVL {profile.level}";
    }

    // Returns whether the local player (or their team) won
    private bool AwardMatchXp()
    {
        if (IsCoop)
        {
            bool survived = OutbreakPhase == CoopPhase.Victory;
            RecordCoopRun();
            AwardXp(xpMatchComplete + (survived ? xpWin : 0), survived ? "OUTBREAK VICTORY" : "OUTBREAK COMPLETE");
            return survived;
        }
        if (IsTeamMode)
        {
            int myTeam = GetTeam(LocalActor);
            int winner = WinningTeam();
            bool teamWon = myTeam >= 0 && myTeam == winner;
            AwardXp(ProfileData.CompletionXp(xpMatchComplete, xpWin, teamWon, ActiveMatchSeconds),
                teamWon ? "VICTORY" : winner < 0 ? "DRAW" : "MATCH COMPLETE");
            return teamWon;
        }

        short myKills = (myind >= 0 && playerInfo.Count > myind) ? playerInfo[myind].kills : (short)0;
        short topKills = 0;
        foreach (PlayerInfo a in playerInfo)
        {
            if (a.kills > topKills) topKills = a.kills;
        }

        bool won = topKills > 0 && myKills == topKills;
        AwardXp(ProfileData.CompletionXp(xpMatchComplete, xpWin, won, ActiveMatchSeconds),
            won ? "VICTORY" : "MATCH COMPLETE");
        return won;
    }

    // Kill XP is already shown on the elimination line. Level ups still show in the popup.
    private bool PracticePvp => !IsCoop && Runner != null && NetworkSession.IsPractice(Runner);

    // Return the actual awarded amount so HUD and result totals use the same number.
    private int AwardXp(int amount, string reason, bool showAwardPopup = true)
    {
        amount = ProfileData.MatchXp(amount, PracticePvp);
        if (amount <= 0 || InRange) return 0;
        ProfileData profile = Launcher.myProfile;
        // Added up for the results screen, which fills the level bar with the whole match's XP
        xpGained += amount;
        int oldLevel = profile.level;
        int levelsGained = profile.AddXp(amount);
        Data.SaveProfile(profile);

        string message = showAwardPopup ? $"+{amount} XP  {reason}" : "";
        if (levelsGained > 0)
        {
            // The level up leads: LEVEL UP, the new level large, the award and any unlocked caps under it
            message = LevelUpText(profile.level, message, NewCosmeticsText(oldLevel, profile.level));
            // Let everyone update this player's level on the scoreboard
            RPC_LevelUp(levelsGained);
            // At the end of the match the fanfare plays as the results screen's level bar rolls over
            if (!matchEnded) FeedbackUI.LevelUp();
        }

        if (uiUsername != null) uiUsername.text = UsernameWithLevel(profile);
        // At the end of the match the results screen shows the XP instead
        if (!matchEnded && message.Length > 0) ShowMessage(message, levelsGained > 0 ? PopupQueue.Kind.Info : PopupQueue.Kind.Xp);
        return amount;
    }

    // The level-up popup text: LEVEL UP, the new level large, then the award and any unlocked caps (either may be empty/null)
    public static string LevelUpText(int level, string award, string hats)
    {
        string message = $"<color={FeedbackUI.CapshotColor}>{LevelUpHeading}</color>\n<size=44><b>{level}</b></size>\n<size=14><color={UITheme.Hex(UITheme.HudMuted)}>NEW LEVEL</color></size>";
        if (!string.IsNullOrEmpty(award)) message += "\n<size=18>" + award + "</size>";
        if (hats != null) message += $"\n<size=16><color={FeedbackUI.CapshotColor}>{hats}</color></size>";
        return message;
    }

    // "NEW CAP UNLOCKED: BEANIE" for the hats unlocked between these levels, or null if none were
    public static string NewHatsText(int oldLevel, int newLevel)
    {
        List<int> hats = Hats.UnlockedBetween(oldLevel, newLevel);
        if (hats.Count == 0) return null;
        string[] names = new string[hats.Count];
        for (int i = 0; i < names.Length; i++) names[i] = Hats.Name(hats[i]);
        return (hats.Count == 1 ? "NEW CAP UNLOCKED: " : "NEW CAPS UNLOCKED: ") + string.Join(", ", names);
    }

    public static string NewCosmeticsText(int oldLevel, int newLevel)
    {
        string hats = NewHatsText(oldLevel, newLevel);
        var names = new List<string>();
        foreach (int face in Faces.DisplayOrder())
            if (!Faces.IsExclusive(face) && Faces.UnlockLevel(face) > oldLevel && Faces.UnlockLevel(face) <= newLevel)
                names.Add(Faces.Name(face));
        for (int id = 1; id < GunFinishes.Count; id++)
        {
            if (GunFinishes.UnlockLevel(id) <= oldLevel || GunFinishes.UnlockLevel(id) > newLevel) continue;
            string finish = "NEW FINISH UNLOCKED: " + GunFinishes.Name(id);
            hats = hats == null ? finish : hats + "\n" + finish;
        }
        for (int id = 1; id < DroneSkins.Count; id++)
        {
            if (DroneSkins.UnlockLevel(id) <= oldLevel || DroneSkins.UnlockLevel(id) > newLevel) continue;
            string skin = "NEW DRONE SKIN UNLOCKED: " + DroneSkins.Name(id);
            hats = hats == null ? skin : hats + "\n" + skin;
        }
        for (int id = 1; id < HandStyles.Count; id++)
        {
            if (HandStyles.UnlockLevel(id) <= oldLevel || HandStyles.UnlockLevel(id) > newLevel) continue;
            string hands = "NEW HANDS UNLOCKED: " + HandStyles.Name(id);
            hats = hats == null ? hands : hats + "\n" + hands;
        }
        if (names.Count == 0) return hats;
        string faces = (names.Count == 1 ? "NEW FACE UNLOCKED: " : "NEW FACES UNLOCKED: ") + string.Join(", ", names);
        return hats == null ? faces : hats + "\n" + faces;
    }

    // Lets the host update this player's level on everyone's scoreboard
    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_LevelUp(int levels, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        PlayerStats stats;
        if (levels <= 0 || !Stats.TryGet(player, out stats)) return;
        stats.Level += levels;
        Stats.Set(player, stats);
    }

    private void CreateXpPopup()
    {
        xpPopup = BuildXpPopup(myKills, MatchCanvas, out xpPopupGroup, out xpPlate, out xpPlateAccent);
    }

    // The popup text and its plate, hidden. Static so the UI capture tool builds the same thing.
    public static Text BuildXpPopup(Text template, Transform parent, out CanvasGroup group, out RectTransform plate, out Image accent)
    {
        // Built at runtime from the existing Kills text so it matches the HUD font and style
        GameObject popupObject = Instantiate(template.gameObject, parent);
        popupObject.name = "XP Popup";

        Text popup = popupObject.GetComponent<Text>();
        // The Kills text it's copied from isn't drawn on the HUD any more (UITheme.StyleHud)
        popup.enabled = true;
        // Faded with a CanvasGroup so coloured words (like a team name) fade too
        group = popupObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        popup.supportRichText = true;
        popup.fontSize = 24;
        popup.alignment = TextAnchor.UpperCenter;
        popup.horizontalOverflow = HorizontalWrapMode.Overflow;
        popup.verticalOverflow = VerticalWrapMode.Overflow;

        // Below the streak callout, with room for level and unlock details.
        RectTransform rect = popupObject.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -FeedbackUI.CalloutBottom);
        rect.sizeDelta = new Vector2(600f, 84f);

        Image plateImage = UITheme.NewAnnounceCard("XP Plate", parent, UITheme.HudAccent);
        plate = plateImage.rectTransform;
        accent = plate.Find("Accent").GetComponent<Image>();
        UITheme.Place(plate, new Vector2(0.5f, 1f), rect.anchoredPosition, new Vector2(200f, 40f));
        plate.gameObject.SetActive(false);

        // A tip's illustration, left of the text (a child, so the popup's fade covers it)
        Image icon = UITheme.NewImage("Icon", popupObject.transform, UITheme.HudAccent, 0f);
        icon.preserveAspect = true;
        RectTransform iconRect = icon.rectTransform;
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(1f, 0.5f);
        iconRect.anchoredPosition = new Vector2(-PopupIconGap, 0f);
        iconRect.sizeDelta = new Vector2(PopupIconSize, PopupIconSize);
        icon.gameObject.SetActive(false);

        popupObject.SetActive(false);
        return popup;
    }

    // Shows a message in the popup: under the callouts and the screen's top inset, on a plate sized to the text
    public static void LayoutXpPopup(Text popup, RectTransform plate, Image accent, string message, PopupQueue.Kind kind, Sprite icon = null)
    {
        UITheme.SetFont(popup, message.Contains(LevelUpHeading) ? UITheme.FontRole.Display : UITheme.FontRole.Interface);
        popup.text = message;
        Transform iconChild = popup.transform.Find("Icon");
        Image iconImage = iconChild != null ? iconChild.GetComponent<Image>() : null;
        bool showIcon = icon != null && iconImage != null;
        float iconWidth = showIcon ? PopupIconSize + PopupIconGap : 0f;

        // One line if it fits; otherwise wrapped to the room the screen has
        RectTransform area = plate.parent as RectTransform;
        float room = area != null && area.rect.width > 0f ? area.rect.width - 64f - iconWidth : PopupMaxWidth;
        float maxWidth = Mathf.Max(200f, Mathf.Min(PhoneTip(kind) ? PhoneTipWidth : PopupMaxWidth, room));
        popup.horizontalOverflow = HorizontalWrapMode.Overflow;
        float width = popup.preferredWidth;
        bool wrap = width > maxWidth;
        popup.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
        popup.alignment = showIcon ? TextAnchor.UpperLeft : TextAnchor.UpperCenter;
        if (wrap) width = maxWidth;
        popup.rectTransform.sizeDelta = new Vector2(width, 84f);
        float height = popup.preferredHeight;
        popup.rectTransform.sizeDelta = new Vector2(width, Mathf.Max(height, showIcon ? PopupIconSize : 0f));
        if (iconImage != null)
        {
            iconImage.sprite = icon;
            iconImage.gameObject.SetActive(showIcon);
        }

        popup.rectTransform.anchoredPosition = new Vector2(iconWidth * 0.5f, 0f);
        PlaceXpPopup(popup, plate, kind);
        plate.sizeDelta = new Vector2(Mathf.Max(160f, width + iconWidth + 48f), Mathf.Max(height, showIcon ? PopupIconSize : 0f) + 22f);
        accent.color = message.Contains(LevelUpHeading) ? UITheme.Capshot : kind == PopupQueue.Kind.Urgent ? UITheme.Warning : UITheme.HudAccent;
        plate.SetAsLastSibling();
        popup.transform.SetAsLastSibling();
        plate.gameObject.SetActive(true);
        popup.gameObject.SetActive(true);
    }

    private static bool PhoneTip(PopupQueue.Kind kind) => kind == PopupQueue.Kind.Tip && UITheme.IsPhone;

    // Under the callouts' space. A phone has little room above the crosshair, so a tip uses that space
    // until a callout or the countdown needs it.
    private static void PlaceXpPopup(Text popup, RectTransform plate, PopupQueue.Kind kind)
    {
        float top = PhoneTip(kind) && !FeedbackUI.TopCardShowing
            ? FeedbackUI.CalloutTop + FeedbackUI.TopClearance : FeedbackUI.CalloutBottom;
        Vector2 position = new Vector2(0f, -top - FeedbackUI.TopInset);
        if (plate.anchoredPosition == position && popup.rectTransform.anchoredPosition.y == position.y - 10f) return;
        plate.anchoredPosition = position;
        popup.rectTransform.anchoredPosition = new Vector2(popup.rectTransform.anchoredPosition.x, position.y - 10f);
    }

    // A message in the popup: shown now, or after the one showing (see PopupQueue for the order)
    // A tutorial tip with its illustration: wraps, and stays up long enough to read (PopupQueue)
    private void ShowTip(string message, Sprite icon)
    {
        if (icon != null) tipIcons[message] = icon;
        ShowMessage(message, PopupQueue.Kind.Tip);
    }

    private void ShowMessage(string message, PopupQueue.Kind kind = PopupQueue.Kind.Info)
    {
        if (xpPopup == null) return;
        PopupQueue.Popup popup = new PopupQueue.Popup { text = message, kind = kind };
        if (!HudAttention.CanShow(HudAttention.Of(kind), FeedbackUI.Focus))
        {
            HoldPopup(popup);
            return;
        }
        if (!popups.Push(popup)) return;
        PlayPopup(popups.Current);
    }

    private void HoldPopup(PopupQueue.Popup popup)
    {
        foreach (var held in heldPopups) if (held.popup.text == popup.text) return;
        // The newest XP is the one that counts
        if (popup.kind == PopupQueue.Kind.Xp) heldPopups.RemoveAll(h => h.popup.kind == PopupQueue.Kind.Xp);
        heldPopups.Add((popup, Time.unscaledTime));
        if (heldPopups.Count <= HudAttention.MaxHeld) return;
        // Too many: the oldest of the least important goes, a kept one (tip, level-up) only if all are
        int drop = 0;
        for (int i = 1; i < heldPopups.Count; i++)
        {
            bool keptI = KeptPopup(heldPopups[i].popup), keptDrop = KeptPopup(heldPopups[drop].popup);
            if (keptI != keptDrop ? keptDrop : HudAttention.Of(heldPopups[i].popup.kind) < HudAttention.Of(heldPopups[drop].popup.kind)) drop = i;
        }
        heldPopups.RemoveAt(drop);
    }

    // Held for as long as it takes rather than dropped as out of date: tips, and level-ups (shown once)
    private static bool KeptPopup(PopupQueue.Popup popup) =>
        popup.kind == PopupQueue.Kind.Tip || popup.text.Contains(LevelUpHeading);

    // Held messages go to the popup's queue, in order, once the local player's situation allows them
    private void UpdateHeldPopups()
    {
        if (stuckUntil > 0f && StuckExpired)
        {
            stuckUntil = 0f;
            heldPopups.RemoveAll(h => h.popup.text == StuckWarning);
            if (popups.Showing && popups.Current.text == StuckWarning)
            {
                if (xpPopupRoutine != null) StopCoroutine(xpPopupRoutine);
                FinishPopup();
            }
        }
        if (heldPopups.Count == 0) return;
        float now = Time.unscaledTime;
        for (int i = heldPopups.Count - 1; i >= 0; i--)
            if (HudAttention.Stale(HudAttention.Of(heldPopups[i].popup.kind), now - heldPopups[i].since, KeptPopup(heldPopups[i].popup)))
                heldPopups.RemoveAt(i);
        if (matchEnded)
        {
            heldPopups.Clear();
            return;
        }
        HudAttention.Focus focus = FeedbackUI.Focus;
        for (int i = 0; i < heldPopups.Count; i++)
        {
            PopupQueue.Popup popup = heldPopups[i].popup;
            if (!HudAttention.CanShow(HudAttention.Of(popup.kind), focus)) continue;
            heldPopups.RemoveAt(i--);
            if (popups.Push(popup)) PlayPopup(popups.Current);
        }
    }

    private void PlayPopup(PopupQueue.Popup popup)
    {
        if (xpPopupRoutine != null) StopCoroutine(xpPopupRoutine);
        xpPopupRoutine = StartCoroutine(XpPopup(popup.text, popup.kind));
    }

    private void HideXpPopup()
    {
        if (xpPopup != null) xpPopup.gameObject.SetActive(false);
        if (xpPlate != null) xpPlate.gameObject.SetActive(false);
    }

    private bool FacilityNoticeActive => (bossIntro != null && bossIntro.gameObject.activeInHierarchy) ||
        (paStarted >= 0f && !paRoutine && paBanner != null && paBanner.gameObject.activeInHierarchy);

    private IEnumerator XpPopup(string message, PopupQueue.Kind kind)
    {
        // Long enough to read; shorter while others are waiting, so a queue doesn't drag on
        float holdTime = PopupQueue.HoldSeconds(message, kind, popups.Waiting > 0);
        const float fadeTime = 0.5f;

        LayoutXpPopup(xpPopup, xpPlate, xpPlateAccent, message, kind,
            kind == PopupQueue.Kind.Tip && tipIcons.TryGetValue(message, out Sprite icon) ? icon : null);

        Image plate = xpPlate.GetComponent<Image>();
        SetPopupAlpha(plate, 1f);

        bool yields = kind != PopupQueue.Kind.Urgent, facility = IsCoop && HasQuest;
        // Keep the popup's reading time intact across the pause menu and higher-priority announcements.
        for (float remaining = holdTime; remaining > 0f;)
        {
            bool blocked = yields && (Pause.paused || (facility && FacilityNoticeActive));
            SetPopupAlpha(plate, blocked ? 0f : 1f);
            if (!blocked) remaining -= Time.deltaTime;
            if (PhoneTip(kind)) PlaceXpPopup(xpPopup, xpPlate, kind);
            yield return null;
        }

        for (float t = 0f; t < fadeTime; t += Time.deltaTime)
        {
            if (kind != PopupQueue.Kind.Urgent && FacilityNoticeActive) break;
            SetPopupAlpha(plate, yields && Pause.paused ? 0f : 1f - t / fadeTime);
            yield return null;
        }

        FinishPopup();
    }

    private void FinishPopup()
    {
        HideXpPopup();
        xpPopupRoutine = null;
        // The next message waiting, if any
        HudAttention.Focus focus = FeedbackUI.Focus;
        while (popups.Next(out PopupQueue.Popup next))
        {
            if (next.text == StuckWarning && StuckExpired) continue;
            if (HudAttention.CanShow(HudAttention.Of(next.kind), focus))
            {
                PlayPopup(next);
                break;
            }
            HoldPopup(next);
        }
    }

    private void SetPopupAlpha(Image plate, float alpha)
    {
        xpPopupGroup.alpha = alpha;
        plate.canvasRenderer.SetAlpha(alpha);
        xpPlateAccent.canvasRenderer.SetAlpha(alpha);
    }
}
