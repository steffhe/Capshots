using UnityEngine;
using UnityEngine.UI;

// The main menu's FRIENDS tab: built in code on first open, a panel docked on the left like the
// create and co-op tabs (DockLeft), holding the friends list (FriendsMenu). Like those tabs it's a
// screen of its own: LT / RT reach it, and B, Esc or BACK return to the front page.
public partial class Launcher
{
    private GameObject tabFriends;
    private RectTransform friendsPanel;
    private FriendsMenu friendsMenu;
    private const float FriendsWidth = 760f;

    private void OpenFriends()
    {
        if (tabFriends == null) BuildFriendsTab();
        TabCloseAll();
        tabFriends.SetActive(true);
        MenuNavigation.Focus(friendsMenu.Entry);
    }

    private void BuildFriendsTab()
    {
        Transform canvas = tabCreate.transform.parent;
        tabFriends = new GameObject("TabFriends", typeof(RectTransform));
        RectTransform root = (RectTransform)tabFriends.transform;
        root.SetParent(canvas, false);
        root.SetSiblingIndex(tabCreate.transform.GetSiblingIndex() + 1);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = root.offsetMax = Vector2.zero;

        Image panel = UITheme.NewImage("Friends", root, UITheme.Panel, UITheme.PanelRadius);
        friendsPanel = panel.rectTransform;
        friendsPanel.sizeDelta = new Vector2(FriendsWidth + CreatePadding * 2f, 700f);
        MakeDockedPanel(friendsPanel);
        VerticalLayoutGroup stack = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = UITheme.Space3;
        stack.padding = new RectOffset((int)CreatePadding, (int)CreatePadding, (int)CreatePadding, (int)CreatePadding);
        stack.childAlignment = TextAnchor.UpperLeft;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true;
        stack.childForceExpandHeight = false;
        ContentSizeFitter fit = panel.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        friendsMenu = FriendsMenu.Create(friendsPanel, TabOpenMain);
        if (topNav != null) friendsMenu.Up = topNav.Buttons[FriendsTab];
        tabFriends.SetActive(false);
    }
}
