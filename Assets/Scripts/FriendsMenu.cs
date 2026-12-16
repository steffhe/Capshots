using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// The friends list, the page of the main menu's FRIENDS tab (built into its docked panel by
// Launcher.Friends): the player's own friend tag (with a copy button), adding a friend by tag,
// incoming requests (accept / decline), friends with their presence (CARD opens their player card,
// PlayerCardUI; JOIN when their lobby or match
// can be joined, remove) and sent requests (cancel), then BACK. Rows rebuild whenever Friends
// changes, and a controller's way round the page is wired by hand on each rebuild (row by row, left
// and right along a row, up from the top to the top bar), keeping the selected button's row. Local
// presentation only; the actions go through Friends, joining through Launcher.JoinFriend.
public class FriendsMenu : MonoBehaviour
{
    private const float RowHeight = 64f, ListHeight = 420f;
    private const string RowPrefix = "Friend:";

    // Up from the page's first row: the top bar's FRIENDS tab
    internal Selectable Up;

    private bool built;
    private Text tagText, message, empty;
    private Button copyButton, addButton, backButton;
    private InputField addField;
    private RectTransform list;

    // Where a controller starts on the page
    internal Selectable Entry => copyButton != null && copyButton.IsInteractable() ? copyButton : (Selectable)addButton;
    // A friend tag being typed (Esc leaves the field, not the tab)
    internal bool Typing => addField != null && addField.isFocused;

    public static FriendsMenu Create(RectTransform panel, UnityAction back)
    {
        FriendsMenu menu = panel.gameObject.AddComponent<FriendsMenu>();
        menu.Build(panel, back);
        return menu;
    }

    private void OnEnable()
    {
        if (!built) return;
        Show("", UITheme.MutedText);
        UITheme.SetLabel(copyButton, "COPY TAG");
        Friends.Watching = true;
        Friends.Changed -= Rebuild;
        Friends.Changed += Rebuild;
        Friends.Refresh();
        Rebuild();
    }

    private void OnDisable()
    {
        Friends.Changed -= Rebuild;
        Friends.Watching = false;
    }

