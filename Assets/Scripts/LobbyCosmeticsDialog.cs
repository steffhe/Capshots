using System;
using UnityEngine;
using UnityEngine.UI;

// Local, earned cosmetics only; GameSettings persists and notifies the lobby immediately.
// Uses cached game-generated artwork, never instantiates gameplay characters in the picker.
public sealed class LobbyCosmeticsDialog : MonoBehaviour
{
    private LobbyRoom room;
    private MenuDialog dialog;
    private int hat, face;
    private int[] hats, faces;
    private Image hatArt, faceArt;
    private Text hatLabel, faceLabel, hatStatus, faceStatus;
    private Button equipHat, equipFace;

    public static void Open(LobbyRoom room)
    {
        if (room == null || !room.CanEditPersonal || MenuDialog.IsOpen) return;
        var modal = MenuDialog.Open("Customize your drone", "Equip unlocked cosmetics without leaving your squad.", "DONE", UITheme.ButtonStyle.Primary,
            null, "CLOSE", null, 700);
        var picker = modal.gameObject.AddComponent<LobbyCosmeticsDialog>();
        picker.Build(room, modal);
    }

    private void Build(LobbyRoom source, MenuDialog modal)
    {
        room = source;
        dialog = modal;
        hats = Hats.DisplayOrder();
        faces = Faces.DisplayOrder();
        hat = Mathf.Max(0, Array.IndexOf(hats, GameSettings.Hat));
        face = Mathf.Max(0, Array.IndexOf(faces, GameSettings.Face));
        BuildCard(true, out hatArt, out hatLabel, out hatStatus, out equipHat);
        BuildCard(false, out faceArt, out faceLabel, out faceStatus, out equipFace);
        Refresh();
    }

    private void BuildCard(bool isHat, out Image artwork, out Text label, out Text state, out Button equip)
    {
        Image panel = UITheme.NewImage(isHat ? "Hat" : "Face", dialog.Content, UITheme.Surface, UITheme.PanelRadius);
        UITheme.Size(panel, 168);
        var art = UITheme.NewRect("Artwork", panel.transform);
        Place(art, .04f, .14f, .30f, .92f);
        artwork = UITheme.NewImage("Preview", art, Color.white, 0);
        UITheme.Stretch(artwork.rectTransform);
        artwork.preserveAspect = true;
        label = UITheme.NewText("Name", panel.transform, 23, UITheme.TextColor, TextAnchor.MiddleCenter);
        UITheme.SetFont(label, UITheme.FontRole.Display);
        Place(label.rectTransform, .32f, .68f, .96f, .94f);
        state = UITheme.NewText("Unlock", panel.transform, 17, UITheme.MutedText, TextAnchor.MiddleCenter);
        state.horizontalOverflow = HorizontalWrapMode.Wrap;
        Place(state.rectTransform, .32f, .46f, .96f, .68f);
        Button prev = UITheme.NewButton(panel.transform, "<", UITheme.ButtonStyle.Secondary, () => Step(isHat, -1), 20, 44);
        Button next = UITheme.NewButton(panel.transform, ">", UITheme.ButtonStyle.Secondary, () => Step(isHat, 1), 20, 44);
        Place(prev.GetComponent<RectTransform>(), .34f, .09f, .44f, .38f);
        Place(next.GetComponent<RectTransform>(), .85f, .09f, .95f, .38f);
        equip = UITheme.NewButton(panel.transform, "EQUIP", UITheme.ButtonStyle.Primary, () => Equip(isHat), 20, 44);
        Place(equip.GetComponent<RectTransform>(), .46f, .09f, .83f, .38f);
    }

    private static void Place(RectTransform rect, float x0, float y0, float x1, float y1)
    {
        rect.anchorMin = new Vector2(x0, y0);
        rect.anchorMax = new Vector2(x1, y1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void Step(bool isHat, int direction)
    {
        if (isHat) hat = (hat + direction + hats.Length) % hats.Length;
        else face = (face + direction + faces.Length) % faces.Length;
        Refresh();
    }

    private void Equip(bool isHat)
    {
        if (room == null || !room.CanEditPersonal) return;
        if (isHat) GameSettings.Hat = hats[hat];
        else GameSettings.Face = faces[face];
        Refresh();
    }

    private void Refresh()
    {
        var profile = Launcher.myProfile;
        if (profile == null) return;
        int h = hats[hat], f = faces[face];
        bool hatUnlocked = Hats.IsUnlocked(h, profile.level, Hats.Earned(h, profile.outbreak));
        bool faceUnlocked = Faces.IsUnlocked(f, profile.level, Faces.Earned(f, profile.outbreak));
        hatArt.sprite = CosmeticIcons.Hat(h);
        faceArt.sprite = CosmeticIcons.Face(f);
        hatArt.enabled = hatArt.sprite != null;
        faceArt.enabled = faceArt.sprite != null;
        hatArt.color = hatUnlocked ? Color.white : new Color(.65f, .65f, .65f);
        faceArt.color = faceUnlocked ? Color.white : new Color(.65f, .65f, .65f);
        hatLabel.text = Hats.Name(h).ToUpperInvariant();
        faceLabel.text = Faces.Name(f).ToUpperInvariant();
        SetState(hatStatus, equipHat, hatUnlocked, GameSettings.Hat == h,
            Hats.IsExclusive(h) ? Hats.Requirement(h) : "UNLOCKS AT LEVEL " + Hats.UnlockLevel(h));
        SetState(faceStatus, equipFace, faceUnlocked, GameSettings.Face == f,
            Faces.IsExclusive(f) ? Faces.Requirement(f) : "UNLOCKS AT LEVEL " + Faces.UnlockLevel(f));
    }

    private void SetState(Text state, Button button, bool unlocked, bool equipped, string requirement)
    {
        state.text = equipped ? "EQUIPPED" : unlocked ? "UNLOCKED" : requirement;
        state.color = equipped ? UITheme.Success : unlocked ? UITheme.TextColor : UITheme.MutedText;
        button.interactable = room != null && room.CanEditPersonal && unlocked && !equipped;
        var text = button.GetComponentInChildren<Text>();
        if (text != null) text.text = equipped ? "EQUIPPED" : unlocked ? "EQUIP" : "LOCKED";
    }

    private void Update()
    {
        if (room == null || !room.CanEditPersonal)
            if (dialog != null) dialog.Close();
    }
}
