using UnityEngine;
using UnityEngine.UI;

// Shared invitation surface for the warmup lobby and pause menu. Presentation only;
// a single local point-filtered QR texture lives exactly as long as the dialog.
public class RoomInviteDialog : MonoBehaviour
{
    private Texture2D texture;
    private bool ownsTexture;

    public static void Open(string code, Texture2D cached = null)
    {
        if (MenuDialog.IsOpen) return;
        OpenInternal(code, cached, false);
    }

    private static void OpenInternal(string code, Texture2D cached, bool projector)
    {
        if (!RoomCodes.IsValid(code) || NetworkSession.RoomCode != code) return;
        string url = Browser.InviteLink(code);
        var dialog = MenuDialog.Open(projector ? "Scan to join Capshots" : "Invite players", projector ? null : "Share the invite, or have friends scan the code with a phone camera.",
            "CLOSE", projector ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, null, null, null, projector ? 910f : 720f);
        var owner = dialog.gameObject.AddComponent<RoomInviteDialog>();
        owner.texture = cached != null ? cached : CreateTexture(url);
        owner.ownsTexture = cached == null;

        if (projector)
        {
            UITheme.SetFont(UITheme.NewLabel(dialog.Content, code, 40, UITheme.AccentText, TextAnchor.MiddleCenter, 48f), UITheme.FontRole.Data);
            if (owner.texture != null) NewQr(dialog.Content, owner.texture, 640f);
            RectTransform copies = UITheme.NewRect("Copy actions", dialog.Content);
            UITheme.Columns(copies.gameObject, UITheme.Space2);
            UITheme.Size(copies, 52f);
            Button link = null, codeCopy = null;
            link = UITheme.NewButton(copies, "COPY LINK", UITheme.ButtonStyle.Secondary, () => { Browser.CopyText(url); SetLabel(link, "LINK COPIED"); SetLabel(codeCopy, "COPY CODE"); }, 19, 52f);
            codeCopy = UITheme.NewButton(copies, "COPY CODE", UITheme.ButtonStyle.Secondary, () => { Browser.CopyText(code); SetLabel(codeCopy, "CODE COPIED"); SetLabel(link, "COPY LINK"); }, 19, 52f);
            return;
        }

        // QR on the left; the code, SHARE (the main action) and the copy buttons on the right.
        RectTransform top = UITheme.NewRect("Invite", dialog.Content);
        var columns = UITheme.Columns(top.gameObject, UITheme.Space4);
        columns.childForceExpandWidth = false;
        const float qrSize = 260f;
        UITheme.Size(top, qrSize);
        if (owner.texture != null) UITheme.Size(NewQr(top, owner.texture, qrSize), qrSize, qrSize);
        RectTransform side = UITheme.NewRect("Share", top);
        UITheme.Stack(side.gameObject, UITheme.Space2);
        UITheme.Size(side, qrSize).flexibleWidth = 1;
        UITheme.SetFont(UITheme.NewLabel(side, "ROOM CODE", UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleLeft, 24f), UITheme.FontRole.Body);
        UITheme.SetFont(UITheme.NewLabel(side, code, 44, UITheme.AccentText, TextAnchor.MiddleLeft, 54f), UITheme.FontRole.Data);
        if (owner.texture == null)
            UITheme.NewLabel(side, "QR UNAVAILABLE FOR THIS URL", UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleLeft, 22f);
        Button share = UITheme.NewButton(side, Browser.IsBrowser || Application.platform == RuntimePlatform.Android ? "SHARE INVITE / COPY LINK" : "SHARE LINK (COPY)",
            UITheme.ButtonStyle.Primary, () => Browser.ShareInvite(url), 21, 56f);
        UITheme.AddCardIcon(share, "share", UITheme.AccentInk, true);
        RectTransform actions = UITheme.NewRect("Copy actions", side);
        UITheme.Columns(actions.gameObject, UITheme.Space2);
        UITheme.Size(actions, 46f);
        Button copyLink = null;
        Button copyCode = null;
        copyLink = UITheme.NewButton(actions, "COPY LINK", UITheme.ButtonStyle.Secondary, () =>
        {
            Browser.CopyText(url);
            SetLabel(copyLink, "LINK COPIED");
            SetLabel(copyCode, "COPY CODE");
        }, 18, 46f);
        copyCode = UITheme.NewButton(actions, "COPY CODE", UITheme.ButtonStyle.Secondary, () =>
        {
            Browser.CopyText(code);
            SetLabel(copyCode, "CODE COPIED");
            SetLabel(copyLink, "COPY LINK");
        }, 18, 46f);
        UITheme.AddCardIcon(copyLink, "copy", UITheme.AccentText, true);
        UITheme.AddCardIcon(copyCode, "copy", UITheme.AccentText, true);
        if (owner.texture != null)
            UITheme.NewButton(side, "PROJECTOR / LARGE QR", UITheme.ButtonStyle.Ghost, () =>
            {
                dialog.Close();
                OpenInternal(code, cached, true);
            }, 16, 36f);
        MenuNavigation.Focus(share);

        if (NetworkSession.CanManageLobby)
        {
            // Privacy as one line: what it means now and a small switch-style action.
            bool unlisted = LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(NetworkSession.Runner));
            RectTransform privacy = UITheme.NewRect("Privacy", dialog.Content);
            var line = UITheme.Columns(privacy.gameObject, UITheme.Space2);
            line.childForceExpandWidth = false;
            UITheme.Size(privacy, 40f);
            Text policy = UITheme.NewLabel(privacy, PolicyText(unlisted), UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleLeft, 40f);
            UITheme.Size(policy, 40f).flexibleWidth = 1;
            Button toggle = null;
            toggle = UITheme.NewButton(privacy, unlisted ? "MAKE PUBLIC" : "MAKE PRIVATE", UITheme.ButtonStyle.Ghost, () =>
            {
                bool next = !unlisted;
                if (!NetworkSession.SetLobbyUnlisted(next)) return;
                unlisted = next;
                policy.text = PolicyText(unlisted);
                SetLabel(toggle, unlisted ? "MAKE PUBLIC" : "MAKE PRIVATE");
            }, 16, 40f);
            UITheme.Size(toggle, 40f, 170f);
        }
    }

    private static RectTransform NewQr(Transform parent, Texture2D texture, float size)
    {
        RectTransform frame = UITheme.NewRect("Scan panel", parent);
        UITheme.Size(frame, size);
        var qr = new GameObject("Join QR", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        qr.transform.SetParent(frame, false);
        UITheme.Place(qr.rectTransform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(size, size));
        qr.texture = texture;
        qr.raycastTarget = false;
        return frame;
    }

    // Shared by the full invitation dialog and the standalone lobby's inline invitation card.
    public static Texture2D CreateTexture(string url)
    {
        bool[,] matrix = InviteQr.Encode(url);
        if (matrix == null) return null;
        const int modulePixels = 8;
        int modules = InviteQr.Size + InviteQr.QuietZone * 2;
        int size = modules * modulePixels;
        var pixels = new Color32[size * size];
        Color32 white = new Color32(255, 255, 255, 255);
        Color32 black = new Color32(0, 0, 0, 255);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int row = modules - 1 - y / modulePixels - InviteQr.QuietZone;
            int col = x / modulePixels - InviteQr.QuietZone;
            bool dark = row >= 0 && col >= 0 && row < InviteQr.Size && col < InviteQr.Size && matrix[row, col];
            pixels[y * size + x] = dark ? black : white;
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "Lobby Invite QR";
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private static string PolicyText(bool unlisted) => unlisted
        ? "PRIVATE  /  ANYONE WITH THE CODE OR LINK CAN JOIN"
        : "PUBLIC  /  VISIBLE IN THE ROOM BROWSER AND QUICK PLAY";

    private static void SetLabel(Button button, string value)
    {
        if (button == null) return;
        Text text = button.GetComponentInChildren<Text>();
        if (text != null) text.text = value;
    }

    private void OnDestroy()
    {
        if (ownsTexture && texture != null) Destroy(texture);
    }
}