    private void Build(Transform content, UnityAction back)
    {
        Text title = UITheme.NewText("Title", content, UITheme.MenuTitleSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        title.text = "FRIENDS";
        UITheme.SetFont(title, UITheme.FontRole.Display);
        UITheme.Size(title, 44f);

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
        addField.textComponent = UITheme.NewText("Text", field.transform, UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        addField.placeholder = UITheme.NewText("Placeholder", field.transform, UITheme.MenuHeadingSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        addField.lineType = InputField.LineType.SingleLine;
        addField.characterLimit = 40;
        addField.onValidateInput += (current, at, c) => TextRules.AllowedInName(c) ? c : '\0';
        UITheme.StyleInput(addField, "FRIEND TAG, LIKE NAME#1234");
        addField.onEndEdit.AddListener(_ =>
        {
            UnityEngine.InputSystem.Keyboard k = UnityEngine.InputSystem.Keyboard.current;
            if (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) AddFriend();
        });
        // A controller can't type here: the field is left out of its navigation, and ADD FRIEND with
        // nothing typed opens the field instead (bringing up an on-screen keyboard where there is one)
        Navigation none = addField.navigation;
        none.mode = Navigation.Mode.None;
        addField.navigation = none;
        addButton = UITheme.NewButton(add, "ADD FRIEND", UITheme.ButtonStyle.Secondary, AddFriend, UITheme.MenuLabelSize, 44f);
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

        backButton = UITheme.NewButton(content, "BACK", UITheme.ButtonStyle.Ghost, back, UITheme.MenuBodySize, 48f);
        built = true;
    }

    private void AddFriend()
    {
        if (addField == null) return;
        if (addField.text.Trim().Length == 0)
        {
            addField.Select();
            addField.ActivateInputField();
            Show("Type your friend's tag, like NAME#1234.", UITheme.MutedText);
            return;
        }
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

        // The selected row's button, to select again in the rebuilt list (or the row now in its place)
        Selectable current = MenuNavigation.Current;
        string keptRow = null;
        int keptRowIndex = -1, keptButton = 0;
        if (current != null && current.transform.IsChildOf(list))
        {
            Transform row = current.transform.parent;
            keptRow = row.name;
            keptButton = System.Array.IndexOf(row.GetComponentsInChildren<Button>(), current);
            keptRowIndex = FriendRows().FindIndex(r => r.name == keptRow);
        }

        for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);
        list.DetachChildren();
        if (!Friends.Available)
        {
            empty.text = CloudProfile.SignedIn
                ? "Connecting to friends..."
                : "Friends need an internet connection. They'll show up here once you're back online.";
            WireNavigation(keptRow, keptRowIndex, keptButton, current);
            return;
        }

        if (Friends.Incoming.Count > 0)
        {
            Section("REQUESTS");
            foreach (Friends.Entry e in Friends.Incoming)
            {
                Friends.Entry entry = e;
                RectTransform row = FriendRow("in" + entry.Id, entry.Name, "WANTS TO BE FRIENDS", UITheme.Accent);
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
                RectTransform row = FriendRow("friend" + entry.Id, entry.Name, entry.Status, entry.Online ? UITheme.Success : UITheme.MutedText);
                Action(row, "CARD", UITheme.ButtonStyle.Secondary, () => OpenCard(entry));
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
                RectTransform row = FriendRow("out" + entry.Id, entry.Name, "REQUEST SENT", UITheme.MutedText);
                Action(row, "CANCEL", UITheme.ButtonStyle.Ghost, () => Friends.Cancel(entry, Done));
            }
        }
        bool none = Friends.Incoming.Count + Friends.FriendList.Count + Friends.Outgoing.Count == 0;
        empty.text = none ? "No friends yet. Share your tag, or add a friend's tag above, to see when they're online and join their matches." : "";
        WireNavigation(keptRow, keptRowIndex, keptButton, current);
    }

    // The list's rows, top to bottom
    private List<Transform> FriendRows()
    {
        var rows = new List<Transform>();
        foreach (Transform child in list)
            if (child.name.StartsWith(RowPrefix)) rows.Add(child);
        return rows;
    }

    // A controller's way round the page, set out by hand: down through the tag, the add row, each
    // friend's buttons and BACK; left and right along a row; up from the top to the top bar
    private void WireNavigation(string keptRow, int keptRowIndex, int keptButton, Selectable previous)
    {
        var rows = new List<List<Selectable>>();
        if (copyButton.IsInteractable()) rows.Add(new List<Selectable> { copyButton });
        rows.Add(new List<Selectable> { addButton });
        int listStart = rows.Count;
        List<Transform> friendRows = FriendRows();
        foreach (Transform row in friendRows) rows.Add(new List<Selectable>(row.GetComponentsInChildren<Button>()));
        rows.Add(new List<Selectable> { backButton });

        for (int i = 0; i < rows.Count; i++)
        {
            for (int j = 0; j < rows[i].Count; j++)
            {
                Navigation nav = new Navigation { mode = Navigation.Mode.Explicit, wrapAround = false };
                nav.selectOnUp = i > 0 ? rows[i - 1][Mathf.Min(j, rows[i - 1].Count - 1)] : Up;
                if (i < rows.Count - 1) nav.selectOnDown = rows[i + 1][Mathf.Min(j, rows[i + 1].Count - 1)];
                if (j > 0) nav.selectOnLeft = rows[i][j - 1];
                if (j < rows[i].Count - 1) nav.selectOnRight = rows[i][j + 1];
                rows[i][j].navigation = nav;
            }
        }

        // The selected row was rebuilt (or removed): select its button again, or the row now in its place
        if (keptRow == null) return;
        int index = friendRows.FindIndex(r => r.name == keptRow);
        if (index < 0) index = Mathf.Min(keptRowIndex, friendRows.Count - 1);
        Selectable next = addButton;
        if (index >= 0)
        {
            List<Selectable> buttons = rows[listStart + index];
            next = buttons[Mathf.Clamp(keptButton, 0, buttons.Count - 1)];
        }
        if (MenuNavigation.Current == null || MenuNavigation.Current == previous) MenuNavigation.Focus(next);
    }

    private void Join(Friends.Entry entry)
    {
        Launcher launcher = Launcher.Instance;
        if (launcher == null || entry.Activity == null) return;
        string code = entry.Activity.c, region = entry.Activity.r;
        if (!launcher.JoinFriend(code, region))
            MenuDialog.Open("Can't join right now", "Wait for the current connection to finish, then try again.", "CLOSE", UITheme.ButtonStyle.Primary, null, null);
    }

    // The friend's player card from their last published presence (looks and facts; empty before
    // they've played this version)
    private static void OpenCard(Friends.Entry entry)
    {
        Friends.Activity a = entry.Activity ?? new Friends.Activity();
        int hat = Hats.IsValid(a.h) ? a.h : Hats.Cap;
        int face = Faces.IsValid(a.f) ? a.f : 0;
        int level = Mathf.Clamp(a.l, 0, 100000);
        PlayerCardUI.Open(entry.Name, (level > 0 ? "LEVEL " + level + "  ·  " : "") + entry.Status, hat, face, level,
            PlayerCardRules.Decode(a.p), false, true);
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

    private RectTransform FriendRow(string key, string name, string status, Color dot)
    {
        Image plate = UITheme.NewImage(RowPrefix + key, list, UITheme.Surface, UITheme.ControlRadius);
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
