using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// A modal keeps controller navigation and keyboard input isolated from the hangar controls.
public sealed class LobbySocialDialog : MonoBehaviour
{
    private LobbyRoom room;
    private MenuDialog dialog;
    private InputField input;
    private Text feedback;
    private int PageSize => lines.Length;
    private Text[] lines = new Text[6];
    private readonly System.Collections.Generic.List<LobbyRoom.SocialLine> visible = new System.Collections.Generic.List<LobbyRoom.SocialLine>(LobbySocialRules.LocalChatLimit);
    private bool activity;
    private int page;
    private Text historyPosition;
    private Button messagesTab, activityTab, older, newer;
    private int lastRevision = -1;
    private bool chat, composing;
    // The full chat log is showing (it owns read state while open)
    internal static bool ChatOpen { get; private set; }
    private RectTransform chatTabs, chatHistory, chatQuick, chatLog;
    private int selectedActor = -1, selectedConnection = -1;
    private Text playerLabel, muteLabel;
    private Button mute, remove, previous, next;

    public static void OpenChat(LobbyRoom room, bool compactOverride = false)
    {
        if (room == null || !room.Active || !room.LocalRegistered || MenuDialog.IsOpen) return;
        bool compact = compactOverride || Screen.width > Screen.height && (UITheme.IsPhone || Screen.height < 700);
        var modal = MenuDialog.Open("Squad comms", compact ? null : "Messages are visible to everyone in this lobby.", "DONE", UITheme.ButtonStyle.Primary, null, null, null, compact ? 940 : 760);
        modal.gameObject.AddComponent<LobbyHideBehind>();
        var panel = modal.gameObject.AddComponent<LobbySocialDialog>();
        panel.room = room; panel.dialog = modal; panel.chat = true;
        if (compact) panel.lines = new Text[3];
        panel.BuildChat();
    }

