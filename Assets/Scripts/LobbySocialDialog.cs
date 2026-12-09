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
    private readonly Text[] lines = new Text[LobbySocialRules.HistoryLimit];
    private int lastRevision = -1;
    private bool chat;
    private int selectedActor = -1;
    private Text playerLabel, muteLabel;
    private Button mute, remove, previous, next;

    public static void OpenChat(LobbyRoom room)
    {
        if (room == null || !room.Active || !room.LocalRegistered || MenuDialog.IsOpen) return;
        var modal = MenuDialog.Open("Squad comms", "Messages are visible to everyone in this lobby.", "DONE", UITheme.ButtonStyle.Primary, null, "CLOSE", null, 720);
        var panel = modal.gameObject.AddComponent<LobbySocialDialog>();
        panel.room = room; panel.dialog = modal; panel.chat = true;
        panel.BuildChat();
    }

    private void BuildChat()
    {
        var log = UITheme.NewImage("Recent messages", dialog.Content, UITheme.Field, UITheme.ControlRadius);
        UITheme.Size(log, 282);
        UITheme.Stack(log.gameObject, 2, new RectOffset(12, 12, 6, 6));
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = UITheme.NewLabel(log.transform, "", 17, UITheme.TextColor, TextAnchor.MiddleLeft, 32);
            lines[i].supportRichText = false;
            lines[i].horizontalOverflow = HorizontalWrapMode.Wrap;
            lines[i].verticalOverflow = VerticalWrapMode.Truncate;
        }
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
        var quick = UITheme.NewRect("Quick messages", dialog.Content);
        UITheme.Columns(quick.gameObject, UITheme.Space2);
        UITheme.Size(quick, 44);
        foreach (string message in new[] { "Hello!", "Ready!", "One more?", "Good game!" })
        {
            string value = message;
            UITheme.NewButton(quick, message, UITheme.ButtonStyle.Secondary, () => Send(value), 17, 44);
        }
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
        int index = 0;
        foreach (var line in room.State.social)
        {
            if (!room.VisibleSocial(line) || index >= lines.Length) continue;
            lines[index].text = LobbyRoom.FormatSocial(line);
            lines[index].color = line.kind == LobbySocialRules.Message ? UITheme.TextColor :
                line.kind == LobbySocialRules.ReadyOn ? UITheme.Success : UITheme.MutedText;
            index++;
        }
        if (index == 0) { lines[0].text = "No messages yet. Say hello!"; lines[0].color = UITheme.MutedText; index = 1; }
        for (; index < lines.Length; index++) lines[index].text = "";
    }

    public static void OpenPlayers(LobbyRoom room)
    {
        if (room == null || !room.Active || MenuDialog.IsOpen) return;
        var modal = MenuDialog.Open("Squad management", room.IsHost ?
            "Mute chat locally or remove a player from this room." : "Mute a player's chat locally. Other players are unaffected.",
            "DONE", UITheme.ButtonStyle.Primary, null, "CLOSE", null, 660);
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
            Manager.ToggleLobbyMute(member.name);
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
            if ((member.registered || room.IsHost) && member.actor == selectedActor && member.actor != room.LocalActor) return member;
        return null;
    }

    private void Step(int direction)
    {
        var entries = room.State.members;
        int index = Array.FindIndex(entries, m => m.actor == selectedActor);
        if (index < 0 && direction < 0) index = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            index = (index + direction + entries.Length) % entries.Length;
            if ((entries[index].registered || room.IsHost) && entries[index].actor != room.LocalActor) { selectedActor = entries[index].actor; break; }
        }
        RefreshPlayers();
    }

    private void RefreshPlayers()
    {
        lastRevision = room.State.revision;
        var member = FindSelected();
        playerLabel.text = member == null ? "NO OTHER PLAYERS" : member.name + " / LV " + member.level;
        mute.interactable = member != null && member.registered;
        muteLabel.text = member != null && Manager.IsMuted(member.name) ? "UNMUTE CHAT" : "MUTE CHAT";
        if (remove != null) remove.interactable = member != null && room.CanManage;
        int others = 0;
        foreach (var entry in room.State.members) if ((entry.registered || room.IsHost) && entry.actor != room.LocalActor) others++;
        previous.interactable = next.interactable = others > 1;
    }

    private void ConfirmRemove()
    {
        var member = FindSelected();
        if (member == null || !room.CanManage) return;
        int actor = member.actor;
        string expectedName = member.name;
        // Close this panel first; a confirmation should not leave two modal scopes active
        // when a host starts a match or the selected player leaves.
        dialog.Close();
        MenuDialog.Open("Remove player?", TextRules.Escape(member.name) + " will be disconnected and blocked from rejoining this room using the same installation.",
            "REMOVE", UITheme.ButtonStyle.Danger, () =>
            {
                if (room == null || !room.Active) return;
                if (!room.RemoveMember(actor, expectedName))
                    MenuDialog.Open("Player unavailable", "The player left, changed identity, or the room's removal limit was reached.", "CLOSE", UITheme.ButtonStyle.Primary, null, null);
            }, "CANCEL");
    }

    private void Update()
    {
        if (room == null || !room.Active || room.State.deploying || room.State.countdown >= 0)
        { if (dialog != null) dialog.Close(); return; }
        if (room.State.revision == lastRevision) return;
        if (chat) RefreshChat();
        else if (FindSelected() == null) Step(1);
        else RefreshPlayers();
    }
}
