using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Fusion;

// XP and the message popup used for XP, level ups and match messages. Messages take turns in the
// popup by importance (PopupQueue): urgent ones at once, match information before XP, the newest XP
// replacing older XP, so one message never silently wipes out another that matters more.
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
    private CanvasGroup xpPopupGroup;
    private readonly PopupQueue popups = new PopupQueue();

    public static string UsernameWithLevel(ProfileData profile)
    {
        return $"{profile.username}  LVL {profile.level}";
    }

    private void AwardMatchXp()
    {
        if (IsTeamMode)
        {
            int myTeam = GetTeam(LocalActor);
            int winner = WinningTeam();
            if (myTeam >= 0 && myTeam == winner) AwardXp(xpMatchComplete + xpWin, "VICTORY");
            else AwardXp(xpMatchComplete, winner < 0 ? "DRAW" : "MATCH COMPLETE");
            return;
        }

        short myKills = (myind >= 0 && playerInfo.Count > myind) ? playerInfo[myind].kills : (short)0;
        short topKills = 0;
        foreach (PlayerInfo a in playerInfo)
        {
            if (a.kills > topKills) topKills = a.kills;
        }

        bool won = topKills > 0 && myKills == topKills;
        if (won) AwardXp(xpMatchComplete + xpWin, "VICTORY");
        else AwardXp(xpMatchComplete, "MATCH COMPLETE");
    }

    // Kill XP is already shown on the elimination line. Level ups still show in the popup.
    private void AwardXp(int amount, string reason, bool showAwardPopup = true)
    {
        ProfileData profile = Launcher.myProfile;
        // Added up for the results screen, which fills the level bar with the whole match's XP
        xpGained += amount;
        xpReason = reason;
        int oldLevel = profile.level;
        int levelsGained = profile.AddXp(amount);
        Data.SaveProfile(profile);

        string message = showAwardPopup ? $"+{amount} XP  {reason}" : "";
        if (levelsGained > 0)
        {
            if (showAwardPopup) message += "\n";
            message += $"LEVEL UP!  LVL {profile.level}";
            string hats = NewHatsText(oldLevel, profile.level);
            if (hats != null) message += "\n" + hats;
            // Let everyone update this player's level on the scoreboard
            RPC_LevelUp(levelsGained);
            // At the end of the match the fanfare plays as the results screen's level bar rolls over
            if (!matchEnded) FeedbackUI.LevelUp();
        }

        if (uiUsername != null) uiUsername.text = UsernameWithLevel(profile);
        // At the end of the match the results screen shows the XP instead
        if (!matchEnded && message.Length > 0) ShowMessage(message, levelsGained > 0 ? PopupQueue.Kind.Info : PopupQueue.Kind.Xp);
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
        // Built at runtime from the existing Kills text so it matches the HUD font and style
        GameObject popupObject = Instantiate(myKills.gameObject, MatchCanvas);
        popupObject.name = "XP Popup";

        xpPopup = popupObject.GetComponent<Text>();
        // The Kills text it's copied from isn't drawn on the HUD any more (UITheme.StyleHud)
        xpPopup.enabled = true;
        // Faded with a CanvasGroup so coloured words (like a team name) fade too
        xpPopupGroup = popupObject.AddComponent<CanvasGroup>();
        xpPopupGroup.interactable = false;
        xpPopupGroup.blocksRaycasts = false;
        xpPopup.supportRichText = true;
        xpPopup.fontSize = 24;
        xpPopup.alignment = TextAnchor.UpperCenter;
        xpPopup.horizontalOverflow = HorizontalWrapMode.Overflow;
        xpPopup.verticalOverflow = VerticalWrapMode.Overflow;

        // Below the streak callout, with room for level and unlock details.
        RectTransform rect = popupObject.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -FeedbackUI.CalloutBottom);
        rect.sizeDelta = new Vector2(600f, 84f);

        popupObject.SetActive(false);
    }

    // A message in the popup: shown now, or after the one showing (see PopupQueue for the order)
    private void ShowMessage(string message, PopupQueue.Kind kind = PopupQueue.Kind.Info)
    {
        if (xpPopup == null) return;
        if (!popups.Push(new PopupQueue.Popup { text = message, kind = kind })) return;
        PlayPopup(popups.Current);
    }

    private void PlayPopup(PopupQueue.Popup popup)
    {
        if (xpPopupRoutine != null) StopCoroutine(xpPopupRoutine);
        xpPopupRoutine = StartCoroutine(XpPopup(popup.text));
    }

    private IEnumerator XpPopup(string message)
    {
        // Shorter while others are waiting, so a queue doesn't drag on
        float holdTime = popups.Waiting > 0 ? 1f : 1.5f;
        const float fadeTime = 0.5f;

        xpPopup.text = message;
        xpPopup.transform.SetAsLastSibling();
        xpPopup.gameObject.SetActive(true);

        xpPopupGroup.alpha = 1f;

        yield return new WaitForSeconds(holdTime);

        for (float t = 0f; t < fadeTime; t += Time.deltaTime)
        {
            xpPopupGroup.alpha = 1f - t / fadeTime;
            yield return null;
        }

        xpPopup.gameObject.SetActive(false);
        xpPopupRoutine = null;
        // The next message waiting, if any
        if (popups.Next(out PopupQueue.Popup next)) PlayPopup(next);
    }
}