    private void BuildChat()
    {
        var tabs = chatTabs = UITheme.NewRect("Comms tabs", dialog.Content);
        UITheme.Columns(tabs.gameObject, UITheme.Space2); UITheme.Size(tabs, 44);
        messagesTab = UITheme.NewButton(tabs, "CHAT", UITheme.ButtonStyle.Primary, () => SelectHistory(false), 20, 44);
        activityTab = UITheme.NewButton(tabs, "SQUAD ACTIVITY", UITheme.ButtonStyle.Secondary, () => SelectHistory(true), 20, 44);
        var log = UITheme.NewImage("Recent messages", dialog.Content, UITheme.Field, UITheme.ControlRadius);
        chatLog = log.rectTransform;
        UITheme.Size(log, lines.Length * 52 + 14);
        UITheme.Stack(log.gameObject, 2, new RectOffset(12, 12, 6, 6));
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = UITheme.NewLabel(log.transform, "", 20, UITheme.TextColor, TextAnchor.MiddleLeft, 50);
            lines[i].supportRichText = false;
            lines[i].horizontalOverflow = HorizontalWrapMode.Wrap;
            lines[i].verticalOverflow = VerticalWrapMode.Truncate;
        }
        var nav = chatHistory = UITheme.NewRect("History pages", dialog.Content);
        UITheme.Columns(nav.gameObject, UITheme.Space2); UITheme.Size(nav, 40);
        older = UITheme.NewButton(nav, "OLDER", UITheme.ButtonStyle.Secondary, () => { page++; RefreshChat(); }, 18, 40);
        historyPosition = UITheme.NewLabel(nav, "", 17, UITheme.MutedText, TextAnchor.MiddleCenter, 40);
        newer = UITheme.NewButton(nav, "NEWER", UITheme.ButtonStyle.Secondary, () => { page = Mathf.Max(0, page - 1); RefreshChat(); }, 18, 40);
        var entry = UITheme.NewRect("Compose", dialog.Content);
        UITheme.Columns(entry.gameObject, UITheme.Space2);
        UITheme.Size(entry, 52);
        var field = UITheme.NewImage("Message", entry, UITheme.Field, UITheme.ControlRadius);
        input = field.gameObject.AddComponent<InputField>();
        input.targetGraphic = field;
        var text = UITheme.NewText("Text", field.transform, 20, UITheme.TextColor, TextAnchor.MiddleLeft);
        text.supportRichText = false;
        Inset(text.rectTransform);
        var placeholder = UITheme.NewText("Placeholder", field.transform, 18, UITheme.MutedText, TextAnchor.MiddleLeft);
        placeholder.text = "Write a message…";
        Inset(placeholder.rectTransform);
        input.textComponent = text;
        input.placeholder = placeholder;
        input.characterLimit = LobbySocialRules.MaxLength;
        input.lineType = InputField.LineType.SingleLine;
        input.onEndEdit.AddListener(value =>
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame))
                SendInput();
        });
        var send = UITheme.NewButton(entry, "SEND", UITheme.ButtonStyle.Primary, SendInput, 20, 52);
        var size = send.gameObject.GetComponent<LayoutElement>() ?? send.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = 116; size.flexibleWidth = 0;
        feedback = UITheme.NewLabel(dialog.Content, "", 16, UITheme.MutedText, TextAnchor.MiddleCenter, 24);
        var quick = chatQuick = UITheme.NewRect("Quick messages", dialog.Content);
        UITheme.Columns(quick.gameObject, UITheme.Space2);
        UITheme.Size(quick, 44);
        foreach (string message in new[] { "Hello!", "Ready!", "One more?", "Good game!" })
        {
            string value = message;
            UITheme.NewButton(quick, message, UITheme.ButtonStyle.Secondary, () => Send(value), 17, 44);
        }
        ChatOpen = true;
        room.SetChatReading(true);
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

    private void SelectHistory(bool showActivity)
    {
        activity = showActivity;
        page = 0;
        room.SetChatReading(!activity && page == 0);
        UITheme.StyleButton(messagesTab, activity ? UITheme.ButtonStyle.Secondary : UITheme.ButtonStyle.Primary, 20);
        UITheme.StyleButton(activityTab, activity ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, 20);
        RefreshChat();
    }

    private void RefreshChat()
    {
        lastRevision = room.State.revision;
        visible.Clear();
        foreach (var line in room.History(!activity))
            if (room.VisibleSocial(line)) visible.Add(line);
        int pages = Mathf.Max(1, (visible.Count + PageSize - 1) / PageSize);
        page = Mathf.Clamp(page, 0, pages - 1);
        room.SetChatReading(!activity && page == 0);
        int end = Mathf.Max(0, visible.Count - page * PageSize);
        int begin = Mathf.Max(0, end - PageSize);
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
            lines[0].text = activity ? "Squad activity will appear here." : "No messages yet. Say hello!";
            lines[0].color = UITheme.MutedText;
            index = 1;
        }
        for (; index < lines.Length; index++) lines[index].text = "";
        older.interactable = page + 1 < pages;
        newer.interactable = page > 0;
        historyPosition.text = (page == 0 ? "LATEST" : "PAGE " + (page + 1)) + " / " + visible.Count + (activity ? " EVENTS" : " MESSAGES");
        messagesTab.GetComponentInChildren<Text>().text = room.UnreadChat > 0 ? "CHAT (" + room.UnreadChat + ")" : "CHAT";
    }

    private void OnDestroy()
    {
        if (chat) ChatOpen = false;
        if (chat && room != null) room.SetChatReading(false);
    }

    public static void OpenPlayers(LobbyRoom room)
    {
        if (room == null || !room.Active || MenuDialog.IsOpen) return;
        var modal = MenuDialog.Open("Squad management", room.IsHost ?
            "Mute chat locally or remove a player from this room." : "Mute a player's chat locally. Other players are unaffected.",
            "DONE", UITheme.ButtonStyle.Primary, null, "CLOSE", null, 660);
        modal.gameObject.AddComponent<LobbyHideBehind>();
        var panel = modal.gameObject.AddComponent<LobbySocialDialog>();
        panel.room = room; panel.dialog = modal;
        panel.BuildPlayers();
    }

    private void BuildPlayers()
    {
        var selection = UITheme.NewRect("Player selector", dialog.Content);
        UITheme.Columns(selection.gameObject, UITheme.Space2);
        UITheme.Size(selection, 60);
        previous = UITheme.NewButton(selection, "<", UITheme.ButtonStyle.Secondary, () => Step(-1), 20, 56);
        playerLabel = UITheme.NewLabel(selection, "", 23, UITheme.TextColor, TextAnchor.MiddleCenter, 56);
        playerLabel.supportRichText = false;
        next = UITheme.NewButton(selection, ">", UITheme.ButtonStyle.Secondary, () => Step(1), 20, 56);
        mute = UITheme.NewButton(dialog.Content, "MUTE CHAT", UITheme.ButtonStyle.Secondary, () =>
        {
            var member = FindSelected();
            if (member == null) return;
            room.ToggleMute(member);
            RefreshPlayers();
        }, 20, 52);
        muteLabel = mute.GetComponentInChildren<Text>();
        if (room.IsHost)
            remove = UITheme.NewButton(dialog.Content, "REMOVE FROM ROOM", UITheme.ButtonStyle.Danger, ConfirmRemove, 20, 52);
        feedback = UITheme.NewLabel(dialog.Content, "", 17, UITheme.MutedText, TextAnchor.MiddleCenter, 40);
        Step(1);
    }

    private LobbyRoom.Member FindSelected()
    {
        foreach (var member in room.State.members)
            if ((member.registered || room.IsHost) && LobbySocialRules.SameConnection(member.actor, member.connection, selectedActor, selectedConnection) && member.actor != room.LocalActor) return member;
        return null;
    }

    private void Step(int direction)
    {
        var entries = room.State.members;
        int index = Array.FindIndex(entries, m => LobbySocialRules.SameConnection(m.actor, m.connection, selectedActor, selectedConnection));
        if (index < 0 && direction < 0) index = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            index = (index + direction + entries.Length) % entries.Length;
            if ((entries[index].registered || room.IsHost) && entries[index].actor != room.LocalActor) { selectedActor = entries[index].actor; selectedConnection = entries[index].connection; break; }
        }
        RefreshPlayers();
    }

    private void RefreshPlayers()
    {
        lastRevision = room.State.revision;
        var member = FindSelected();
        playerLabel.text = member == null ? "NO OTHER PLAYERS" : member.name + " / LV " + member.level;
        mute.interactable = member != null && member.registered;
        muteLabel.text = member != null && room.IsMuted(member) ? "UNMUTE CHAT" : "MUTE CHAT";
        if (remove != null) remove.interactable = member != null && room.CanManage;
        int others = 0;
        foreach (var entry in room.State.members) if ((entry.registered || room.IsHost) && entry.actor != room.LocalActor) others++;
        previous.interactable = next.interactable = others > 1;
    }

    private void ConfirmRemove()
    {
        var member = FindSelected();
        if (member == null || !room.CanManage) return;
        ConfirmRemoveMember(room, member, dialog);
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
        MenuDialog.Open("Remove player?", TextRules.Escape(member.name) + (registered ? " will be disconnected and blocked from rejoining this room using the same installation." : " will be disconnected. A connecting player cannot be banned until registered."),
            "REMOVE", UITheme.ButtonStyle.Danger, () =>
            {
                if (room == null || !room.Active) return;
                if (!room.RemoveMember(actor, connection))
                    MenuDialog.Open("Player unavailable", "The connection changed, the player left, or the room's removal limit was reached.", "CLOSE", UITheme.ButtonStyle.Primary, null, null);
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
                foreach (RectTransform part in new[] { chatTabs, chatHistory, chatQuick, chatLog })
                    if (part != null) part.gameObject.SetActive(!composing);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(dialog.Panel);
            }
        }
        if (room.State.revision == lastRevision) return;
        if (chat) RefreshChat();
        else if (FindSelected() == null) Step(1);
        else RefreshPlayers();
    }
}
