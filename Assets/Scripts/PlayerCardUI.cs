using System;
using UnityEngine;
using UnityEngine.UI;

// The player card dialog, shared by the lobby (click a drone, LobbyShowcase.Inspect), a match's PLAYERS
// list (Manager.OpenPlayers) and the friends list (FriendsMenu): face and cap pictures with their names,
// the player's shared profile facts (PlayerCardRules: XP progress, career strip, main gun, best streak,
// time played, the Outbreak record in co-op), matches played together on this device (Data.PlayedWith)
// and ADD FRIEND beside the caller's own actions. Local menu display only.
public static class PlayerCardUI
{
    // card may be null (a bot, or nothing shared yet): looks only. other: someone else, who gets
    // played-together, ADD FRIEND and the caller's actions (lobby MUTE / REMOVE).
    public static MenuDialog Open(string name, string state, int hat, int face, int level, PlayerCard card, bool coop, bool other,
        Action<RectTransform, MenuDialog> actions = null)
    {
        MenuDialog modal = MenuDialog.Open(TextRules.Escape(name), state, "CLOSE", UITheme.ButtonStyle.Secondary, null, null, null, 560f);
        RectTransform looks = UITheme.NewRect("Cosmetics", modal.Content);
        UITheme.Columns(looks.gameObject, UITheme.Space3);
        UITheme.Size(looks, 150f);
        CosmeticTile(looks, CosmeticIcons.Face(face), "FACE", Faces.Name(face));
        CosmeticTile(looks, CosmeticIcons.Hat(hat), "CAP", Hats.Name(hat));
        if (card != null) CardFacts(modal.Content, card, level, coop);
        if (!other) return modal;
        int together = Data.PlayedWith(name);
        if (together > 0)
            CardLine(modal.Content, "PLAYED TOGETHER  ·  " + together + (together == 1 ? " MATCH" : " MATCHES"), UITheme.MutedText, UITheme.MenuCaptionSize);
        RectTransform row = UITheme.NewRect("Actions", modal.Content);
        UITheme.Columns(row.gameObject, UITheme.Space2);
        UITheme.Size(row, 44f);
        if (card != null && card.Tag.Length > 0 && Friends.Available) FriendButton(row, card.Tag);
        actions?.Invoke(row, modal);
        if (row.childCount == 0) row.gameObject.SetActive(false);
        return modal;
    }

    // XP towards the next level, the career strip, main gun, best streak and time played, and the
    // Outbreak record in co-op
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
    internal static Text CardLine(Transform parent, string text, Color color, int size, float height = 20f, Sprite icon = null)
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

    // ADD FRIEND for a player who shared their friend tag (REQUEST SENT once sent); nothing for a friend
    private static void FriendButton(Transform parent, string tag)
    {
        if (Friends.FriendList.Exists(e => string.Equals(e.Tag, tag, System.StringComparison.OrdinalIgnoreCase))) return;
        bool sent = Friends.Outgoing.Exists(e => string.Equals(e.Tag, tag, System.StringComparison.OrdinalIgnoreCase));
        Button button = null;
        button = UITheme.NewButton(parent, sent ? "REQUEST SENT" : "ADD FRIEND", UITheme.ButtonStyle.Secondary, () =>
        {
            button.interactable = false;
            Friends.Add(tag, problem =>
            {
                if (button == null) return;
                UITheme.SetLabel(button, problem == null ? "REQUEST SENT" : "COULDN'T SEND");
                button.interactable = problem != null;
            });
        }, 17, 44f);
        button.interactable = !sent;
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
