using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Lobby Squad comms (one merged chat and activity log, compose line and quick-reply chips) and
// Players (a paged player list with per-row Mute and host Remove). Local presentation;
// a modal keeps controller navigation and keyboard input isolated from the hangar controls.
public sealed class LobbySocialDialog : MonoBehaviour
{
    private LobbyRoom room;
    private MenuDialog dialog;
    private InputField input;
    private Text feedback;
    private int PageSize => lines.Length;
    private Text[] lines = new Text[6];
    private readonly System.Collections.Generic.List<LobbyRoom.SocialLine> visible = new System.Collections.Generic.List<LobbyRoom.SocialLine>(LobbySocialRules.LocalChatLimit);
    private int page;
    private Text historyPosition;
    private Button older, newer;
    private int lastRevision = -1;
    private bool chat, composing;
    // The full chat log is showing (it owns read state while open)
    internal static bool ChatOpen { get; private set; }
    private RectTransform chatHistory, chatQuick, chatLog;
    private const int PlayerRows = 5;
    private PlayerRow[] playerRows;
    private readonly System.Collections.Generic.List<LobbyRoom.Member> listed = new System.Collections.Generic.List<LobbyRoom.Member>(16);
    private Button previous, next;
    private Text playerPage;
    private int firstPlayer;

    private sealed class PlayerRow
    {
        public RectTransform root;
        public Image face, stripe;
        public Text name, detail, muteLabel;
        public Button mute, remove;
        public int actor = -1, connection = -1, shownFace = -1;
    }

    public static void OpenChat(LobbyRoom room, bool compactOverride = false)
    {
        if (room == null || !room.Active || !room.LocalRegistered || MenuDialog.IsOpen) return;
        bool compact = compactOverride || Screen.width > Screen.height && (UITheme.IsPhone || Screen.height < 700);
        var modal = MenuDialog.Open("Squad comms", compact ? null : "Messages are visible to everyone in this lobby.", "CLOSE", UITheme.ButtonStyle.Primary, null, null, null, compact ? 940 : 760);
        modal.gameObject.AddComponent<LobbyHideBehind>();
        var panel = modal.gameObject.AddComponent<LobbySocialDialog>();
        panel.room = room; panel.dialog = modal; panel.chat = true;
        if (compact) panel.lines = new Text[3];
        panel.BuildChat();
    }

