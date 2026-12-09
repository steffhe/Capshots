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
        var dialog = MenuDialog.Open(projector ? "Scan to join Capshots" : "Invite players", projector ? null : "SCAN WITH YOUR PHONE CAMERA OR SHARE YOUR INVITE",
            "CLOSE", UITheme.ButtonStyle.Primary, null, null, null, projector ? 910f : 680f);
        var owner = dialog.gameObject.AddComponent<RoomInviteDialog>();

        Text caption = UITheme.NewLabel(dialog.Content, "ROOM CODE", 16, UITheme.MutedText, TextAnchor.MiddleCenter, 24f);
        UITheme.SetFont(caption, UITheme.FontRole.Body);
        Text label = UITheme.NewLabel(dialog.Content, code, 40, UITheme.AccentText, TextAnchor.MiddleCenter, 48f);
        UITheme.SetFont(label, UITheme.FontRole.Data);

        owner.texture = cached != null ? cached : CreateTexture(url);
        owner.ownsTexture = cached == null;
        if (owner.texture != null)
        {
            RectTransform frame = UITheme.NewRect("Scan panel", dialog.Content);
            float qrSize = projector ? 640f : 300f;
            UITheme.Size(frame, qrSize);
            var qr = new GameObject("Join QR", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            qr.transform.SetParent(frame, false);
            UITheme.Place(qr.rectTransform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(qrSize, qrSize));
            qr.texture = owner.texture;
            qr.raycastTarget = false;
        }
        else
        {
            UITheme.NewLabel(dialog.Content, "QR UNAVAILABLE FOR THIS URL  /  COPY THE LINK OR CODE",
                16, UITheme.MutedText, TextAnchor.MiddleCenter, 42f);
        }

        RectTransform actions = UITheme.NewRect("Invite actions", dialog.Content);
        UITheme.Columns(actions.gameObject, UITheme.Space2);
        UITheme.Size(actions, 52f);
        Button copyLink = null;
        Button copyCode = null;
        copyLink = UITheme.NewButton(actions, "COPY LINK", UITheme.ButtonStyle.Secondary, () =>
        {
            Browser.CopyText(url);
            SetLabel(copyLink, "LINK COPIED");
            SetLabel(copyCode, "COPY CODE");
        }, 19, 52f);
        copyCode = UITheme.NewButton(actions, "COPY CODE", UITheme.ButtonStyle.Secondary, () =>
        {
            Browser.CopyText(code);
            SetLabel(copyCode, "CODE COPIED");
            SetLabel(copyLink, "COPY LINK");
        }, 19, 52f);

        if (!projector)
            UITheme.NewButton(dialog.Content, Browser.IsBrowser || Application.platform == RuntimePlatform.Android ? "SHARE INVITE / COPY LINK" : "SHARE LINK (COPY)",
                UITheme.ButtonStyle.Secondary, () => Browser.ShareInvite(url), 19, 46f);
        if (!projector && owner.texture != null)
            UITheme.NewButton(dialog.Content, "PROJECTOR / LARGE QR", UITheme.ButtonStyle.Secondary, () =>
            {
                dialog.Close();
                OpenInternal(code, cached, true);
            }, 19, 48f);
        if (!projector && NetworkSession.CanManageLobby)
        {
            bool unlisted = LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(NetworkSession.Runner));
            Text policy = UITheme.NewLabel(dialog.Content, PolicyText(unlisted), 16, UITheme.MutedText, TextAnchor.MiddleCenter, 36f);
            Button toggle = null;
            toggle = UITheme.NewButton(dialog.Content, unlisted ? "MAKE PUBLIC" : "MAKE UNLISTED", UITheme.ButtonStyle.Secondary, () =>
            {
                bool next = !unlisted;
                if (!NetworkSession.SetLobbyUnlisted(next)) return;
                unlisted = next;
                policy.text = PolicyText(unlisted);
                SetLabel(toggle, unlisted ? "MAKE PUBLIC" : "MAKE UNLISTED");
            }, 18, 48f);
        }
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
        ? "UNLISTED  /  ANYONE WITH THE CODE OR LINK CAN JOIN"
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
