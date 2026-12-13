using UnityEngine;
using UnityEngine.UI;

// The friends list, a MenuDialog opened from the main menu's FRIENDS tab (Launcher.Home): the
// player's own friend tag (with a copy button), adding a friend by tag, incoming requests (accept /
// decline), friends with their presence (JOIN when their lobby or match can be joined, remove) and
// sent requests (cancel). Rows rebuild whenever Friends changes. Local presentation only; the
// actions go through Friends, joining through Launcher.JoinFriend.
public class FriendsMenu : MonoBehaviour
{
    private const float RowHeight = 64f, ListHeight = 420f;

    private MenuDialog dialog;
    private Text tagText, message, empty;
    private Button copyButton;
    private InputField addField;
    private RectTransform list;

    public static void Open()
    {
        if (MenuDialog.IsOpen) return;
        MenuDialog dialog = MenuDialog.Open("FRIENDS", null, "DONE", UITheme.ButtonStyle.Primary, null, null, width: 760f);
        FriendsMenu menu = dialog.gameObject.AddComponent<FriendsMenu>();
        menu.dialog = dialog;
        menu.Build();
        Friends.Watching = true;
        Friends.Refresh();
        Friends.Changed += menu.Rebuild;
        dialog.BeforeClose += () =>
        {
            Friends.Watching = false;
            Friends.Changed -= menu.Rebuild;
        };
        menu.Rebuild();
    }

    private void OnDestroy()
    {
        Friends.Changed -= Rebuild;
        Friends.Watching = false;
    }

    private void Build()
    {
        Transform content = dialog.Content;

        RectTransform mine = Row(content, 52f);
        tagText = UITheme.NewText("Tag", mine, UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.MiddleLeft);
        tagText.supportRichText = false;
        UITheme.SetFont(tagText, UITheme.FontRole.Data);
        Flexible(tagText);
        copyButton = UITheme.NewButton(mine, "COPY TAG", UITheme.ButtonStyle.Secondary, () =>
        {
            if (string.IsNullOrEmpty(Friends.MyTag)) return;
            Browser.CopyText(Friends.MyTag);
            UITheme.SetLabel(copyButton, "TAG COPIED");
        }, UITheme.MenuLabelSize, 44f);
        UITheme.Size(copyButton, 44f, 150f);

        RectTransform add = Row(content, 52f);
        Image field = UITheme.NewImage("Friend Tag", add, UITheme.Field, 8f);
        field.raycastTarget = true;
        Flexible(field);
        addField = field.gameObject.AddComponent<InputField>();
        addField.targetGraphic = field;
        addField.textComponent = UITheme.NewText("Text", field.transform, 20, UITheme.TextColor, TextAnchor.MiddleLeft);
        addField.placeholder = UITheme.NewText("Placeholder", field.transform, 20, UITheme.MutedText, TextAnchor.MiddleLeft);
        addField.lineType = InputField.LineType.SingleLine;
        addField.characterLimit = 40;
        addField.onValidateInput += (current, at, c) => TextRules.AllowedInName(c) ? c : '\0';
        UITheme.StyleInput(addField, "FRIEND TAG, LIKE NAME#1234");
        addField.onEndEdit.AddListener(_ =>
        {
            UnityEngine.InputSystem.Keyboard k = UnityEngine.InputSystem.Keyboard.current;
            if (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) AddFriend();
        });
        Button addButton = UITheme.NewButton(add, "ADD FRIEND", UITheme.ButtonStyle.Secondary, AddFriend, UITheme.MenuLabelSize, 44f);
        UITheme.Size(addButton, 44f, 150f);

        message = UITheme.NewLabel(content, "", UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleLeft, 22f);

        Image frame = UITheme.NewImage("Friends", content, new Color(0f, 0f, 0f, 0.18f), UITheme.ControlRadius);
        UITheme.Size(frame, ListHeight);
        UITheme.NewScroll(frame.transform, out list, UITheme.Space2, true);
        empty = UITheme.NewLabel(frame.transform, "", UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleCenter);
        empty.horizontalOverflow = HorizontalWrapMode.Wrap;
        UITheme.Stretch(empty.rectTransform);
        empty.rectTransform.offsetMin = new Vector2(32f, 0f);
        empty.rectTransform.offsetMax = new Vector2(-32f, 0f);
        LayoutElement ignore = empty.GetComponent<LayoutElement>();
        if (ignore != null) ignore.ignoreLayout = true;
    }

    private void AddFriend()
    {
        if (addField == null || addField.text.Trim().Length == 0) return;
        Show("Sending request...", UITheme.MutedText);
        string typed = addField.text;
        Friends.Add(typed, problem =>
        {
            if (this == null) return;
            if (problem == null)
            {
                addField.text = "";
                Show("Request sent. They'll show up here once they accept.", UITheme.Success);
            }
            else Show(problem, UITheme.DangerText);
        });
    }

    private void Show(string text, Color color)
    {
        if (message == null) return;
        message.text = text;
        message.color = color;
    }

    // Each action's result: problems show under the add field
    private void Done(string problem)
    {
        if (this == null) return;
        if (problem != null) Show(problem, UITheme.DangerText);
    }