    private void BuildChat()
    {
        // One log, as in the corner chat: messages in white, squad activity muted, newest at the bottom.
        var log = UITheme.NewImage("Recent messages", dialog.Content, UITheme.Field, UITheme.ControlRadius);
        chatLog = log.rectTransform;
        UITheme.Size(log, lines.Length * 52 + 14);
        UITheme.Stack(log.gameObject, 2, new RectOffset(12, 12, 6, 6));
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = UITheme.NewLabel(log.transform, "", UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleLeft, 50);
            lines[i].supportRichText = false;
            lines[i].horizontalOverflow = HorizontalWrapMode.Wrap;
            lines[i].verticalOverflow = VerticalWrapMode.Truncate;
        }
        var nav = chatHistory = UITheme.NewRect("History pages", dialog.Content);
        UITheme.Columns(nav.gameObject, UITheme.Space2); UITheme.Size(nav, 40);
        older = UITheme.NewButton(nav, "OLDER", UITheme.ButtonStyle.Secondary, () => { page++; RefreshChat(); }, 18, 40);
        historyPosition = UITheme.NewLabel(nav, "", UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleCenter, 40);
        newer = UITheme.NewButton(nav, "NEWER", UITheme.ButtonStyle.Secondary, () => { page = Mathf.Max(0, page - 1); RefreshChat(); }, 18, 40);
        var entry = UITheme.NewRect("Compose", dialog.Content);
        UITheme.Columns(entry.gameObject, UITheme.Space2);
        UITheme.Size(entry, 52);
        var field = UITheme.NewImage("Message", entry, UITheme.Field, UITheme.ControlRadius);
        input = field.gameObject.AddComponent<InputField>();
        input.targetGraphic = field;
        var text = UITheme.NewText("Text", field.transform, UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        text.supportRichText = false;
        Inset(text.rectTransform);
        var placeholder = UITheme.NewText("Placeholder", field.transform, UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleLeft);
        placeholder.text = "Write a message…";
        Inset(placeholder.rectTransform);
        input.textComponent = text;
        input.placeholder = placeholder;
        input.characterLimit = LobbySocialRules.MaxLength;
        input.lineType = InputField.LineType.SingleLine;
        GamepadTextField.Attach(input, "Message", "SEND", SendInput);
        input.onEndEdit.AddListener(value =>
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame))
                SendInput();
        });
        var send = UITheme.NewButton(entry, "SEND", UITheme.ButtonStyle.Primary, SendInput, UITheme.MenuHeadingSize, 52);
        var size = send.gameObject.GetComponent<LayoutElement>() ?? send.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = 116; size.flexibleWidth = 0;
        // Quick replies are small chips right under the compose line.
        var quick = chatQuick = UITheme.NewRect("Quick messages", dialog.Content);
        UITheme.Columns(quick.gameObject, UITheme.Space1);
        UITheme.Size(quick, 34);
        foreach (string message in new[] { "Hello!", "Ready!", "One more?", "Good game!" })
        {
            string value = message;
            UITheme.NewButton(quick, message, UITheme.ButtonStyle.Ghost, () => Send(value), UITheme.MenuLabelSize, 34);
        }
        feedback = UITheme.NewLabel(dialog.Content, "", UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleCenter, 24);
        ChatOpen = true;
        RefreshChat();
        MenuNavigation.Focus(send);
    }

    private static void Inset(RectTransform rect)
    {
        UITheme.Stretch(rect);
        rect.offsetMin = new Vector2(12, 4);
        rect.offsetMax = new Vector2(-12, -4);
    }

    private void SendInput()
    {
        if (input != null && Send(input.text)) input.text = "";
    }

    private bool Send(string text)
    {
        if (room == null) return false;
        bool sent = room.SendChat(text, out string reason);
        feedback.text = reason;
        return sent;
    }

    private void RefreshChat()
    {
        lastRevision = room.State.revision;
        visible.Clear();
        // Merge messages and activity by id (both are oldest first).
        var messages = room.History(true);
        var events = room.History(false);
        int m = 0, a = 0;
        while (m < messages.Count || a < events.Count)
        {
            LobbyRoom.SocialLine line = a >= events.Count || (m < messages.Count && messages[m].id < events[a].id) ? messages[m++] : events[a++];
            if (room.VisibleSocial(line)) visible.Add(line);
        }
        int pages = Mathf.Max(1, (visible.Count + PageSize - 1) / PageSize);
        page = Mathf.Clamp(page, 0, pages - 1);
        int end = Mathf.Max(0, visible.Count - page * PageSize);
        int begin = Mathf.Max(0, end - PageSize);
        // Chat counts as read only while its newest message is on screen, not when squad
        // activity has pushed it onto an older page.
        int newestMessage = visible.FindLastIndex(line => line.kind == LobbySocialRules.Message);
        room.SetChatReading(newestMessage < 0 || (newestMessage >= begin && newestMessage < end));
        int index = 0;
        for (int i = begin; i < end; i++)
        {
            var line = visible[i];
            lines[index].text = LobbyRoom.FormatSocial(line);
            lines[index].color = line.kind == LobbySocialRules.Message ? UITheme.TextColor :
                line.kind == LobbySocialRules.ReadyOn || line.kind == LobbySocialRules.Arrival ? UITheme.Success : UITheme.MutedText;
            index++;
        }
        if (index == 0)
        {
            lines[0].text = "No messages yet. Say hello!";
            lines[0].color = UITheme.MutedText;
            index = 1;
        }
        for (; index < lines.Length; index++) lines[index].text = "";
        older.interactable = page + 1 < pages;
        newer.interactable = page > 0;
        historyPosition.text = page == 0 ? "LATEST" : "PAGE " + (page + 1) + " / " + pages;
    }

    private void OnDestroy()
    {
        if (chat) ChatOpen = false;
        if (chat && room != null) room.SetChatReading(false);
    }

    public static void OpenPlayers(LobbyRoom room)
    {
        if (room == null || !room.Active || MenuDialog.IsOpen) return;
        var modal = MenuDialog.Open("Players", room.IsHost ?
            "Mute chat locally or remove a player from this lobby." : "Mute a player's chat locally. Other players are unaffected.",
            null, UITheme.ButtonStyle.Primary, null, "CLOSE", null, 660);
        modal.gameObject.AddComponent<LobbyHideBehind>();
        var panel = modal.gameObject.AddComponent<LobbySocialDialog>();
        panel.room = room; panel.dialog = modal;
        panel.BuildPlayers();
    }

    private void BuildPlayers()
    {
        playerRows = new PlayerRow[PlayerRows];
        for (int i = 0; i < playerRows.Length; i++) playerRows[i] = MakePlayerRow();
        var pager = UITheme.NewRect("Player pages", dialog.Content);
        UITheme.Columns(pager.gameObject, UITheme.Space2);
        UITheme.Size(pager, 40);
        previous = UITheme.NewButton(pager, "<", UITheme.ButtonStyle.Secondary, () => { firstPlayer -= PlayerRows; RefreshPlayers(); }, 20, 40);
        playerPage = UITheme.NewLabel(pager, "", UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleCenter, 40);
        next = UITheme.NewButton(pager, ">", UITheme.ButtonStyle.Secondary, () => { firstPlayer += PlayerRows; RefreshPlayers(); }, 20, 40);
        feedback = UITheme.NewLabel(dialog.Content, "", UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleCenter, 28);
        RefreshPlayers();
        foreach (PlayerRow row in playerRows)
            if (row.mute.gameObject.activeInHierarchy && row.mute.interactable) { MenuNavigation.Focus(row.mute); break; }
    }

    // A row: face, name with HOST / LV / READY under it, then MUTE and (host only) REMOVE.
    private PlayerRow MakePlayerRow()
    {
        var row = new PlayerRow();
        Image plate = UITheme.NewImage("Player", dialog.Content, UITheme.Surface, UITheme.ControlRadius);
        row.root = plate.rectTransform;
        UITheme.Size(plate, 60);
        var columns = UITheme.Columns(plate.gameObject, UITheme.Space2);
        columns.padding = new RectOffset(10, 8, 6, 6);
        columns.childForceExpandWidth = false;
        columns.childAlignment = TextAnchor.MiddleLeft;
        row.stripe = UITheme.NewImage("Team", plate.transform, UITheme.Border, 2);
        UITheme.Size(row.stripe, 40, 4);
        row.face = UITheme.NewImage("Face", plate.transform, Color.white, 0);
        row.face.preserveAspect = true;
        UITheme.Size(row.face, 46, 46);
        var info = UITheme.NewRect("Info", plate.transform);
        UITheme.Stack(info.gameObject, 0);
        UITheme.Size(info, 48).flexibleWidth = 1;
        row.name = UITheme.NewLabel(info, "", UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleLeft, 26);
        row.name.supportRichText = false;
        row.detail = UITheme.NewLabel(info, "", UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleLeft, 22);
        row.detail.supportRichText = false;
        row.mute = UITheme.NewButton(plate.transform, "MUTE", UITheme.ButtonStyle.Secondary, () =>
        {
            var member = FindMember(row);
            if (member == null) return;
            room.ToggleMute(member);
            RefreshPlayers();
        }, 17, 44);
        UITheme.Size(row.mute, 44, 112);
        row.muteLabel = row.mute.GetComponentInChildren<Text>();
        if (room.IsHost)
        {
            row.remove = UITheme.NewButton(plate.transform, "REMOVE", UITheme.ButtonStyle.Danger, () =>
            {
                var member = FindMember(row);
                if (member != null && room.CanManage) ConfirmRemoveMember(room, member, dialog);
            }, 17, 44);
            UITheme.Size(row.remove, 44, 112);
        }
        return row;
    }

    private LobbyRoom.Member FindMember(PlayerRow row)
    {
        foreach (var member in room.State.members)
            if ((member.registered || room.IsHost) && member.actor != room.LocalActor &&
                LobbySocialRules.SameConnection(member.actor, member.connection, row.actor, row.connection)) return member;
        return null;
    }

    private void RefreshPlayers()
    {
        lastRevision = room.State.revision;
        listed.Clear();
        foreach (var member in room.State.members)
            if (member.registered || room.IsHost) listed.Add(member);
        int pages = Mathf.Max(1, (listed.Count + PlayerRows - 1) / PlayerRows);
        firstPlayer = Mathf.Clamp(firstPlayer / PlayerRows, 0, pages - 1) * PlayerRows;
        for (int i = 0; i < playerRows.Length; i++)
        {
            PlayerRow row = playerRows[i];
            int index = firstPlayer + i;
            var member = index < listed.Count ? listed[index] : null;
            row.root.gameObject.SetActive(member != null);
            if (member == null) { row.actor = row.connection = -1; continue; }
            bool me = member.actor == room.LocalActor;
            row.actor = member.actor;
            row.connection = member.connection;
            row.name.text = TextRules.Truncate(member.name, 22) + (me ? "  (YOU)" : "");
            row.name.color = me ? UITheme.AccentText : UITheme.TextColor;
            row.detail.text = !member.registered ? "CONNECTING" : (member.host ? "HOST  ·  " : "") + "LV " + member.level +
                (member.host ? "" : member.ready ? "  ·  READY" : "  ·  WAITING") +
                (member.team >= 0 && member.team <= 1 ? "  ·  " + Manager.TeamNames[member.team] : "");
            row.stripe.color = member.team >= 0 && member.team <= 1 ? Manager.TeamColors[member.team] : me ? UITheme.Accent : UITheme.Border;
            row.face.enabled = member.registered;
            if (member.registered && row.shownFace != member.face)
            {
                row.shownFace = member.face;
                row.face.sprite = CosmeticIcons.Face(member.face);
            }
            row.mute.gameObject.SetActive(!me);
            row.mute.interactable = member.registered;
            bool muted = room.IsMuted(member);
            row.muteLabel.text = muted ? "UNMUTE" : "MUTE";
            if (row.remove != null)
            {
                row.remove.gameObject.SetActive(!me);
                row.remove.interactable = room.CanManage;
            }
        }
        previous.gameObject.SetActive(pages > 1);
        next.gameObject.SetActive(pages > 1);
        previous.interactable = firstPlayer > 0;
        next.interactable = firstPlayer + PlayerRows < listed.Count;
        playerPage.text = pages > 1 ? (firstPlayer / PlayerRows + 1) + " / " + pages : listed.Count + (listed.Count == 1 ? " PLAYER" : " PLAYERS");
        // A controller's selection may sit on a row or pager button that just went away.
        var events = UnityEngine.EventSystems.EventSystem.current;
        var selected = events != null ? events.currentSelectedGameObject : null;
        if (selected != null && !selected.activeInHierarchy)
            foreach (PlayerRow row in playerRows)
                if (row.mute.gameObject.activeInHierarchy && row.mute.interactable) { MenuNavigation.Focus(row.mute); break; }
    }

    internal static void ConfirmRemoveMember(LobbyRoom room, LobbyRoom.Member member, MenuDialog previousDialog)
    {
        if (room == null || member == null || !room.CanManage || member.actor == room.LocalActor) return;
        int actor = member.actor;
        int connection = member.connection;
        bool registered = member.registered;
        // Close this panel first; a confirmation should not leave two modal scopes active
        // when a host starts a match or the selected player leaves.
        previousDialog.Close();
        MenuDialog.Open("Remove player?", TextRules.Escape(member.name) + (registered ? " will be disconnected and blocked from rejoining this lobby using the same installation." : " will be disconnected. A connecting player cannot be banned until registered."),
            "REMOVE", UITheme.ButtonStyle.Danger, () =>
            {
                if (room == null || !room.Active) return;
                if (!room.RemoveMember(actor, connection))
                    MenuDialog.Open("Player unavailable", "The connection changed, the player left, or the lobby's removal limit was reached.", "CLOSE", UITheme.ButtonStyle.Primary, null, null);
            }, "CANCEL");
    }

    private void Update()
    {
        if (room == null || !room.Active || room.State.deploying || room.State.countdown >= 0)
        { if (dialog != null) dialog.Close(); return; }
        if (chat && input != null && dialog != null)
        {
            float occlusion = input.isFocused ? Browser.KeyboardOcclusion : 0f;
            dialog.SetKeyboardOcclusion(occlusion);
            bool compactCompose = input.isFocused && (occlusion > .12f || TouchScreenKeyboard.visible);
            if (compactCompose != composing)
            {
                composing = compactCompose;
                foreach (RectTransform part in new[] { chatHistory, chatQuick, chatLog })
                    if (part != null) part.gameObject.SetActive(!composing);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(dialog.Panel);
            }
        }
        if (room.State.revision == lastRevision) return;
        if (chat) RefreshChat();
        else RefreshPlayers();
    }
}