    private void Rebuild()
    {
        if (this == null || list == null) return;
        tagText.text = Friends.Available
            ? (string.IsNullOrEmpty(Friends.MyTag) ? "YOUR TAG: ..." : "YOUR TAG:  " + Friends.MyTag)
            : "YOUR TAG: NOT CONNECTED";
        copyButton.interactable = !string.IsNullOrEmpty(Friends.MyTag);

        for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);
        list.DetachChildren();
        if (!Friends.Available)
        {
            empty.text = CloudProfile.SignedIn
                ? "Connecting to friends..."
                : "Friends need an internet connection. They'll show up here once you're back online.";
            return;
        }

        if (Friends.Incoming.Count > 0)
        {
            Section("REQUESTS");
            foreach (Friends.Entry e in Friends.Incoming)
            {
                Friends.Entry entry = e;
                RectTransform row = FriendRow(entry.Name, "WANTS TO BE FRIENDS", UITheme.Accent);
                Action(row, "ACCEPT", UITheme.ButtonStyle.Secondary, () => Friends.Accept(entry, Done));
                Action(row, "DECLINE", UITheme.ButtonStyle.Ghost, () => Friends.Decline(entry, Done));
            }
        }
        if (Friends.FriendList.Count > 0)
        {
            Section($"FRIENDS  /  {Friends.OnlineCount} ONLINE");
            foreach (Friends.Entry e in Friends.FriendList)
            {
                Friends.Entry entry = e;
                RectTransform row = FriendRow(entry.Name, entry.Status, entry.Online ? UITheme.Success : UITheme.MutedText);
                if (entry.CanJoin)
                    Action(row, "JOIN", UITheme.ButtonStyle.Secondary, () => Join(entry));
                Action(row, "REMOVE", UITheme.ButtonStyle.Danger, () => ConfirmRemove(entry));
            }
        }
        if (Friends.Outgoing.Count > 0)
        {
            Section("SENT");
            foreach (Friends.Entry e in Friends.Outgoing)
            {
                Friends.Entry entry = e;
                RectTransform row = FriendRow(entry.Name, "REQUEST SENT", UITheme.MutedText);
                Action(row, "CANCEL", UITheme.ButtonStyle.Ghost, () => Friends.Cancel(entry, Done));
            }
        }
        bool none = Friends.Incoming.Count + Friends.FriendList.Count + Friends.Outgoing.Count == 0;
        empty.text = none ? "No friends yet. Share your tag, or add a friend's tag above, to see when they're online and join their matches." : "";
    }

    private void Join(Friends.Entry entry)
    {
        Launcher launcher = Launcher.Instance;
        if (launcher == null || entry.Activity == null) return;
        string code = entry.Activity.c, region = entry.Activity.r;
        dialog.Close();
        if (!launcher.JoinFriend(code, region))
            MenuDialog.Open("Can't join right now", "Wait for the current connection to finish, then try again.", "OK", UITheme.ButtonStyle.Primary, null, null);
    }

    private void ConfirmRemove(Friends.Entry entry)
    {
        MenuDialog.Open("Remove friend?", $"{entry.Name} will be removed from your friends list. You can add them again with their tag.",
            "REMOVE", UITheme.ButtonStyle.Danger, () => Friends.Remove(entry, Done));
    }

    private void Section(string title)
    {
        UITheme.SectionHeader(UITheme.NewLabel(list, title, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.LowerLeft, 28f));
    }

    private RectTransform FriendRow(string name, string status, Color dot)
    {
        Image plate = UITheme.NewImage("Friend", list, UITheme.Surface, UITheme.ControlRadius);
        RectTransform row = Lay(plate.rectTransform, RowHeight);
        row.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(16, 12, 10, 10);

        Image presence = UITheme.NewImage("Presence", row, dot, 6f);
        UITheme.Size(presence, 12f, 12f);

        RectTransform text = UITheme.NewRect("Text", row);
        Flexible(text);
        UITheme.Stack(text.gameObject, 0f);
        Text title = UITheme.NewLabel(text, name, UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.MiddleLeft, 24f);
        title.supportRichText = false;
        Text line = UITheme.NewLabel(text, status, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft, 18f);
        line.supportRichText = false;
        UITheme.SetFont(line, UITheme.FontRole.Body);
        return row;
    }

    private static void Action(RectTransform row, string label, UITheme.ButtonStyle style, UnityEngine.Events.UnityAction onClick)
    {
        Button b = UITheme.NewButton(row, label, style, onClick, UITheme.MenuLabelSize, 40f);
        UITheme.Size(b, 40f, 110f);
    }

    // A row laying its children left to right: fixed-width ones at their size, Flexible ones sharing the rest
    private static RectTransform Row(Transform parent, float height) => Lay(UITheme.NewRect("Row", parent), height);

    private static RectTransform Lay(RectTransform row, float height)
    {
        UITheme.Size(row, height);
        HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = UITheme.Space3;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        return row;
    }

    private static void Flexible(Component c)
    {
        LayoutElement e = c.GetComponent<LayoutElement>();
        if (e == null) e = c.gameObject.AddComponent<LayoutElement>();
        e.flexibleWidth = 1f;
        e.minHeight = e.preferredHeight = Mathf.Max(e.preferredHeight, 44f);
    }
}
