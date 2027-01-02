using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The Customize panel: the hat you wear, the face on your drone's screen (see Faces), the gun form
// you spawn holding (and its finish) your drone's skin (see DroneSkins) and your favourite emote (see EmoteWheel), each on its own tab
// (LB / RB step through them) as a grid of cards. Opened by
// the Customize tab in the main menu and the Customize button in the pause menu.
// Hats and faces unlock as you level up (see Hats, Faces): every one is listed, the locked ones
// dimmed with the level that unlocks them. A card shows whether it's equipped, NEW (unlocked since
// its card was last viewed), locked or being previewed. In the main menu, pointing at a hat or
// face (or clicking a locked one) shows it on the player model, a locked hat as a see-through grey
// preview; a locked one can never be equipped (MenuRules.CanEquip). Hat and face cards carry a small
// picture of the item (CosmeticIcons), dimmed while locked. The weapon cards use the guns'
// own images (cached as sprites).
// In the main menu the panel sits on the left, so the player model stays in view wearing what's
// picked, and can be turned round by dragging it (or with a controller's right stick; see
// MenuScenery.Turnable). In a match, a new hat shows on your drone at once.
public class CustomizeMenu : MenuPanel
{
    private Transform anchor;
    private MenuInputHints pauseHints;
    private GameObject mainButtons;
    private GameObject panel;
    private bool inMainMenu;
    private LobbyRoom lobbyRoom;
    private LobbyShowcase lobbyStage;
    private MenuDialog lobbyModal;
    private bool lobbyDocked, lobbyPreviewEnded, turning;
    private RectTransform lobbyPreviewRegion;
    private RawImage lobbyPreviewImage;
    private int turnTouchId = -1;
    private UnityEngine.InputSystem.Controls.TouchControl tabSwipe;
    private Vector2 tabSwipeStart;
    private int tabSwipeStartTab;
    private float lobbyTurnSpeed;
    private readonly List<ScrollRect> pageScrolls = new List<ScrollRect>();
    private readonly List<Card> visibleIconQueue = new List<Card>();
    private int iconQueueTab = -1, iconQueueFilter = -1, iconQueueIndex;
    private Vector2 iconQueuePosition, iconQueueSize;
    private bool HasLivePreview => inMainMenu || lobbyStage != null;
    private bool CanChangeSelection => !lobbyPreviewEnded && (lobbyModal == null || (lobbyRoom != null && lobbyRoom.CanEditPersonal));

    private Text levelText;
    private Text infoText;
    // The player body's gun, for the forms the starting gun can be
    private Weapon playerWeapon;

    private class Card
    {
        public int index;
        public Button button;
        public Text title;
        public Text description;
        public Image tag;
        // A hat's or face's picture (CosmeticIcons), filled in a frame at a time after the panel opens
        public Image icon;
        public bool iconAttempted;
        public RawImage gunImage;
        public int imageSlot = -1, imageFailures;
        public float retryAt;
        public Image rarityRail;
        public Text detail;
    }
    private readonly List<Card> hatCards = new List<Card>();
    private readonly List<Card> faceCards = new List<Card>();
    private readonly List<Card> gunCards = new List<Card>();
    private readonly List<Card> finishCards = new List<Card>();
    private bool finishes;
    private static int previewFinish = -1;
    internal static int DisplayFinish => previewFinish >= 0 ? previewFinish : GameSettings.GunFinish;
    // The drone skin shown on your model: one being looked at here, else the one worn
    private readonly List<Card> skinCards = new List<Card>();
    private static int previewSkin = -1;
    private int pinnedSkin = -1, newSkins, displayedSkins;
    // The Drone tab's second page: the hands (HandStyles), previewed the same way
    private bool handPage;
    private readonly List<Card> handCards = new List<Card>();
    private static int previewHands = -1;
    private int pinnedHands = -1, newHands, displayedHands;
    private UITheme.Tabs droneTabs;
    private Image handsNew;
    internal static int DisplayHands => previewHands >= 0 ? previewHands : GameSettings.HandStyle;
    internal static int DisplaySkin => previewSkin >= 0 ? previewSkin : GameSettings.DroneSkin;

    // The hat shown on the main menu's player model (-1: the hat worn), and the locked one last
    // clicked, which stays shown when the pointer moves off it
    private int previewing = -1;
    private int pinned = -1;
    private int pinnedFace = -1;
    private int previewedFace = -1;
    private int previewedWeapon = -1;
    // Keep each tab's NEW badges stable until the menu closes.
    private readonly HashSet<int> newHats = new(), newFaces = new();
    private readonly HashSet<int> displayedHats = new(), displayedFaces = new();
    // What was selected when the panel opened (its button), to go back to with a controller
    private Selectable returnTo;
    // In the main menu: a hint under the model saying it can be turned (see MenuScenery.Turnable)
    private Text turnHint;
    private Text previewLabel;
    // In the main menu, on the Faces tab: steps the model's face through its reactions, so they can be
    // seen without a match (back to normal when leaving the tab or closing)
    private Button reactionButton;
    private int previewedReaction;
    private static readonly FaceMood[] Reactions = { FaceMood.Normal, FaceMood.Hurt, FaceMood.Surprised, FaceMood.Happy, FaceMood.Win, FaceMood.CapLost, FaceMood.Tired, FaceMood.Focused };
    private static readonly string[] ReactionNames = { "NORMAL", "HURT", "SURPRISED", "HAPPY (KILL)", "WIN", "CAP LOST", "TIRED (LOW HEALTH)", "FOCUSED (SPRINT)" };

    private static readonly string[] TabNames = { "CAPS", "FACES", "WEAPON", "DRONE", "EMOTES" };
    private const int HatsTab = 0, FacesTab = 1, WeaponTab = 2, DroneTab = 3, EmoteTab = 4;
    private UITheme.Tabs tabs;
    private readonly List<GameObject> pages = new List<GameObject>();
    private int currentTab;
    private Image hatsNew, facesNew, weaponsNew, finishesNew, skinsNew;
    private UITheme.Tabs weaponTabs;
    private int newFinishes, displayedFinishes, pinnedFinish = -1;

    // Whether the panel is showing (the pause menu's B button leaves it to close itself)
    public override bool IsOpen => panel != null && panel.activeSelf;

    private const float PanelWidth = 680f;
    // On a phone the panel can be as short as PhoneMinHeight, so its cards and text stay larger
    private const float PanelHeight = 860f, PhoneMinHeight = 720f;
    private const float Margin = 32f;
    private const float CardHeight = 196f;
    // The hat or face picture at the top of a card
    private const float IconHeight = 82f;
    private Button filterButton, inspectButton;
    private bool closeup;
    private int cosmeticFilter;
    private readonly List<GridLayoutGroup> cosmeticGrids = new List<GridLayoutGroup>();
    private GridLayoutGroup weaponGrid, skinGrid, emoteGrid;
    private readonly List<Card> emoteCards = new List<Card>();
    private RectTransform lobbyActions, inventoryArea, doneRect;
    private float lastActionHeight=-1f;
    private bool compactLobbyFooter;
    private Button turnLeftButton, turnRightButton;
    private readonly Text[] emptyFilters = new Text[2];
    private const float GunCardHeight = 112f, EmoteCardHeight = 84f;
    // Gap between the screen's left edge and the panel, in the main menu
    private const float MainMenuMargin = 80f;

    // The guns' images as sprites, made once
    private static readonly Dictionary<Texture2D, Sprite> gunSprites = new Dictionary<Texture2D, Sprite>();

    // For the main menu: the panel goes on canvas, hideWhileOpen (the menu column) is hidden while
    // it's open. Open it with Open().
    public static CustomizeMenu CreateForMainMenu(Transform canvas, GameObject hideWhileOpen, GameObject buttonTemplate, Text labelTemplate)
    {
        GameObject holder = new GameObject("Customize Menu", typeof(RectTransform));
        RectTransform rect = (RectTransform)holder.transform;
        rect.SetParent(canvas, false);
        rect.SetAsLastSibling();
        UITheme.Stretch(rect);

        CustomizeMenu menu = holder.AddComponent<CustomizeMenu>();
        menu.inMainMenu = true;
        menu.Setup(rect, hideWhileOpen, buttonTemplate, labelTemplate);
        return menu;
    }

    // Reuse the complete collection and weapon UI, retaining only a lobby-specific preview adapter.
    internal static bool OpenForLobby(LobbyRoom room)
    {
        if (room == null || !room.CanEditPersonal || MenuDialog.IsOpen || Launcher.myProfile == null) return false;
        var stage = room.GetComponent<LobbyShowcase>();
        if (stage == null) return false;
        var modal = MenuDialog.Open("", "", null, UITheme.ButtonStyle.Primary, null, null);
        bool docked = stage.CanDockCosmetics;
        RectTransform safe = modal.UseCustomPanel(docked);
        var menu = modal.gameObject.AddComponent<CustomizeMenu>();
        menu.lobbyRoom=room; menu.lobbyStage=stage; menu.lobbyModal=modal; menu.lobbyDocked=docked;
        menu.Setup(safe, null, null, null);
        menu.lobbyPreviewRegion = UITheme.NewRect("Drone preview area", safe);
        menu.lobbyPreviewRegion.anchorMin = new Vector2(0, .74f);
        menu.lobbyPreviewRegion.anchorMax = Vector2.one;
        menu.lobbyPreviewRegion.offsetMin = new Vector2(12, 4);
        menu.lobbyPreviewRegion.offsetMax = new Vector2(-12, -8);
        var raw = new GameObject("Existing lobby camera", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        raw.transform.SetParent(menu.lobbyPreviewRegion, false);
        UITheme.Stretch(raw.rectTransform); raw.raycastTarget=false;
        var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
        fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent; fit.aspectRatio=2.9f;
        menu.lobbyPreviewImage=raw;
        menu.lobbyPreviewRegion.gameObject.SetActive(!docked);
        modal.BeforeClose=menu.FinishLobbyPreview;
        stage.BeginCosmeticPreview(docked?null:raw, docked);
        menu.Open();
        return true;
    }

    // For the pause menu (see SettingsMenu): the panel goes on the pause menu's anchor, and its
    // main buttons are hidden while it's open
    public static CustomizeMenu CreateForPause(GameObject host, Transform anchor, GameObject mainButtons, GameObject buttonTemplate, Text labelTemplate)
    {
        CustomizeMenu menu = host.AddComponent<CustomizeMenu>();
        menu.Setup(anchor, mainButtons, buttonTemplate, labelTemplate);
        return menu;
    }

    private void Setup(Transform anchor, GameObject mainButtons, GameObject buttonTemplate, Text labelTemplate)
    {
        this.anchor = anchor;
        this.mainButtons = mainButtons;
        this.buttonTemplate = buttonTemplate;
        this.labelTemplate = labelTemplate;
    }

    public void Open()
    {
        if (panel == null)
        {
            if (anchor == null) return;
            BuildPanel();
        }
        returnTo = MenuNavigation.Current;
        if (mainButtons != null) mainButtons.SetActive(false);
        panel.SetActive(true);
        if (pauseHints != null) pauseHints.gameObject.SetActive(true);
        if (inMainMenu) MenuScenery.Turnable = true;
        closeup = false;
        RefreshInspection();
        if (turnHint != null) turnHint.gameObject.SetActive(true);
        if (previewLabel != null) previewLabel.gameObject.SetActive(true);
        if (inspectButton != null) inspectButton.gameObject.SetActive(true);
        iconQueueTab = -1;
        foreach (Card card in finishCards) card.imageFailures = 0;
        newHats.Clear();
        newFaces.Clear();
        foreach (Card card in hatCards) if (GameSettings.IsNewHat(card.index)) newHats.Add(card.index);
        foreach (Card card in faceCards) if (GameSettings.IsNewFace(card.index)) newFaces.Add(card.index);
        newFinishes = GameSettings.NewFinishes;
        newSkins = GameSettings.NewSkins;
        newHands = GameSettings.NewHands;
        if (newFinishes != 0)
        {
            currentTab = WeaponTab;
            finishes = true;
        }
        else if (newSkins != 0 || newHands != 0)
        {
            currentTab = DroneTab;
            handPage = newSkins == 0;
        }
        else if (newHats.Count > 0) currentTab = HatsTab;
        else if (newFaces.Count > 0) currentTab = FacesTab;
        ShowTab(currentTab);
        FitToScreen();
        FocusEquipped();
    }

    // One budget for the main menu, pause and lobby. Only the active page can spend it.
    private void FillVisibleIcon()
    {
        if (currentTab == EmoteTab) return;
        ScrollRect scroll = pageScrolls[currentTab];
        RectTransform viewport = scroll.viewport;
        if (viewport == null || viewport.rect.height <= 0f) return;
        if (currentTab == DroneTab)
        {
            if (handPage)
            {
                foreach (Card card in handCards)
                    if (InView(card, viewport, 0f)) displayedHands |= (1 << card.index) & newHands;
                return;
            }
            foreach (Card card in skinCards)
                if (InView(card, viewport, 0f)) displayedSkins |= (1 << card.index) & newSkins;
            return;
        }
        if (currentTab == WeaponTab)
        {
            if (finishes) FillFinishImage(viewport);
            return;
        }
        Vector2 position = scroll.content.anchoredPosition, size = viewport.rect.size;
        if (iconQueueTab != currentTab || iconQueueFilter != cosmeticFilter ||
            (iconQueuePosition - position).sqrMagnitude > 4f || (iconQueueSize - size).sqrMagnitude > 1f)
        {
            visibleIconQueue.Clear();
            iconQueueIndex = 0;
            iconQueueTab = currentTab;
            iconQueueFilter = cosmeticFilter;
            iconQueuePosition = position;
            iconQueueSize = size;
            foreach (Card card in currentTab == FacesTab ? faceCards : hatCards)
            {
                if (card.icon == null || !card.button.gameObject.activeInHierarchy) continue;
                if (card.icon.sprite != null) RecordVisibleCard(card, viewport);
                else if (!card.iconAttempted && InView(card, viewport, CardHeight * .5f)) visibleIconQueue.Add(card);
            }
        }
        while (iconQueueIndex < visibleIconQueue.Count)
        {
            Card next = visibleIconQueue[iconQueueIndex++];
            if (!next.button.gameObject.activeInHierarchy || next.iconAttempted || next.icon.sprite != null) continue;
            next.iconAttempted = true;
            Sprite sprite = currentTab == FacesTab ? CosmeticIcons.Face(next.index) : CosmeticIcons.Hat(next.index);
            next.icon.sprite = sprite;
            next.icon.enabled = sprite != null;
            if (sprite != null) RecordVisibleCard(next, viewport);
            break;
        }
    }

    // A prefetched thumbnail outside the viewport must not consume its NEW badge.
    private void RecordVisibleCard(Card card, RectTransform viewport)
    {
        bool face = currentTab == FacesTab;
        if (!(face ? newFaces : newHats).Contains(card.index) || !InView(card, viewport, 0f)) return;
        (face ? displayedFaces : displayedHats).Add(card.index);
    }

    private static bool InView(Card card, RectTransform viewport, float margin)
    {
        RectTransform rect = (RectTransform)card.button.transform;
        float y = viewport.InverseTransformPoint(rect.TransformPoint(rect.rect.center)).y;
        return y >= viewport.rect.yMin - margin && y <= viewport.rect.yMax + margin;
    }

    // Batch progress on exit so a row of new thumbnails doesn't save prefs every frame.
    private void SaveDisplayedCosmetics()
    {
        GameSettings.MarkCosmeticsSeen(displayedHats, displayedFaces);
        displayedHats.Clear();
        displayedFaces.Clear();
        if (displayedSkins != 0)
        {
            GameSettings.SeenSkins |= displayedSkins;
            displayedSkins = 0;
        }
        if (displayedHands != 0)
        {
            GameSettings.SeenHands |= displayedHands;
            displayedHands = 0;
        }
        if (displayedFinishes == 0) return;
        GameSettings.SeenFinishes |= displayedFinishes;
        displayedFinishes = 0;
    }

    public override void Close()
    {
        EndCompare();
        if (HasLivePreview) ClearSweep();
        SaveDisplayedCosmetics();
        if (lobbyModal != null)
        {
            // All lobby exit paths use MenuDialog's guarded BeforeClose callback.
            lobbyModal.Close();
            return;
        }
        pinned = -1;
        Preview(-1);
        pinnedFace = -1;
        previewedFace = -1;
        if (inMainMenu) Launcher.PreviewFace(GameSettings.Face);
        if (inMainMenu) { MenuScenery.StopWeaponPreview(); MenuScenery.PreviewWeapon(-1); }
        previewedWeapon = -1;
        previewFinish = pinnedFinish = -1;
        ShowSkinPreview(-1, -1);
        if (panel != null) panel.SetActive(false);
        if (pauseHints != null) pauseHints.gameObject.SetActive(false);
        if (inMainMenu) MenuScenery.Turnable = false;
        closeup = false;
        RefreshInspection();
        if (inspectButton != null) inspectButton.gameObject.SetActive(false);
        if (turnHint != null) turnHint.gameObject.SetActive(false);
        if (previewLabel != null) previewLabel.gameObject.SetActive(false);
        if (reactionButton != null)
        {
            PreviewReaction(0);
            reactionButton.gameObject.SetActive(false);
        }
        if (mainButtons != null) mainButtons.SetActive(true);
        MenuNavigation.Focus(returnTo);
    }

    private void FinishLobbyPreview()
    {
        comparing = HoldingLook = pointerCompare = false;
        ClearSweep();
        SaveDisplayedCosmetics();
        previewFinish = pinnedFinish = -1;
        previewSkin = pinnedSkin = previewHands = pinnedHands = -1;
        if (lobbyPreviewEnded) return;
        lobbyPreviewEnded=true;
        try
        {
            OptionPicker.Close();
            if (lobbyStage != null) lobbyStage.EndCosmeticPreview();
        }
        finally
        {
            if (lobbyRoom != null && lobbyRoom.Active) lobbyRoom.GetComponent<LobbyRoomUI>()?.RestoreCosmeticPage();
        }
    }

    private void Update()
    {
        if (panel == null || !panel.activeSelf) { tabSwipe = null; return; }
        if (lobbyModal != null && (!CanChangeSelection || lobbyStage == null)) { Close(); return; }
        FitToScreen();
        // Unpausing hides the whole pause menu: go back to the main pause buttons for next time
        if (!anchor.gameObject.activeInHierarchy) { Close(); return; }
        UpdateComparison();
        if ((MenuDialog.IsOpen && lobbyModal == null) || OptionPicker.Showing) { tabSwipe = null; return; }
        // The lobby modal owns Back/Esc and focus restoration.
        if (lobbyModal == null && MenuNavigation.TakeBack()) { Close(); return; }
        FillVisibleIcon();
        UpdateTabSwipe();
        if (lobbyModal != null && !comparing) TurnLobbyPreview();
        if (turnHint != null) turnHint.text = MenuNavigation.UsingGamepad ? "RIGHT STICK · TURN     Y · COMPARE" :
            UITheme.IsPhone ? "DRAG TO TURN" : "DRAG · TURN     HOLD SHIFT · COMPARE";
        // LB / RB step through the tabs
        Gamepad pad = Gamepad.current;
        if (pad != null)
        {
            int step = pad.leftShoulder.wasPressedThisFrame ? -1 : pad.rightShoulder.wasPressedThisFrame ? 1 : 0;
            if (step != 0)
            {
                ShowTab(MenuRules.StepTab(currentTab, step, pages.Count));
                FocusEquipped();
            }
        }
        // In the main menu, Esc closes the panel (in a match it unpauses, closing it as above)
        Keyboard keyboard = Keyboard.current;
        if (inMainMenu && keyboard != null && keyboard.escapeKey.wasPressedThisFrame) Close();
    }

    private void UpdateTabSwipe()
    {
        var touch = Touchscreen.current;
        if (touch == null || currentTab >= pageScrolls.Count) { tabSwipe = null; return; }
        ScrollRect scroll = pageScrolls[currentTab];
        if (tabSwipe == null)
        {
            if (scroll == null || scroll.viewport == null) return;
            Rect bounds = Launcher.ScreenBounds(scroll.viewport);
            foreach (var finger in touch.touches)
            {
                if (!finger.press.wasPressedThisFrame || !bounds.Contains(finger.position.ReadValue())) continue;
                tabSwipe = finger;
                tabSwipeStart = finger.position.ReadValue();
                tabSwipeStartTab = currentTab;
                break;
            }
            return;
        }
        if (tabSwipeStartTab != currentTab) { tabSwipe = null; return; }
        if (tabSwipe.press.wasReleasedThisFrame)
        {
            Vector2 delta = (tabSwipe.position.ReadValue() - tabSwipeStart) * Browser.DisplayUnitsPerPixel;
            tabSwipe = null;
            if (Mathf.Abs(delta.x) < 70f || Mathf.Abs(delta.x) < Mathf.Abs(delta.y) * 1.5f) return;
            scroll.StopMovement();
            ShowTab(Mathf.Clamp(currentTab + (delta.x < 0f ? 1 : -1), 0, pages.Count - 1));
        }
        else if (!tabSwipe.press.isPressed) tabSwipe = null;
    }

    private void TurnLobbyPreview()
    {
        if(lobbyStage==null) return;
        float dt=Time.unscaledDeltaTime;
        bool InPreview(Vector2 point) => lobbyDocked
            ? Screen.safeArea.Contains(point) && !Launcher.ScreenBounds((RectTransform)panel.transform).Contains(point)
            : lobbyPreviewRegion!=null && Launcher.ScreenBounds(lobbyPreviewRegion).Contains(point);
        bool dragging=false;
        float step=0f;
        var touch=Touchscreen.current;
        if(touch!=null)
        {
            foreach(var finger in touch.touches)
            {
                if(finger.press.wasPressedThisFrame&&turnTouchId<0&&InPreview(finger.position.ReadValue()))
                    turnTouchId=finger.touchId.ReadValue();
                if(turnTouchId<0||finger.touchId.ReadValue()!=turnTouchId||!finger.press.isPressed) continue;
                dragging=true;step=MenuRules.PreviewTurnDegrees(finger.delta.ReadValue().x,.45f);break;
            }
            if(!dragging) turnTouchId=-1;
        }
        if(!dragging&&!TouchControls.UsingTouch)
        {
            var mouse=Mouse.current;
            if(mouse!=null)
            {
                if(mouse.leftButton.wasPressedThisFrame) turning=InPreview(mouse.position.ReadValue());
                if(!mouse.leftButton.isPressed) turning=false;
                dragging=turning;
                if(dragging) step=MenuRules.PreviewTurnDegrees(mouse.delta.ReadValue().x,.45f);
            }
            else turning=false;
        }
        else turning=false;
        float stick=Gamepad.current!=null&&MenuNavigation.UsingGamepad?Gamepad.current.rightStick.ReadValue().x:0f;
        lobbyTurnSpeed=MenuRules.PreviewSpinSpeed(lobbyTurnSpeed,step,dt,dragging,stick);
        if(GameSettings.ReducedMotion&&!dragging&&Mathf.Abs(stick)<=.15f) lobbyTurnSpeed=0f;
        lobbyStage.TurnCosmetic(dragging?step:lobbyTurnSpeed*dt);
    }

    #region Layout

    private void FitToScreen()
    {
        float parentScale = anchor.lossyScale.y;
        if (parentScale <= 0f) return;
        Rect safe = Screen.safeArea;
        int columns = UITheme.IsPhone || MenuRules.IsCompact(safe.width, safe.height) ? 2 : 3;
        if (lobbyModal == null) foreach (GridLayoutGroup grid in cosmeticGrids)
        {
            if (grid.constraintCount == columns) continue;
            grid.constraintCount = columns;
            float gridWidth = PanelWidth - Margin * 2f - 18f;
            grid.cellSize = new Vector2((gridWidth - (columns - 1) * UITheme.Space2) / columns, CardHeight);
        }
        if (lobbyModal != null)
        {
            bool docked=lobbyStage.CanDockCosmetics;
            if (docked!=lobbyDocked)
            {
                lobbyDocked=docked; turning=false; turnTouchId=-1; lobbyTurnSpeed=0f;
                lobbyPreviewRegion.gameObject.SetActive(!docked);
                lobbyModal.SetCustomPanelDocked(docked);
                lobbyStage.SetCosmeticPreviewLayout(lobbyPreviewImage,docked);
            }
            var rect=(RectTransform)panel.transform;
            float margin=12f*parentScale;
            float usableHeight=safe.height*(docked?1f:.74f)-2f*margin;
            float usableWidth=safe.width*(docked?.42f:1f)-2f*margin;
            float lobbyWidth=LobbyPresentationRules.CosmeticPanelWidth(usableWidth/parentScale);
            float lobbyHeight=LobbyPresentationRules.CosmeticPanelHeight(usableHeight/parentScale);
            float fit=Mathf.Max(.01f, MenuRules.FitScale(lobbyWidth,lobbyHeight,usableWidth/parentScale,usableHeight/parentScale));
            Vector2 dimensions=new Vector2(lobbyWidth,lobbyHeight);
            if ((rect.sizeDelta-dimensions).sqrMagnitude>.5f)
            {
                rect.sizeDelta=dimensions;
                iconQueueTab=-1;
            }
            float gridWidth=lobbyWidth-Margin*2f-18f;
            int lobbyColumns=UITheme.IsPhone || lobbyWidth<600f?2:3;
            foreach (GridLayoutGroup grid in cosmeticGrids)
            {
                Vector2 cell=new Vector2((gridWidth-(lobbyColumns-1)*UITheme.Space2)/lobbyColumns,CardHeight);
                if(grid.constraintCount!=lobbyColumns || (grid.cellSize-cell).sqrMagnitude>.5f)
                {grid.constraintCount=lobbyColumns;grid.cellSize=cell;}
            }
            if(weaponGrid!=null && Mathf.Abs(weaponGrid.cellSize.x-gridWidth)>.5f) weaponGrid.cellSize=new Vector2(gridWidth,GunCardHeight);
            if(skinGrid!=null && Mathf.Abs(skinGrid.cellSize.x-gridWidth)>.5f) skinGrid.cellSize=new Vector2(gridWidth,GunCardHeight);
            if(emoteGrid!=null && Mathf.Abs(emoteGrid.cellSize.x-gridWidth)>.5f) emoteGrid.cellSize=new Vector2(gridWidth,EmoteCardHeight);
            float actionHeight=LobbyPresentationRules.CosmeticActionHeight(parentScale*Browser.DisplayUnitsPerPixel,fit);
            bool compactFooter=LobbyPresentationRules.CompactCosmeticFooter(lobbyHeight,actionHeight);
            if (Mathf.Abs(actionHeight-lastActionHeight)>.5f || compactLobbyFooter!=compactFooter)
            {
                lastActionHeight=actionHeight; compactLobbyFooter=compactFooter;
                float doneHeight=Mathf.Max(52f,actionHeight);
                // On short screens keep Done alongside the preview actions, rather than
                // spending another entire row on it. Retain both information labels.
                doneRect.anchorMin=new Vector2(compactFooter?.76f:0f,0);
                doneRect.anchorMax=new Vector2(1,0);
                doneRect.offsetMin=new Vector2(compactFooter?4f:Margin,16);
                doneRect.offsetMax=new Vector2(-Margin,16+doneHeight);
                float infoBottom=compactFooter?20+doneHeight:24+doneHeight;
                infoText.rectTransform.offsetMin=new Vector2(Margin,infoBottom);
                infoText.rectTransform.offsetMax=new Vector2(-Margin,infoBottom+(compactFooter?24:28));
                float actionBottom=compactFooter?16:infoBottom+32;
                float rowHeight=compactFooter?doneHeight:actionHeight;
                lobbyActions.anchorMax=new Vector2(compactFooter?.76f:1f,0);
                lobbyActions.offsetMin=new Vector2(Margin,actionBottom);
                lobbyActions.offsetMax=new Vector2(compactFooter?-4f:-Margin,actionBottom+rowHeight);
                foreach (RectTransform action in lobbyActions)
                {
                    var le=action.GetComponent<LayoutElement>();
                    if (le!=null) { le.minHeight=rowHeight;le.preferredHeight=rowHeight; }
                }
                UITheme.SetLabel(turnLeftButton,compactFooter?"LEFT":"TURN −");
                UITheme.SetLabel(turnRightButton,compactFooter?"RIGHT":"TURN +");
                float labelBottom=compactFooter?infoBottom+28:actionBottom+actionHeight+4;
                previewLabel.rectTransform.offsetMin=new Vector2(Margin,labelBottom);
                previewLabel.rectTransform.offsetMax=new Vector2(-Margin,labelBottom+(compactFooter?24:30));
                inventoryArea.offsetMin=new Vector2(Margin,LobbyPresentationRules.CosmeticFooterHeight(actionHeight,compactFooter));
                iconQueueTab=-1;
            }
            rect.localScale=new Vector3(fit,fit,1);
            rect.pivot=docked?new Vector2(0,.5f):new Vector2(.5f,.5f);
            Vector2 center=new Vector2(docked?safe.xMin+margin:safe.center.x,
                docked?safe.center.y:safe.yMin+safe.height*.37f);
            if(RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)anchor,center,null,out Vector3 world))
                rect.position=world;
            if (docked) lobbyStage.SetDockedPreviewLeft(Launcher.ScreenBounds(rect).xMax/Mathf.Max(1f,Screen.width));
            return;
        }
        if (inMainMenu)
        {
            float margin = (UITheme.IsPhone ? MenuRules.MobileSideMargin : MainMenuMargin) * parentScale;
            float bottom = safe.yMin + MenuRules.MobileBottomClearance * parentScale;
            float top = safe.yMax - MenuRules.MobileTopClearance * parentScale;
            // Keep at least 38% of the safe width for the actual cosmetic preview.
            float roomWidth = (safe.width * 0.62f - margin) / parentScale, roomHeight = (top - bottom) / parentScale;
            RectTransform rect = (RectTransform)panel.transform;
            float mobileHeight = FitHeight(rect, roomWidth, roomHeight);
            float mobileFit = Mathf.Max(0.01f, MenuRules.FitScale(PanelWidth, mobileHeight, roomWidth, roomHeight));
            rect.localScale = new Vector3(mobileFit, mobileFit, 1f);
            if (RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)anchor,
                new Vector2(safe.xMin + margin, (top + bottom) * 0.5f), null, out Vector3 world))
                rect.position = world;
            PositionPreviewLabels(safe, rect, parentScale);
            return;
        }
        float width = safe.width / parentScale - (inMainMenu ? MainMenuMargin + 24f : 48f);
        float room = safe.height * 0.94f / parentScale;
        float scale = Mathf.Min(1f, width / PanelWidth, room / FitHeight((RectTransform)panel.transform, width, room));
        scale = Mathf.Max(0.01f, scale);
        if (!Mathf.Approximately(panel.transform.localScale.x, scale))
            panel.transform.localScale = new Vector3(scale, scale, 1f);
        Canvas canvas = panel.GetComponentInParent<Canvas>();
        Camera camera = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
        if (RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)anchor, safe.center, camera, out Vector3 safeCentre))
            panel.transform.position = safeCentre;
    }

    // Sets and returns the panel's height for the room it has
    private static float FitHeight(RectTransform rect, float roomWidth, float roomHeight)
    {
        float height = UITheme.IsPhone ? MenuRules.PhonePanelHeight(PanelWidth, roomWidth, roomHeight, PhoneMinHeight, PanelHeight) : PanelHeight;
        Vector2 size = new Vector2(PanelWidth, height);
        if (rect.sizeDelta != size) rect.sizeDelta = size;
        return height;
    }

    private void PositionPreviewLabels(Rect safe, RectTransform panelRect, float unit)
    {
        float left = Launcher.ScreenBounds(panelRect).xMax + 20f * unit;
        float right = safe.xMax - 20f * unit;
        float width = Mathf.Max(1f, (right - left) / unit);
        float fit = Mathf.Clamp(width / 420f, 0.01f, 1f);
        foreach (RectTransform label in new[] { previewLabel != null ? previewLabel.rectTransform : null,
            turnHint != null ? turnHint.rectTransform : null, reactionButton != null ? (RectTransform)reactionButton.transform : null,
            inspectButton != null ? (RectTransform)inspectButton.transform : null })
        {
            if (label == null) continue;
            float offset = label == (previewLabel != null ? previewLabel.rectTransform : null) ? 92f
                : label == (turnHint != null ? turnHint.rectTransform : null) ? 56f
                : label == (inspectButton != null ? (RectTransform)inspectButton.transform : null) ? 12f : 136f;
            label.localScale = new Vector3(fit, fit, 1f);
            if (RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)anchor,
                new Vector2((left + right) * 0.5f, safe.yMin + offset * unit * fit), null, out Vector3 position))
                label.position = position;
        }
    }

    internal bool TryGetDroneRegion(out Rect region)
    {
        region = default;
        if (!inMainMenu || !IsOpen || anchor == null) return false;
        float unit = anchor.lossyScale.y;
        Rect safe = Screen.safeArea;
        float left = Launcher.ScreenBounds((RectTransform)panel.transform).xMax + 20f * unit;
        float right = safe.xMax - 20f * unit;
        float bottom = safe.yMin + 56f * unit;
        foreach (RectTransform label in new[] { previewLabel != null ? previewLabel.rectTransform : null,
            turnHint != null ? turnHint.rectTransform : null, reactionButton != null ? (RectTransform)reactionButton.transform : null,
            inspectButton != null ? (RectTransform)inspectButton.transform : null })
            if (label != null && label.gameObject.activeInHierarchy)
                bottom = Mathf.Max(bottom, Launcher.ScreenBounds(label).yMax + 16f * unit);
        region = Rect.MinMaxRect(left, bottom, right, safe.yMax - MenuRules.MobileTopClearance * unit);
        return region.width > 0f && region.height > 0f;
    }

    private static readonly System.Random shuffle = new System.Random();
    private static readonly int Sweep = Shader.PropertyToID("_CapshotsPreviewSweep");
    private Button looksButton, compareButton;
    private bool pointerCompare, comparing;
    private int lastLook = -1, restoreLook;
    internal static bool HoldingLook { get; private set; }
    private const string LocksKey = "customize.shuffleLocks";
    private static readonly string[] Parts = { "CAP", "FACE", "FINISH", "DRONE", "FORM" };
    private int PartIndex => currentTab == WeaponTab && !finishes ? 4 : currentTab == EmoteTab ? 5 : currentTab;

    private int Equipped(int part)
    {
        switch (part)
        {
            case 0: return GameSettings.Hat;
            case 1: return GameSettings.Face;
            case 2: return GameSettings.GunFinish;
            case 3: return GameSettings.DroneSkin;
            case 5: return GameSettings.Emote;
            default: return StartingSlot();
        }
    }

    private void WardrobeHeader(RectTransform rect)
    {
        looksButton = UITheme.NewButton(rect, "LOADOUTS", UITheme.ButtonStyle.Secondary, OpenLooks, 17, 44f);
        UITheme.Place((RectTransform)looksButton.transform, new Vector2(0, 1), new Vector2(Margin, -24f), new Vector2(126f, 46f));
        if (!HasLivePreview) return;
        compareButton = UITheme.NewButton(rect, "HOLD TO COMPARE", UITheme.ButtonStyle.Secondary, () => {}, 15, 44f);
        UITheme.Place((RectTransform)compareButton.transform, new Vector2(0, 1), new Vector2(Margin + 134f, -24f), new Vector2(166f, 46f));
        var trigger = compareButton.gameObject.AddComponent<EventTrigger>();
        void Bind(EventTriggerType type, bool down)
        {
            var entry = new EventTrigger.Entry { eventID = type };
            entry.callback.AddListener(_ => pointerCompare = down);
            trigger.triggers.Add(entry);
        }
        Bind(EventTriggerType.PointerDown, true);
        Bind(EventTriggerType.PointerUp, false);
    }

    private void OpenLooks() => ShowLoadouts();

    // Render at most one cosmetic per frame, just like the Customize grids.
    // The picker owns this coroutine, so closing or replacing it cancels pending work.
    private static System.Collections.IEnumerator FillLoadoutIcons(List<(Image icon, int id, bool face)> pending)
    {
        foreach (var item in pending)
        {
            yield return null;
            if (item.icon == null) continue;
            Sprite sprite = item.face ? CosmeticIcons.Face(item.id) : CosmeticIcons.Hat(item.id);
            item.icon.sprite = sprite;
            item.icon.enabled = sprite != null;
        }
    }

    private static int LoadoutLayout()
    {
        Rect safe = Screen.safeArea;
        if (safe.width < safe.height * 1.15f) return 2;
        return UITheme.IsPhone || MenuRules.IsCompact(safe.width, safe.height) ? 1 : 0;
    }

    private void ShowLoadouts(int focusSlot = 0, int replacing = -1, int saved = -1)
    {
        if (!IsOpen || !CanChangeSelection) return;
        EndCompare();
        int layout = LoadoutLayout();
        bool stacked = layout == 2, compact = layout != 0;
        float sheetWidth = stacked ? 672f : compact ? 1080f : 988f;
        float cardWidth = sheetWidth - 48f;
        float slotStep = stacked ? 180f : 100f;
        float footer = 216f + slotStep * 3f;
        float buttonHeight = compact ? 72f : 52f;
        float actionWidth = stacked ? 292f : compact ? 156f : 112f;
        float right = cardWidth - 14f - actionWidth, left = right - actionWidth - 12f;
        float actionTop = stacked ? 92f : (92f - buttonHeight) * .5f;
        int actionFont = compact ? 21 : 17;
        void Back()
        {
            if (replacing >= 0 && IsOpen && CanChangeSelection) ShowLoadouts(replacing);
            else OptionPicker.Close();
        }
        void Resize()
        {
            if (layout != LoadoutLayout()) ShowLoadouts(focusSlot, replacing, saved);
        }
        RectTransform sheet = OptionPicker.OpenPanel(looksButton, "Loadouts",
            new Vector2(sheetWidth, footer + (stacked ? 212f : compact ? 124f : 112f)), Back, Resize);
        if (sheet == null) return;
        Weapon weapon = PlayerWeapon();
        int start = StartingSlot();
        Gun current = weapon != null && start >= 0 && start < weapon.loadout.Length ? weapon.loadout[start] : null;
        var rows = new List<Button[]>();
        Button initial = null;
        var thumbnails = new List<(Image icon, int id, bool face)>(8);
        Vector2 corner = new Vector2(0f, 1f);

        Text Line(Transform parent, string value, int size, Color color, float x, float y, float width)
        {
            Text label = UITheme.NewText("Label", parent, size, color, TextAnchor.MiddleLeft);
            label.supportRichText = false;
            label.text = value;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 12;
            label.resizeTextMaxSize = size;
            UITheme.Place(label.rectTransform, corner, new Vector2(x, -y), new Vector2(width, size + 8f));
            return label;
        }

        Button ActionButton(Transform parent, string title, UITheme.ButtonStyle style, float x, float y, float width, UnityAction click)
        {
            Button button = UITheme.NewButton(parent, title, style, click, actionFont, buttonHeight);
            UITheme.Place((RectTransform)button.transform, corner, new Vector2(x, -y), new Vector2(width, buttonHeight));
            return button;
        }

        Line(sheet, "LOADOUTS", 32, UITheme.TextColor, 24f, 18f, 260f);
        Button done = ActionButton(sheet, replacing >= 0 ? "BACK" : "DONE", UITheme.ButtonStyle.Secondary, sheetWidth - 168f, compact ? 2f : 12f, 144f, Back);
        rows.Add(new[] { done });
        Line(sheet, "SAVED ON THIS DEVICE", compact ? 19 : 16, UITheme.MutedText, 24f, 184f, 360f);
        if (saved >= 0) Line(sheet, $"SLOT {saved + 1:00} SAVED", 16, UITheme.Success, sheetWidth - 186f, 184f, 162f);

        // Use the same form artwork as Customize. The two bars sample the drone's shell and trim.
        void Contents(RectTransform card, int slot, Gun gun, bool active)
        {
            int Part(int part, int count)
            {
                int id = slot < 0 ? Equipped(part) : PlayerPrefs.GetInt(LookKey(slot, part), -1);
                return id >= 0 && id < count ? id : -1;
            }
            int hat = Part(0, Hats.Count), face = Part(1, Faces.Count);
            int finish = Part(2, GunFinishes.Count), skin = Part(3, DroneSkins.Count);
            Image tile = UITheme.NewImage("Weapon", card, UITheme.Field, UITheme.ControlRadius);
            UITheme.Place(tile.rectTransform, corner, new Vector2(14f, -12f), new Vector2(112f, 68f));
            if (gun != null && gun.image != null)
            {
                Image icon = UITheme.NewImage("Form", tile.transform, active ? UITheme.Accent : UITheme.TextColor, 0f);
                icon.sprite = GunSprite(gun.image);
                icon.type = Image.Type.Simple;
                icon.preserveAspect = true;
                UITheme.Place(icon.rectTransform, corner, new Vector2(8f, -5f), new Vector2(96f, 50f));
            }
            if (skin >= 0)
            {
                var look = DroneSkins.LookOf(skin);
                Image shell = UITheme.NewImage("Shell", tile.transform, DroneBody.SkinColor(look.ShellRgb), 2f);
                Image trim = UITheme.NewImage("Trim", tile.transform, DroneBody.SkinColor(look.TrimRgb), 2f);
                UITheme.Place(shell.rectTransform, corner, new Vector2(8f, -57f), new Vector2(68f, 5f));
                UITheme.Place(trim.rectTransform, corner, new Vector2(79f, -57f), new Vector2(25f, 5f));
            }
            void Thumbnail(int id, bool isFace, float x)
            {
                if (id < 0) return;
                Image frame = UITheme.NewImage(isFace ? "Face" : "Cap", card, UITheme.Field, UITheme.ControlRadius);
                UITheme.Place(frame.rectTransform, corner, new Vector2(x, -12f), new Vector2(64f, 68f));
                Image art = UITheme.NewImage("Artwork", frame.transform, Color.white, 0f);
                art.preserveAspect = true;
                art.type = Image.Type.Simple;
                art.enabled = false;
                UITheme.Place(art.rectTransform, corner, new Vector2(3f, -5f), new Vector2(58f, 58f));
                thumbnails.Add((art, id, isFace));
            }
            Thumbnail(hat, false, 134f);
            Thumbnail(face, true, 206f);
            float textWidth = (stacked || active ? cardWidth - 14f : left - 10f) - 284f;
            string caption = slot < 0 ? "CURRENT LOADOUT" : $"SLOT {slot + 1:00}";
            bool unavailable = gun == null || hat < 0 || face < 0 || skin < 0 || finish < 0 ||
                !IsUnlocked(hat) || !IsFaceUnlocked(face) || Launcher.myProfile.level < GunFinishes.UnlockLevel(finish) ||
                Launcher.myProfile.level < DroneSkins.UnlockLevel(skin);
            if (active && slot >= 0) caption += "   /   EQUIPPED";
            if (slot >= 0 && slot != replacing && unavailable) caption += "   /   SOME ITEMS UNAVAILABLE";
            if (slot == replacing && slot >= 0) caption += "   /   REPLACE THIS SLOT?";
            Line(card, caption, compact ? 18 : 15, slot >= 0 && (replacing == slot || unavailable) ? UITheme.Reward : active ? UITheme.Success : UITheme.AccentText,
                284f, 4f, textWidth);
            string form = gun != null ? gun.gunName : "Unavailable form";
            string finishName = finish >= 0 ? GunFinishes.Name(finish) : "Unavailable finish";
            Line(card, form.ToUpperInvariant() + "   /   " + finishName, compact ? 23 : 21, UITheme.TextColor, 284f, 29f, textWidth);
            string body = skin >= 0 ? DroneSkins.Name(skin) : "Unavailable drone";
            string cap = hat >= 0 ? Hats.Name(hat) : "Unavailable cap";
            string expression = face >= 0 ? Faces.Name(face) : "Unavailable face";
            Line(card, $"{body}  ·  {cap}  ·  {expression}", compact ? 20 : 17, UITheme.MutedText, 284f, 58f, textWidth);
        }

        for (int i = -1; i < 3; i++)
        {
            int slot = i;
            bool equipped = slot < 0;
            bool occupied = equipped || PlayerPrefs.HasKey(LookKey(slot, 0));
            string name = equipped ? current?.gunName : PlayerPrefs.GetString(LookKey(slot, 4) + ".name", "");
            Gun gun = weapon == null ? null : System.Array.Find(weapon.loadout, g => g != null && g.gunName == name);
            bool active = equipped || (occupied && current != null && gun == current);
            if (!equipped)
                for (int part = 0; active && part < 4; part++)
                    active = PlayerPrefs.GetInt(LookKey(slot, part), -1) == Equipped(part);

            Image plate = UITheme.NewImage(equipped ? "Equipped" : $"Slot {slot + 1}", sheet,
                active ? UITheme.SurfaceAlt : occupied ? UITheme.Surface : UITheme.Field, UITheme.ControlRadius);
            RectTransform card = plate.rectTransform;
            UITheme.Place(card, corner, new Vector2(24f, equipped ? -76f : -216f - slot * slotStep),
                new Vector2(cardWidth, equipped ? 92f : slotStep - 8f));
            if (active || (replacing == slot && !equipped))
            {
                Color rail = equipped ? UITheme.Accent : active ? UITheme.Success : UITheme.Reward;
                Image stripe = UITheme.NewImage("Status", card, rail, 2f);
                UITheme.Place(stripe.rectTransform, corner, new Vector2(0f, -8f),
                    new Vector2(5f, equipped ? 76f : slotStep - 24f));
            }
            if (occupied) Contents(card, slot, gun, active);
            else
            {
                Line(card, $"0{slot + 1}", 28, UITheme.MutedText, 51f, 27f, 60f);
                Line(card, "EMPTY SLOT", 18, UITheme.MutedText, 144f, 33f, 340f);
            }
            if (equipped) continue;
            if (active)
            {
                if (stacked) Line(card, "Matches your current loadout", 21, UITheme.Success, 24f, 110f, 550f);
                continue;
            }

            void Save()
            {
                if (!IsOpen || !CanChangeSelection) return;
                if (SaveLook(slot)) ShowLoadouts(slot, saved: slot);
                else OptionPicker.Close();
            }
            if (replacing == slot)
            {
                // A second tap at UPDATE must cancel. Controller submit also starts on Cancel.
                Button replace = ActionButton(card, "REPLACE", UITheme.ButtonStyle.Danger, left, actionTop, actionWidth, Save);
                Button cancel = ActionButton(card, "CANCEL", UITheme.ButtonStyle.Secondary, right, actionTop, actionWidth, Back);
                rows.Add(new[] { replace, cancel });
                initial = cancel;
            }
            else if (!occupied)
                rows.Add(new[] { ActionButton(card, "SAVE CURRENT", UITheme.ButtonStyle.Secondary, stacked ? left : cardWidth - 230f, actionTop, stacked ? 596f : 216f, Save) });
            else
            {
                Button use = ActionButton(card, "EQUIP", UITheme.ButtonStyle.Primary, left, actionTop, actionWidth, () =>
                {
                    OptionPicker.Close();
                    if (IsOpen && CanChangeSelection) ApplyLook(slot);
                });
                Button update = ActionButton(card, "UPDATE", UITheme.ButtonStyle.Secondary, right, actionTop, actionWidth, () => ShowLoadouts(slot, slot));
                rows.Add(new[] { use, update });
            }
            if (replacing < 0 && (initial == null || slot == focusSlot)) initial = rows[rows.Count - 1][0];
        }

        int mask = PlayerPrefs.GetInt(LocksKey, 0);
        var controls = new Button[Parts.Length + 1];
        Line(sheet, "SHUFFLE", compact ? 20 : 17, UITheme.TextColor, 24f, footer + 5f, 112f);
        Text hint = Line(sheet, "", compact ? 19 : 16, UITheme.MutedText, 146f, footer + 5f, sheetWidth - 170f);
        int columns = stacked ? 3 : 6;
        float step = (cardWidth + 8f) / columns;
        float ControlX(int index) => 24f + index % columns * step;
        float ControlTop(int index) => footer + 38f + index / columns * (buttonHeight + 8f);
        void RefreshLocks()
        {
            bool all = true;
            for (int j = 0; j < Parts.Length; j++)
            {
                bool keep = (mask & (1 << j)) != 0;
                all &= keep;
                UITheme.SetLabel(controls[j], (keep ? "KEEP " : "") + Parts[j]);
                UITheme.StyleButton(controls[j], keep ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, compact ? 20 : 16);
                UITheme.Inset(controls[j].transform.Find("Text") as RectTransform, 4f, 4f);
            }
            hint.text = all ? "Release a part to shuffle." : "Select the parts you want to keep.";
            controls[Parts.Length].interactable = !all;
            LinkLoadoutRows(rows);
        }
        for (int i = 0; i < Parts.Length; i++)
        {
            int part = i;
            controls[i] = ActionButton(sheet, Parts[i], UITheme.ButtonStyle.Secondary, ControlX(i), ControlTop(i), step - 8f, () =>
            {
                if (!IsOpen || !CanChangeSelection) return;
                mask ^= 1 << part;
                PlayerPrefs.SetInt(LocksKey, mask);
                PlayerPrefs.Save();
                RefreshLocks();
            });
        }
        controls[Parts.Length] = ActionButton(sheet, "SHUFFLE", UITheme.ButtonStyle.Primary, ControlX(Parts.Length), ControlTop(Parts.Length), step - 8f, () =>
        {
            OptionPicker.Close();
            if (IsOpen && CanChangeSelection) ApplyLook(-1);
        });
        for (int i = 0; i < controls.Length; i += columns)
            rows.Add(controls.Skip(i).Take(columns).ToArray());
        sheet.GetComponentInParent<OptionPicker>().StartCoroutine(FillLoadoutIcons(thumbnails));
        RefreshLocks();
        MenuNavigation.Focus(initial != null ? initial : done);
    }

    // Keep controller focus inside the sheet, skipping a disabled shuffle button.
    private static void LinkLoadoutRows(List<Button[]> rows)
    {
        Button At(int row, int column)
        {
            Button[] choices = rows[(row + rows.Count) % rows.Count];
            int last = choices.Length - 1;
            if (!choices[last].interactable) last--;
            return choices[Mathf.Clamp(column, 0, last)];
        }
        for (int row = 0; row < rows.Count; row++)
        {
            Button[] buttons = rows[row];
            for (int col = 0; col < buttons.Length; col++)
                buttons[col].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnUp = At(row - 1, col), selectOnDown = At(row + 1, col),
                    selectOnLeft = At(row, col - 1), selectOnRight = At(row, col + 1)
                };
        }
    }

    private bool SaveLook(int i)
    {
        if (!CanChangeSelection || !IsOpen) return false;
        Weapon weapon = PlayerWeapon();
        int slot = StartingSlot();
        if (weapon == null || slot < 0 || slot >= weapon.loadout.Length || weapon.loadout[slot] == null)
        {
            infoText.text = "STARTING FORM UNAVAILABLE";
            return false;
        }
        for (int part = 0; part < Parts.Length; part++)
            PlayerPrefs.SetInt(LookKey(i, part), Equipped(part));
        PlayerPrefs.SetString(LookKey(i, 4) + ".name", weapon.loadout[slot].gunName);
        PlayerPrefs.Save();
        infoText.text = "LOADOUT " + (i + 1) + " SAVED ON THIS DEVICE";
        return true;
    }

    private static string LookKey(int i, int part) => $"customize.look.{i}.{part}";

    private void ApplyLook(int slot)
    {
        if (!CanChangeSelection) return;
        bool skipped = false;
        int locks = PlayerPrefs.GetInt(LocksKey, 0);
        int level = Launcher.myProfile.level;
        int Pick(int part, int count, System.Func<int, bool> allowed)
        {
            int worn = Equipped(part);
            if (slot >= 0)
            {
                int saved = PlayerPrefs.GetInt(LookKey(slot, part), -1);
                if (saved >= 0 && saved < count && allowed(saved)) return saved;
                skipped = true;
                return worn;
            }
            if ((locks & (1 << part)) != 0) return worn;
            int pick = worn, choices = 0;
            for (int i = 0; i < count; i++)
                if (i != worn && allowed(i) && shuffle.Next(++choices) == 0) pick = i;
            return pick;
        }
        hoveredLook = lastLook = pinned = pinnedFace = previewedFace = previewing = previewedWeapon = -1;
        previewFinish = pinnedFinish = previewSkin = pinnedSkin = previewHands = pinnedHands = -1;
        GameSettings.Hat = Pick(0, Hats.Count, IsUnlocked);
        GameSettings.Face = Pick(1, Faces.Count, IsFaceUnlocked);
        GameSettings.GunFinish = Pick(2, GunFinishes.Count, id => level >= GunFinishes.UnlockLevel(id));
        GameSettings.DroneSkin = Pick(3, DroneSkins.Count, id => level >= DroneSkins.UnlockLevel(id));
        Weapon weapon = PlayerWeapon();
        if (weapon != null)
        {
            string name = slot >= 0 ? PlayerPrefs.GetString(LookKey(slot, 4) + ".name", "") : "";
            int form = slot >= 0 ? System.Array.FindIndex(weapon.loadout, gun => gun != null && gun.gunName == name)
                : Pick(4, weapon.loadout.Length, i => weapon.loadout[i] != null);
            if (form < 0) skipped = true;
            else if (form < weapon.loadout.Length && form != StartingSlot())
                GameSettings.StartingGun = weapon.loadout[form].gunName;
        }
        else skipped = true;
        if (lobbyStage != null)
        {
            ResetLobbyCosmeticPreview();
            lobbyStage.PreviewWeaponForm(-1);
        }
        else if (inMainMenu)
        {
            PlayerCap.AttachToSceneHeads(PlayerCap.LogoColor, GameSettings.Hat);
            Launcher.PreviewFace(GameSettings.Face);
            Launcher.PreviewSkin(GameSettings.DroneSkin, GameSettings.HandStyle);
            MenuScenery.PreviewWeapon(-1);
        }
        Refresh();
        infoText.text = slot < 0 ? "SHUFFLED UNLOCKED ITEMS" : skipped ? "UNAVAILABLE ITEMS KEPT AS IS" : $"LOADOUT {slot + 1} EQUIPPED";
    }

    // While comparing, track focus without changing the visible model. An old
    // card can lose focus after the new card's enter event on a controller.
    private int hoveredLook = -1;
    private void TrackLook(int part, int id, bool entered)
    {
        if (part != PartIndex || !IsOpen || !CanChangeSelection) return;
        if (!entered && hoveredLook != id) return;
        hoveredLook = entered ? id : -1;
        int next = entered ? id : part == HatsTab ? pinned : part == FacesTab ? pinnedFace :
            part == DroneTab ? pinnedSkin : part == WeaponTab ? pinnedFinish : -1;
        if (comparing)
        {
            restoreLook = next;
            return;
        }
        if (part == WeaponTab) HoverFinish(next);
        else if (part == DroneTab) HoverSkin(next);
        else CompareLook(next);
    }

    private void CompareLook(int id)
    {
        switch (PartIndex)
        {
            case 0: Preview(id); break;
            case 1: PreviewFaceOption(id); break;
            case 2: previewFinish = id; break;
            case 3: ShowSkinPreview(id, pinnedSkin); break;
            case 4: PreviewGunOption(id); break;
        }
        Refresh();
    }

    private void EndCompare()
    {
        pointerCompare = false;
        if (!comparing) return;
        comparing = HoldingLook = false;
        CompareLook(restoreLook);
    }

    private readonly List<Renderer> litParts = new List<Renderer>();
    private MaterialPropertyBlock sweepBlock;
    private Transform litRoot;
    private float scanAt;

    // Never animate a shared material. Preserve the paint, team tint and other
    // per-renderer data when setting or clearing this one property.
    private void WriteSweep(float value)
    {
        foreach (Renderer part in litParts)
        {
            if (part == null) continue;
            sweepBlock ??= new MaterialPropertyBlock();
            part.GetPropertyBlock(sweepBlock);
            sweepBlock.SetFloat(Sweep, value);
            part.SetPropertyBlock(sweepBlock);
        }
    }

    private void ClearSweep()
    {
        WriteSweep(0f);
        litParts.Clear();
        litRoot = null;
    }

    private void LateUpdate()
    {
        if (!HasLivePreview || !IsOpen || GameSettings.ReducedMotion)
        {
            if (litParts.Count != 0) ClearSweep();
            return;
        }
        Transform root = lobbyStage != null ? lobbyStage.PreviewRoot : MenuScenery.PreviewRoot;
        if (root == null) { ClearSweep(); return; }
        if (root != litRoot || Time.unscaledTime >= scanAt)
        {
            ClearSweep();
            litRoot = root;
            scanAt = Time.unscaledTime + .25f;
            root.GetComponentsInChildren<Renderer>(false, litParts);
            litParts.RemoveAll(part => part.sharedMaterial == null || !part.sharedMaterial.HasProperty(Sweep));
        }
        WriteSweep(Mathf.Sin(Time.unscaledTime * .88f) * .95f);
    }

    private void UpdateComparison()
    {
        if (!HasLivePreview || currentTab == EmoteTab || (currentTab == DroneTab && handPage)) return;
        var pad = Gamepad.current;
        bool held = Application.isFocused && !OptionPicker.Showing && (pointerCompare ||
            (Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed) ||
            (pad != null && pad.buttonNorth.isPressed));
        if (!held) { EndCompare(); return; }
        if (comparing) return;
        int current = currentTab == HatsTab ? previewing : currentTab == FacesTab ? previewedFace :
            currentTab == DroneTab ? previewSkin : finishes ? previewFinish : previewedWeapon;
        int equipped = Equipped(PartIndex);
        int other = current >= 0 && current != equipped ? equipped : lastLook;
        if (other < 0 || other == current || (current < 0 && other == equipped)) return;
        restoreLook = current;
        comparing = HoldingLook = true;
        CompareLook(other);
    }

    private void BuildPanel()
    {
        panel = new GameObject("Customize", typeof(RectTransform), typeof(Image));
        RectTransform rect = (RectTransform)panel.transform;
        rect.SetParent(anchor, false);
        if (inMainMenu)
        {
            // On the left, so the player model stays in view
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(MainMenuMargin, 0f);
        }
        else
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
        }
        rect.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        Image background = panel.GetComponent<Image>();
        background.raycastTarget = true;
        UITheme.PanelChrome(background);
        // Fades in each time it opens
        UITheme.Reveal(panel);
        if (!inMainMenu && lobbyModal == null) pauseHints = MenuInputHints.AddPausePanel(anchor);

        levelText = UITheme.TextBand(rect, "Level", "", UITheme.MenuLabelSize, UITheme.MutedText, Margin + (HasLivePreview ? 308f : 136f), Margin, 24f, 46f, TextAnchor.MiddleRight);
        levelText.resizeTextForBestFit = true;
        levelText.resizeTextMinSize = 11;
        levelText.resizeTextMaxSize = levelText.fontSize;
        UITheme.SetFont(levelText, UITheme.FontRole.Data);
        levelText.raycastTarget = false;
        WardrobeHeader(rect);

        tabs = UITheme.NewTabs(rect, TabNames, ShowTab);
        RectTransform t = tabs.Root;
        t.anchorMin = new Vector2(0f, 1f);
        t.anchorMax = new Vector2(1f, 1f);
        t.pivot = new Vector2(0.5f, 1f);
        t.offsetMin = new Vector2(Margin - UITheme.Space4, -128f);
        t.offsetMax = new Vector2(-Margin, -84f);
        hatsNew = NewBadge(tabs.Buttons[HatsTab]);
        facesNew = NewBadge(tabs.Buttons[FacesTab]);
        weaponsNew = NewBadge(tabs.Buttons[WeaponTab]);
        skinsNew = NewBadge(tabs.Buttons[DroneTab]);
        Image rule = UITheme.NewImage("Tab Rule", rect, UITheme.Hairline, 0f);
        rule.rectTransform.anchorMin = new Vector2(0f, 1f);
        rule.rectTransform.anchorMax = new Vector2(1f, 1f);
        rule.rectTransform.pivot = new Vector2(0.5f, 1f);
        rule.rectTransform.offsetMin = new Vector2(Margin, -129f);
        rule.rectTransform.offsetMax = new Vector2(-Margin, -128f);

        // The next unlock sits below the inventory, as in the main menu's preview.
        infoText = UITheme.NewText("Info", rect, UITheme.MenuLabelSize, UITheme.Reward, TextAnchor.MiddleLeft);
        UITheme.Stretch(infoText.rectTransform);
        infoText.rectTransform.anchorMin = new Vector2(0f, 0f);
        infoText.rectTransform.anchorMax = new Vector2(1f, 0f);
        infoText.rectTransform.offsetMin = new Vector2(Margin, 98f);
        infoText.rectTransform.offsetMax = new Vector2(-Margin, 126f);

        RectTransform area = UITheme.NewRect("Pages", rect);
        inventoryArea=area;
        UITheme.Stretch(area);
        area.offsetMin = new Vector2(Margin, 138f);
        area.offsetMax = new Vector2(-Margin, -LobbyPresentationRules.CosmeticInventoryTop);
        filterButton = UITheme.NewButton(rect, "SHOW: ALL", UITheme.ButtonStyle.Secondary, () =>
        {
            string[] options = { "ALL", "OWNED", "LOCKED", "NEW", "EXCLUSIVE", "RARE AND ABOVE" };
            OptionPicker.Open(filterButton, options, cosmeticFilter, i =>
            {
                cosmeticFilter = i;
                Refresh();
                Canvas.ForceUpdateCanvases();
                iconQueueTab=-1;
                ScrollRect scroll = pageScrolls[currentTab];
                if (scroll != null) { scroll.StopMovement(); scroll.verticalNormalizedPosition = 1f; }
                if (lobbyModal != null) { ResetLobbyCosmeticPreview(); if (MenuNavigation.UsingGamepad) FocusEquipped(); }
            });
        }, UITheme.MenuLabelSize, 40f);
        UITheme.Row((RectTransform)filterButton.transform, 140f, 40f);
        ((RectTransform)filterButton.transform).offsetMin = new Vector2(Margin, ((RectTransform)filterButton.transform).offsetMin.y);
        ((RectTransform)filterButton.transform).offsetMax = new Vector2(-Margin, ((RectTransform)filterButton.transform).offsetMax.y);

        weaponTabs = UITheme.NewTabs(rect, new[] { "FORMS", "FINISHES" }, SwitchWeaponPage, false, UITheme.MenuLabelSize);
        UITheme.Row(weaponTabs.Root, 138f, 44f);
        weaponTabs.Root.offsetMin = new Vector2(Margin - UITheme.Space4, weaponTabs.Root.offsetMin.y);
        weaponTabs.Root.offsetMax = new Vector2(-Margin, weaponTabs.Root.offsetMax.y);
        finishesNew = NewBadge(weaponTabs.Buttons[1]);
        droneTabs = UITheme.NewTabs(rect, new[] { "SKINS", "HANDS" }, SwitchDronePage, false, UITheme.MenuLabelSize);
        UITheme.Row(droneTabs.Root, 138f, 44f);
        droneTabs.Root.offsetMin = new Vector2(Margin - UITheme.Space4, droneTabs.Root.offsetMin.y);
        droneTabs.Root.offsetMax = new Vector2(-Margin, droneTabs.Root.offsetMax.y);
        handsNew = NewBadge(droneTabs.Buttons[1]);

        RectTransform hats = NewGrid(NewPage(area, "Hats"), 3, CardHeight);
        foreach (int i in Hats.DisplayOrder()) AddHatCard(hats, i);
        RectTransform faces = NewGrid(NewPage(area, "Faces"), 3, CardHeight);
        foreach (int i in Faces.DisplayOrder()) AddFaceCard(faces, i);
        cosmeticGrids.Add(hats.GetComponent<GridLayoutGroup>());
        cosmeticGrids.Add(faces.GetComponent<GridLayoutGroup>());
        emptyFilters[HatsTab] = UITheme.NewLabel(hats.parent, "No caps match this filter.", UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleCenter, 64f);
        emptyFilters[FacesTab] = UITheme.NewLabel(faces.parent, "No faces match this filter.", UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleCenter, 64f);
        foreach (Text empty in emptyFilters) empty.gameObject.SetActive(false);
        RectTransform guns = NewGrid(NewPage(area, "Weapon"), 1, GunCardHeight);
        weaponGrid=guns.GetComponent<GridLayoutGroup>();
        Weapon weapon = PlayerWeapon();
        if (weapon != null)
        {
            for (int i = 0; i < weapon.loadout.Length; i++) AddGunCard(guns, i, weapon.loadout[i]);
        }

        foreach (int i in Enumerable.Range(0, GunFinishes.Count).OrderBy(GunFinishes.UnlockLevel)) AddFinishCard(guns, i);

        RectTransform skins = NewGrid(NewPage(area, "Drone"), 1, GunCardHeight);
        skinGrid = skins.GetComponent<GridLayoutGroup>();
        foreach (int i in Enumerable.Range(0, DroneSkins.Count).OrderBy(DroneSkins.UnlockLevel)) AddSkinCard(skins, i);
        for (int i = 0; i < HandStyles.Count; i++) AddHandCard(skins, i);

        RectTransform emotes = NewGrid(NewPage(area, "Emotes"), 1, EmoteCardHeight);
        emoteGrid = emotes.GetComponent<GridLayoutGroup>();
        for (int i = 0; i < HandVariants.Gestures; i++) AddEmoteCard(emotes, i);

        Button done = UITheme.NewButton(rect, "DONE", UITheme.ButtonStyle.Primary, Close, UITheme.MenuBodySize, 52f);
        RectTransform d = (RectTransform)done.transform;
        doneRect=d;
        d.anchorMin = new Vector2(0f, 0f);
        d.anchorMax = new Vector2(1f, 0f);
        d.pivot = new Vector2(0.5f, 0f);
        d.offsetMin = new Vector2(Margin, 32f);
        d.offsetMax = new Vector2(-Margin, 84f);

        if (lobbyModal != null)
        {
            // Same scrollable cards, filters, mastery and NEW badges; place preview actions
            // inside the modal panel so they remain usable on portrait and short displays.
            area.offsetMin = new Vector2(Margin, 222f);
            previewLabel = UITheme.NewText("Preview Label", rect, UITheme.MenuLabelSize, UITheme.TextColor, TextAnchor.MiddleCenter);
            previewLabel.rectTransform.anchorMin = new Vector2(0,0); previewLabel.rectTransform.anchorMax = new Vector2(1,0);
            previewLabel.rectTransform.offsetMin = new Vector2(Margin,186f); previewLabel.rectTransform.offsetMax = new Vector2(-Margin,218f);
            previewLabel.resizeTextForBestFit=true; previewLabel.resizeTextMinSize=12; previewLabel.resizeTextMaxSize=UITheme.MenuLabelSize;
            var actions=UITheme.NewRect("Preview actions", rect);
            lobbyActions=actions;
            actions.anchorMin=new Vector2(0,0); actions.anchorMax=new Vector2(1,0);
            actions.offsetMin=new Vector2(Margin,132f); actions.offsetMax=new Vector2(-Margin,178f);
            UITheme.Columns(actions.gameObject, UITheme.Space2);
            turnLeftButton=UITheme.NewButton(actions, "TURN −", UITheme.ButtonStyle.Secondary, () => lobbyStage?.TurnCosmetic(MenuRules.PreviewTurnDegrees(-1,30f)), UITheme.MenuBodySize, 46);
            turnRightButton=UITheme.NewButton(actions, "TURN +", UITheme.ButtonStyle.Secondary, () => lobbyStage?.TurnCosmetic(MenuRules.PreviewTurnDegrees(1,30f)), UITheme.MenuBodySize, 46);
            inspectButton=UITheme.NewButton(actions,"INSPECT",UITheme.ButtonStyle.Secondary,() => { closeup=!closeup; RefreshInspection(); },17,46);
            reactionButton=UITheme.NewButton(actions,"REACTION",UITheme.ButtonStyle.Secondary,() =>
            {
                if(currentTab==WeaponTab) lobbyStage?.PreviewFire();
                else OptionPicker.Open(reactionButton,ReactionNames,previewedReaction,PreviewReaction);
            },17,46);
            reactionButton.gameObject.SetActive(false);
        }
        if (inMainMenu)
        {
            previewLabel = UITheme.NewText("Preview Label", anchor, UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleCenter);
            UITheme.SetFont(previewLabel, UITheme.FontRole.Data);
            UITheme.Place(previewLabel.rectTransform, new Vector2(0.7f, 0f), new Vector2(0f, 92f), new Vector2(420f, 32f));
            previewLabel.rectTransform.pivot = new Vector2(0.5f, 0f);
            previewLabel.gameObject.SetActive(false);
            // Under the model, right of the panel
            turnHint = UITheme.NewText("Turn Hint", anchor, UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleCenter);
            turnHint.raycastTarget = false;
            UITheme.Place(turnHint.rectTransform, new Vector2(0.7f, 0f), new Vector2(0f, 56f), new Vector2(420f, 24f));
            turnHint.rectTransform.pivot = new Vector2(0.5f, 0f);
            turnHint.gameObject.SetActive(false);
            // Above the label, under the model
            reactionButton = UITheme.NewButton(anchor, "", UITheme.ButtonStyle.Secondary, () => { if (currentTab == WeaponTab) MenuScenery.AnimateWeaponPreview(); else OptionPicker.Open(reactionButton, ReactionNames, previewedReaction, PreviewReaction); }, UITheme.MenuLabelSize, 40f);
            UITheme.Place((RectTransform)reactionButton.transform, new Vector2(0.7f, 0f), new Vector2(0f, 136f), new Vector2(340f, 40f));
            ((RectTransform)reactionButton.transform).pivot = new Vector2(0.5f, 0f);
            reactionButton.gameObject.SetActive(false);
            inspectButton = UITheme.NewButton(anchor, "INSPECT", UITheme.ButtonStyle.Secondary, () =>
            {
                closeup = !closeup;
                RefreshInspection();
            }, UITheme.MenuLabelSize, 36f);
            UITheme.Place((RectTransform)inspectButton.transform, new Vector2(0.7f, 0f), new Vector2(0f, 12f), new Vector2(260f, 36f));
            ((RectTransform)inspectButton.transform).pivot = new Vector2(0.5f, 0f);
            inspectButton.gameObject.SetActive(false);
        }
        ShowTab(currentTab);
    }

    private static Image NewBadge(Button tab)
    {
        Image badge = UITheme.NewTag(tab.transform, "NEW", UITheme.Reward, UITheme.AccentInk, new Vector2(1f, 1f), new Vector2(4f, 2f));
        badge.gameObject.SetActive(false);
        return badge;
    }

    private RectTransform NewPage(RectTransform area, string name)
    {
        RectTransform page = UITheme.NewRect("Tab " + name, area);
        UITheme.Stretch(page);
        pages.Add(page.gameObject);
        ScrollRect scroll = UITheme.NewScroll(page, out RectTransform content, UITheme.Space2, true);
        if (UITheme.IsPhone)
        {
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.decelerationRate = .135f;
        }
        pageScrolls.Add(scroll);
        // Room round the cards for the selection frame
        content.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(2, 2, 2, 8);
        return content;
    }

    private static RectTransform NewGrid(RectTransform content, int columns, float cellHeight)
    {
        RectTransform grid = UITheme.NewRect("Grid", content);
        GridLayoutGroup g = grid.gameObject.AddComponent<GridLayoutGroup>();
        float width = PanelWidth - Margin * 2f - 18f;
        g.cellSize = new Vector2((width - (columns - 1) * UITheme.Space2) / columns, cellHeight);
        g.spacing = new Vector2(UITheme.Space2, UITheme.Space2);
        g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        g.constraintCount = columns;
        return grid;
    }

    private Card NewCosmeticCard(RectTransform grid, List<Card> list, int index, string title, float height, Sprite art, UnityAction onClick, string category = null)
    {
        Card card = new Card { index = index };
        card.button = UITheme.NewCard(grid, title, " ", UITheme.ButtonStyle.Secondary, () =>
        {
            if (comparing || !CanChangeSelection) return;
            int original = Equipped(PartIndex);
            onClick();
            if (original != Equipped(PartIndex)) lastLook = original;
            else if (index != original) lastLook = index;
        }, height, art, false, UITheme.MenuBodySize);
        card.title = card.button.transform.Find("Title").GetComponent<Text>();
        card.description = card.button.transform.Find("Description").GetComponent<Text>();
        // The state tag sits at the end of the description's line
        RectTransform desc = card.description.rectTransform;
        desc.offsetMax = new Vector2(-104f, desc.offsetMax.y);
        card.tag = UITheme.NewTag(card.button.transform, "", UITheme.Accent, UITheme.AccentInk, new Vector2(1f, 0f), new Vector2(-UITheme.Space3, UITheme.Space3));
        if (category != null)
        {
            // A picture of the hat or face at the top (filled in by FillVisibleIcon), the name under it
            card.icon = UITheme.NewImage("Icon", card.button.transform, Color.white, 0f);
            card.icon.type = Image.Type.Simple;
            card.icon.preserveAspect = true;
            card.icon.enabled = false;
            // Hung from the card's top (Place pivots on the anchor)
            UITheme.Place(card.icon.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(IconHeight * 1.6f, IconHeight));
            UITheme.Row(card.title.rectTransform, 18f + IconHeight, 34f);
            card.title.rectTransform.offsetMin = new Vector2(UITheme.Space2, card.title.rectTransform.offsetMin.y);
            card.title.rectTransform.offsetMax = new Vector2(-UITheme.Space2, card.title.rectTransform.offsetMax.y);
            card.title.alignment = TextAnchor.MiddleCenter;
            card.title.horizontalOverflow = HorizontalWrapMode.Wrap;
            card.title.verticalOverflow = VerticalWrapMode.Truncate;
            card.description.gameObject.SetActive(false);
            card.title.resizeTextForBestFit = true;
            card.title.resizeTextMinSize = 13;
            card.title.resizeTextMaxSize = UITheme.MenuBodySize;
            card.detail = UITheme.TextBand(card.button.transform, "Rarity", "", UITheme.MenuCaptionSize,
                UITheme.MutedText, UITheme.Space2, UITheme.Space2, IconHeight + 54f, 18f, TextAnchor.MiddleCenter);
            card.rarityRail = UITheme.NewImage("Rarity Rail", card.button.transform, UITheme.MutedText, 0f);
            RectTransform rail = card.rarityRail.rectTransform;
            rail.anchorMin = new Vector2(0f, 0f);
            rail.anchorMax = new Vector2(1f, 0f);
            rail.offsetMin = new Vector2(12f, 0f);
            rail.offsetMax = new Vector2(-12f, 3f);
            card.rarityRail.raycastTarget = false;
        }
        list.Add(card);
        return card;
    }

    private void AddHatCard(RectTransform grid, int hat)
    {
        Card card = NewCosmeticCard(grid, hatCards, hat, Hats.Name(hat), CardHeight, null, () => ClickHat(hat), "CAP");
        if (HasLivePreview) PointerHover.Add(card.button.gameObject, () => TrackLook(HatsTab, hat, true), () => TrackLook(HatsTab, hat, false));
    }

    private void AddFaceCard(RectTransform grid, int face)
    {
        Card card = NewCosmeticCard(grid, faceCards, face, Faces.Name(face), CardHeight, null, () => ClickFace(face), "FACE");
        if (HasLivePreview) PointerHover.Add(card.button.gameObject, () => TrackLook(FacesTab, face, true), () => TrackLook(FacesTab, face, false));
    }

    private void SwitchWeaponPage(int index)
    {
        if (currentTab != WeaponTab) return;
        EndCompare();
        hoveredLook = lastLook = -1;
        finishes = index == 1;
        previewFinish = pinnedFinish = -1;
        PreviewGunOption(-1);
        Refresh();
        ScrollRect page = pageScrolls[WeaponTab];
        page.StopMovement();
        Canvas.ForceUpdateCanvases();
        page.verticalNormalizedPosition = 1f;
        if (MenuNavigation.UsingGamepad) FocusEquipped();
    }

    private void SwitchDronePage(int index)
    {
        if (currentTab != DroneTab) return;
        EndCompare();
        hoveredLook = lastLook = -1;
        handPage = index == 1;
        ShowSkinPreview(-1, -1);
        ShowHandPreview(-1, -1);
        Refresh();
        ScrollRect page = pageScrolls[DroneTab];
        page.StopMovement();
        Canvas.ForceUpdateCanvases();
        page.verticalNormalizedPosition = 1f;
        if (MenuNavigation.UsingGamepad) FocusEquipped();
    }

    private void HoverFinish(int id)
    {
        if (!HasLivePreview || !CanChangeSelection || !IsOpen || currentTab != WeaponTab || !finishes) return;
        int shown = id < 0 ? pinnedFinish : id;
        if (shown == GameSettings.GunFinish) shown = -1;
        if (shown == previewFinish) return;
        if (!comparing && shown >= 0) lastLook = shown;
        previewFinish = shown;
        Refresh();
    }

    // At most one new render per frame. Menu and reward cards share the texture.
    private void FillFinishImage(RectTransform viewport)
    {
        int slot = StartingSlot();
        if (slot < 0) return;
        Card next = null;
        int visible = 0;
        foreach (Card card in finishCards)
        {
            if (!card.button.gameObject.activeInHierarchy || !InView(card, viewport, 0f)) continue;
            if (card.imageSlot == slot)
            {
                if (card.gunImage.enabled && card.gunImage.texture != null) visible |= 1 << card.index;
                if (card.gunImage.texture is RenderTexture existing && existing.IsCreated()) continue;
                if (card.imageFailures >= 3 || (card.imageFailures > 0 && Time.unscaledTime < card.retryAt)) continue;
            }
            // Give every visible card a first attempt before retrying a failed render.
            if (next == null || (next.imageFailures > 0 && card.imageFailures == 0)) next = card;
        }
        displayedFinishes |= visible & newFinishes;
        if (next == null) return;
        if (next.imageSlot != slot) next.imageFailures = 0;
        next.imageSlot = slot;
        Texture texture = CosmeticIcons.WeaponFinish(next.index);
        next.gunImage.texture = texture;
        next.gunImage.enabled = texture != null;
        if (texture is RenderTexture) next.imageFailures = 0;
        else
        {
            next.imageFailures++;
            next.retryAt = Time.unscaledTime + .5f * next.imageFailures;
        }
    }

    private void AddFinishCard(RectTransform grid, int id)
    {
        Card card = NewCosmeticCard(grid, finishCards, id, GunFinishes.Name(id).ToUpperInvariant(), GunCardHeight, null, () =>
        {
            if (!CanChangeSelection) return;
            if (Launcher.myProfile.level >= GunFinishes.UnlockLevel(id))
            {
                previewFinish = pinnedFinish = -1;
                GameSettings.GunFinish = id;
            }
            else if (HasLivePreview)
            {
                pinnedFinish = pinnedFinish == id ? -1 : id;
                previewFinish = pinnedFinish;
            }
            Refresh();
        });
        if (HasLivePreview) PointerHover.Add(card.button.gameObject, () => TrackLook(WeaponTab, id, true), () => TrackLook(WeaponTab, id, false));
        card.gunImage = new GameObject("Weapon", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        card.gunImage.transform.SetParent(card.button.transform, false);
        card.gunImage.raycastTarget = false;
        card.gunImage.enabled = false;
        UITheme.Place(card.gunImage.rectTransform, new Vector2(0f, .5f), new Vector2(10f, 0f), new Vector2(128f, 80f));
        foreach (Text label in new[] { card.title, card.description })
        {
            label.rectTransform.offsetMin = new Vector2(148f, label.rectTransform.offsetMin.y);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 12;
            label.resizeTextMaxSize = label.fontSize;
        }
        card.rarityRail = UITheme.NewImage("Finish rarity", card.button.transform, UITheme.MutedText, 1f);
        UITheme.Place(card.rarityRail.rectTransform, new Vector2(0f, .5f), new Vector2(4f, 0f), new Vector2(3f, 78f));
        card.rarityRail.raycastTarget = false;
        GunDesign.Finish[] roles = { GunDesign.Finish.Graphite, GunDesign.Finish.Gunmetal, GunDesign.Finish.Ceramic };
        for (int i = 0; i < roles.Length; i++)
        {
            Image swatch = UITheme.NewImage("Finish swatch", card.button.transform, GunParts.FinishColor(roles[i], id), 3f);
            swatch.raycastTarget = false;
            UITheme.Place(swatch.rectTransform, Vector2.one, new Vector2(-98f + i * 40f, -15f), new Vector2(36f, 28f));
        }
        card.title.rectTransform.offsetMax = new Vector2(-142f, card.title.rectTransform.offsetMax.y);
    }

    // A skin's card: a swatch of its shell (with its pattern) and trim, its name and rarity
    private void AddSkinCard(RectTransform grid, int id)
    {
        Card card = NewCosmeticCard(grid, skinCards, id, DroneSkins.Name(id).ToUpperInvariant(), GunCardHeight, null, () =>
        {
            if (!CanChangeSelection) return;
            if (Launcher.myProfile.level >= DroneSkins.UnlockLevel(id))
            {
                ShowSkinPreview(-1, -1);
                GameSettings.DroneSkin = id;
            }
            else if (HasLivePreview)
            {
                int pin = pinnedSkin == id ? -1 : id;
                ShowSkinPreview(pin, pin);
            }
            Refresh();
        });
        if (HasLivePreview) PointerHover.Add(card.button.gameObject, () => TrackLook(DroneTab, id, true), () => TrackLook(DroneTab, id, false));
        DroneSkins.Look look = DroneSkins.LookOf(id);
        card.gunImage = new GameObject("Shell swatch", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        card.gunImage.transform.SetParent(card.button.transform, false);
        card.gunImage.raycastTarget = false;
        card.gunImage.color = DroneBody.SkinColor(look.ShellRgb);
        UITheme.Place(card.gunImage.rectTransform, new Vector2(0f, .5f), new Vector2(14f, 0f), new Vector2(84f, 76f));
        Texture2D pattern = DroneBody.SkinPattern(id);
        if (pattern != null)
        {
            // Inks laid over the shell go on a picture of their own
            RawImage inks = card.gunImage;
            if (look.Cover)
            {
                inks = new GameObject("Shell pattern", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                inks.transform.SetParent(card.gunImage.transform, false);
                inks.raycastTarget = false;
                UITheme.Stretch(inks.rectTransform);
            }
            inks.texture = pattern;
            // The part of the shell that faces the camera, at the shape it has on the drone
            inks.uvRect = new Rect(-.165f * look.Tiling, .27f * look.Tiling, .33f * look.Tiling, .3f * look.Tiling);
        }
        Image trim = UITheme.NewImage("Trim swatch", card.button.transform, DroneBody.SkinColor(look.TrimRgb), 0f);
        trim.raycastTarget = false;
        UITheme.Place(trim.rectTransform, new Vector2(0f, .5f), new Vector2(102f, 0f), new Vector2(18f, 76f));
        foreach (Text label in new[] { card.title, card.description })
        {
            label.rectTransform.offsetMin = new Vector2(136f, label.rectTransform.offsetMin.y);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 12;
            label.resizeTextMaxSize = label.fontSize;
        }
        card.rarityRail = UITheme.NewImage("Skin rarity", card.button.transform, UITheme.MutedText, 1f);
        UITheme.Place(card.rarityRail.rectTransform, new Vector2(0f, .5f), new Vector2(4f, 0f), new Vector2(3f, 78f));
        card.rarityRail.raycastTarget = false;
    }

    // A hand style's card: its shell and inner colours, its name and rarity
    private void AddHandCard(RectTransform grid, int id)
    {
        Card card = NewCosmeticCard(grid, handCards, id, HandStyles.Name(id).ToUpperInvariant(), GunCardHeight, null, () =>
        {
            if (!CanChangeSelection) return;
            if (Launcher.myProfile.level >= HandStyles.UnlockLevel(id))
            {
                ShowHandPreview(-1, -1);
                GameSettings.HandStyle = id;
            }
            else if (HasLivePreview)
            {
                int pin = pinnedHands == id ? -1 : id;
                ShowHandPreview(pin, pin);
            }
            Refresh();
        });
        if (HasLivePreview) PointerHover.Add(card.button.gameObject, () => HoverHands(id), () => HoverHands(-1));
        HandStyles.Look look = HandStyles.LookOf(id);
        card.gunImage = new GameObject("Shell swatch", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        card.gunImage.transform.SetParent(card.button.transform, false);
        card.gunImage.raycastTarget = false;
        card.gunImage.texture = Texture2D.whiteTexture;
        UITheme.Place(card.gunImage.rectTransform, new Vector2(0f, .5f), new Vector2(14f, 0f), new Vector2(84f, 76f));
        Image inner = UITheme.NewImage("Inner swatch", card.button.transform, DroneBody.SkinColor(look.InnerRgb), 0f);
        inner.raycastTarget = false;
        UITheme.Place(inner.rectTransform, new Vector2(0f, .5f), new Vector2(102f, 0f), new Vector2(18f, 76f));
        foreach (Text label in new[] { card.title, card.description })
        {
            label.rectTransform.offsetMin = new Vector2(136f, label.rectTransform.offsetMin.y);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 12;
            label.resizeTextMaxSize = label.fontSize;
        }
        card.rarityRail = UITheme.NewImage("Hands rarity", card.button.transform, UITheme.MutedText, 1f);
        UITheme.Place(card.rarityRail.rectTransform, new Vector2(0f, .5f), new Vector2(4f, 0f), new Vector2(3f, 78f));
        card.rarityRail.raycastTarget = false;
    }

    private void HoverHands(int id)
    {
        if (!HasLivePreview || !CanChangeSelection || !IsOpen || currentTab != DroneTab || !handPage) return;
        ShowHandPreview(id < 0 ? pinnedHands : id, pinnedHands);
        Refresh();
    }

    private void ShowHandPreview(int shown, int pin)
    {
        pinnedHands = pin;
        if (shown == GameSettings.HandStyle) shown = -1;
        if (shown == previewHands) return;
        previewHands = shown;
        if (inMainMenu) Launcher.PreviewSkin(DisplaySkin, DisplayHands);
    }

    // Every emote is free. Picking one makes it the favourite and plays it on the model.
    private void AddEmoteCard(RectTransform grid, int id)
    {
        NewCosmeticCard(grid, emoteCards, id, HandVariants.GestureName(id), EmoteCardHeight, null, () =>
        {
            GameSettings.Emote = id;
            if (lobbyStage != null) lobbyStage.PreviewGesture(id);
            else if (inMainMenu) MenuScenery.PreviewGesture(id);
            Refresh();
        });
    }

    private void HoverSkin(int id)
    {
        if (!HasLivePreview || !CanChangeSelection || !IsOpen || currentTab != DroneTab) return;
        ShowSkinPreview(id < 0 ? pinnedSkin : id, pinnedSkin);
        Refresh();
    }

    // Shows a skin on the model (-1: the one worn) and remembers the locked one clicked last. The lobby
    // stage follows DisplaySkin by itself; the main menu's model is dressed here.
    private void ShowSkinPreview(int shown, int pin)
    {
        pinnedSkin = pin;
        if (shown == GameSettings.DroneSkin) shown = -1;
        if (shown == previewSkin) return;
        if (!comparing && shown >= 0) lastLook = shown;
        previewSkin = shown;
        if (inMainMenu) Launcher.PreviewSkin(DisplaySkin, DisplayHands);
    }

    private void AddGunCard(RectTransform grid, int slot, Gun gun)
    {
        string name = gun.gunName;
        Card card = NewCosmeticCard(grid, gunCards, slot, name, GunCardHeight, GunSprite(gun.image), () =>
        {
            if (!CanChangeSelection) return;
            GameSettings.StartingGun = name;
            if (lobbyStage != null) lobbyStage.PreviewWeaponForm(-1);
            PreviewGunOption(-1);
        });
        if (HasLivePreview) PointerHover.Add(card.button.gameObject, () => TrackLook(4, slot, true), () => TrackLook(4, slot, false));
    }

    private void PreviewGunOption(int slot)
    {
        if (!HasLivePreview || !CanChangeSelection || previewedWeapon == slot || currentTab != WeaponTab) return;
        if (!comparing && slot >= 0 && slot != StartingSlot()) lastLook = slot;
        previewedWeapon = slot;
        if (lobbyStage != null) lobbyStage.PreviewWeaponForm(slot);
        else MenuScenery.PreviewWeapon(slot);
        Refresh();
    }

    private static Sprite GunSprite(Texture2D image)
    {
        if (image == null) return null;
        if (!gunSprites.TryGetValue(image, out Sprite sprite) || sprite == null)
        {
            sprite = Sprite.Create(image, new Rect(0f, 0f, image.width, image.height), new Vector2(0.5f, 0.5f));
            gunSprites[image] = sprite;
        }
        return sprite;
    }

    // Shows reaction i (wrapping round) on the menu model's face
    private void PreviewReaction(int i)
    {
        previewedReaction = (i % Reactions.Length + Reactions.Length) % Reactions.Length;
        if (lobbyStage != null) lobbyStage.PreviewFaceReaction(Reactions[previewedReaction]);
        else Launcher.PreviewReaction(Reactions[previewedReaction]);
        if (reactionButton != null) UITheme.SetLabel(reactionButton, lobbyModal != null ? "REACTION" :
            UITheme.Option("REACTION", ReactionNames[previewedReaction]) + "  \u25BE");
    }

    private void ShowTab(int index)
    {
        if (pages.Count == 0) return;
        EndCompare();
        hoveredLook = lastLook = -1;
        int nextTab = (index % pages.Count + pages.Count) % pages.Count;
        if (currentTab == WeaponTab && nextTab != WeaponTab)
        {
            previewFinish = pinnedFinish = -1;
            if (lobbyStage != null) lobbyStage.StopPreviewFire();
            else if (inMainMenu) MenuScenery.StopWeaponPreview();
        }
        if (currentTab == DroneTab && nextTab != DroneTab)
        {
            ShowSkinPreview(-1, -1);
            ShowHandPreview(-1, -1);
        }
        currentTab = nextTab;
        if (lobbyModal != null) ResetLobbyCosmeticPreview();
        RefreshInspection();
        if (currentTab != WeaponTab && previewedWeapon >= 0)
        {
            previewedWeapon = -1;
            if (lobbyStage != null) lobbyStage.PreviewWeaponForm(-1);
            else if (inMainMenu) MenuScenery.PreviewWeapon(-1);
        }
        for (int i = 0; i < pages.Count; i++) pages[i].SetActive(i == currentTab);
        tabs.Select(currentTab, false);
        // The skin covers the whole drone and an emote needs it in view: no close-up of one part
        if (inspectButton != null && panel != null && panel.activeSelf) inspectButton.gameObject.SetActive(currentTab < DroneTab);
        if (inMainMenu) MenuScenery.CosmeticTabSelected = currentTab == HatsTab || currentTab == FacesTab;
        if (reactionButton != null)
        {
            bool faces = currentTab == FacesTab && panel != null && panel.activeSelf;
            if (!faces || !reactionButton.gameObject.activeSelf) PreviewReaction(0);
            bool weapons = currentTab == WeaponTab && panel != null && panel.activeSelf;
            if (weapons) UITheme.SetLabel(reactionButton, lobbyModal != null ? "FIRE" : "PREVIEW FIRING ANIMATION");
            else if (faces && lobbyModal != null) UITheme.SetLabel(reactionButton, "REACTION");
            reactionButton.gameObject.SetActive(faces || weapons);
        }
        Refresh();
    }

    // With a controller: start on what's equipped in the open tab
    private void RefreshInspection()
    {
        if (!HasLivePreview) return;
        if (currentTab >= DroneTab) closeup = false;
        if (lobbyStage != null)
        {
            if (closeup && currentTab == FacesTab)
            {
                lobbyTurnSpeed = 0f;
                turning = false;
                turnTouchId = -1;
            }
            lobbyStage.InspectCosmetic(closeup ? currentTab + 1 : 0);
        }
        else MenuScenery.InspectionPart = closeup ? currentTab + 1 : 0;
        if (inspectButton != null) UITheme.SetLabel(inspectButton, closeup ? "FULL DRONE" : lobbyModal != null ? "INSPECT" :
            currentTab == HatsTab ? "INSPECT CAP" : currentTab == FacesTab ? "INSPECT FACE" : "INSPECT WEAPON");
    }

    private void FocusEquipped()
    {
        List<Card> cards = currentTab == HatsTab ? hatCards : currentTab == FacesTab ? faceCards : currentTab == DroneTab ? handPage ? handCards : skinCards : currentTab == EmoteTab ? emoteCards : finishes ? finishCards : gunCards;
        int equipped = currentTab == HatsTab ? GameSettings.Hat : currentTab == FacesTab ? GameSettings.Face : currentTab == DroneTab ? handPage ? GameSettings.HandStyle : GameSettings.DroneSkin : currentTab == EmoteTab ? GameSettings.Emote : finishes ? GameSettings.GunFinish : StartingSlot();
        // Keep filtered-out items unread. On reopening, move to the next visible unlock.
        for (int i = cards.Count - 1; i >= 0; i--)
        {
            Card card = cards[i];
            bool fresh = currentTab == HatsTab ? newHats.Contains(card.index) :
                currentTab == FacesTab ? newFaces.Contains(card.index) :
                currentTab == DroneTab ? ((handPage ? newHands : newSkins) & (1 << card.index)) != 0 :
                currentTab == WeaponTab && finishes && (newFinishes & (1 << card.index)) != 0;
            if (!fresh || !card.button.gameObject.activeInHierarchy || !card.button.interactable) continue;
            ScrollRect page = pageScrolls[currentTab];
            page.StopMovement();
            Canvas.ForceUpdateCanvases();
            RectTransform rect = (RectTransform)card.button.transform;
            float center = page.content.InverseTransformPoint(rect.TransformPoint(rect.rect.center)).y;
            float range = page.content.rect.height - page.viewport.rect.height;
            float offset = page.content.rect.yMax - center - page.viewport.rect.height * .5f;
            page.verticalNormalizedPosition = range > 0f ? 1f - Mathf.Clamp01(offset / range) : 1f;
            MenuNavigation.Focus(card.button);
            return;
        }
        Selectable focus = filterButton != null && filterButton.gameObject.activeInHierarchy ? filterButton : null;
        foreach (Card card in cards)
        {
            if (!card.button.gameObject.activeInHierarchy || !card.button.interactable) continue;
            if (focus == null || focus == filterButton || card.index == equipped) focus = card.button;
        }
        MenuNavigation.Focus(focus);
    }

    #endregion

    #region Picking

    private static bool IsUnlocked(int hat) => Hats.IsUnlocked(hat, Launcher.myProfile.level, Hats.Earned(hat, Launcher.myProfile.outbreak));

    private static bool IsFaceUnlocked(int face) => Faces.IsUnlocked(face, Launcher.myProfile.level, Faces.Earned(face, Launcher.myProfile.outbreak));

    // What the preview under the model is: equipped, a preview, or a locked one (dimmed, with its level)
    private static string PreviewState(bool equipped, bool unlocked, int unlockLevel)
    {
        string tier = $"<color={UITheme.Hex(UITheme.CosmeticRarityColor(unlockLevel))}>{MenuRules.RarityName(unlockLevel)}</color>";
        if (equipped) return "  ·  " + tier + "  ·  EQUIPPED";
        if (unlocked) return "  ·  " + tier + "  ·  PREVIEW";
        return $"  ·  {tier}  ·  <color={UITheme.Hex(UITheme.MutedText)}>LOCKED  ·  {UnlockText(unlockLevel)}</color>";
    }

    // How a locked cosmetic unlocks: its level, or the secret an exclusive hat needs
    private static string UnlockText(int unlockLevel) => unlockLevel == Hats.Exclusive ? "SECRET" : "LVL " + unlockLevel;

    // An unlocked hat is put on; a locked one is previewed (in the main menu), and stays previewed
    private void ClickHat(int hat)
    {
        if (!CanChangeSelection) return;
        if (MenuRules.CanEquip(IsUnlocked(hat)))
        {
            pinned = -1;
            Preview(-1);
            GameSettings.Hat = hat;
        }
        else if (HasLivePreview)
        {
            pinned = hat;
            Preview(hat);
        }
    }

    // Unlocked hats use their normal appearance; locked hats use the translucent preview.
    private void Preview(int hat)
    {
        if (hat == GameSettings.Hat) hat = -1;
        if (!HasLivePreview || !CanChangeSelection || hat == previewing) return;
        if (!comparing && hat >= 0) lastLook = hat;
        previewing = hat;
        if (lobbyStage != null) lobbyStage.PreviewCosmetic(true, hat, hat >= 0 && !IsUnlocked(hat));
        else PlayerCap.AttachToSceneHeads(PlayerCap.LogoColor, hat >= 0 ? hat : GameSettings.Hat, hat >= 0 && !IsUnlocked(hat));
        Refresh();
    }

    // An unlocked face is put on; a locked one stays previewed until Customize closes or another
    // face is picked
    private void ClickFace(int face)
    {
        if (!CanChangeSelection) return;
        bool unlocked = IsFaceUnlocked(face);
        if (MenuRules.CanEquip(unlocked))
        {
            pinnedFace = -1;
            GameSettings.Face = face;
        }
        else if (HasLivePreview) pinnedFace = face;
        if (HasLivePreview) PreviewFaceOption(face);
        Refresh();
    }

    private void PreviewFaceOption(int index)
    {
        if (!CanChangeSelection) return;
        int fallback = pinnedFace >= 0 ? pinnedFace : GameSettings.Face;
        if (!comparing && index >= 0 && index != GameSettings.Face) lastLook = index;
        previewedFace = index >= 0 ? index : fallback;
        if (lobbyStage != null) lobbyStage.PreviewCosmetic(false, previewedFace, !IsFaceUnlocked(previewedFace));
        else Launcher.PreviewFace(previewedFace, !IsFaceUnlocked(previewedFace));
        Refresh();
    }

    // A new hat put on dresses the player model in it (Launcher), replacing any preview
    private void OnHatChanged()
    {
        previewing = pinned = -1;
        if (lobbyStage != null && CanChangeSelection) lobbyStage.PreviewCosmetic(true, GameSettings.Hat);
        Refresh();
    }

    private void ResetLobbyCosmeticPreview()
    {
        if (lobbyStage == null) return;
        pinned=previewing=pinnedFace=previewedFace=-1;
        lobbyStage.PreviewCosmetic(true,-1);
        lobbyStage.PreviewFaceReaction(FaceMood.Normal);
    }

    private void OnEnable()
    {
        GameSettings.HatChanged += OnHatChanged;
        GameSettings.StartingGunChanged += Refresh;
        GameSettings.FaceChanged += Refresh;
        GameSettings.GunFinishChanged += Refresh;
        GameSettings.DroneSkinChanged += Refresh;
        GameSettings.HandStyleChanged += Refresh;
    }

    private void OnDisable()
    {
        if (HasLivePreview)
        {
            comparing = HoldingLook = pointerCompare = false;
            ClearSweep();
        }
        SaveDisplayedCosmetics();
        if (inMainMenu) MenuScenery.Turnable = false;
        GameSettings.HatChanged -= OnHatChanged;
        GameSettings.StartingGunChanged -= Refresh;
        GameSettings.FaceChanged -= Refresh;
        GameSettings.GunFinishChanged -= Refresh;
        GameSettings.DroneSkinChanged -= Refresh;
        GameSettings.HandStyleChanged -= Refresh;
        if (HasLivePreview) previewFinish = pinnedFinish = previewSkin = pinnedSkin = previewHands = pinnedHands = -1;
    }

    #endregion

    #region States

    private void Refresh()
    {
        if (panel == null) return;
        scanAt = 0f;

        int level = Launcher.myProfile.level;
        levelText.text = "LEVEL " + level;
        if (filterButton != null)
        {
            filterButton.gameObject.SetActive(currentTab < WeaponTab);
            weaponTabs.Root.gameObject.SetActive(currentTab == WeaponTab);
            weaponTabs.Select(finishes ? 1 : 0, false);
            droneTabs.Root.gameObject.SetActive(currentTab == DroneTab);
            droneTabs.Select(handPage ? 1 : 0, false);
            string[] filterNames = { "ALL", "OWNED", "LOCKED", "NEW", "EXCLUSIVE", "RARE AND ABOVE" };
            UITheme.SetLabel(filterButton, "SHOW: " + filterNames[cosmeticFilter] + "  \u25BE");
        }
        if (compareButton != null) compareButton.gameObject.SetActive(currentTab != EmoteTab && !(currentTab == DroneTab && handPage));
        bool fresh = newFinishes != 0;
        weaponsNew.gameObject.SetActive(fresh);
        finishesNew.gameObject.SetActive(fresh);
        hatsNew.gameObject.SetActive(newHats.Count > 0);
        facesNew.gameObject.SetActive(newFaces.Count > 0);
        skinsNew.gameObject.SetActive(newSkins != 0 || newHands != 0);
        handsNew.gameObject.SetActive(newHands != 0);
        foreach (Card card in handCards)
        {
            card.button.gameObject.SetActive(handPage);
            if (!handPage) continue;
            int unlock = HandStyles.UnlockLevel(card.index);
            bool available = level >= unlock;
            ShowState(card, available, GameSettings.HandStyle == card.index, previewHands == card.index, (newHands & (1 << card.index)) != 0, unlock);
            card.rarityRail.color = UITheme.CosmeticRarityColor(unlock);
            Color shell = DroneBody.SkinColor(card.index == 0 ? DroneSkins.LookOf(GameSettings.DroneSkin).ShellRgb : HandStyles.LookOf(card.index).ShellRgb);
            card.gunImage.color = available || previewHands == card.index ? shell : new Color(shell.r, shell.g, shell.b, .55f);
            card.description.text = card.index == 0 ? "Follows your drone's skin" : MenuRules.RarityName(unlock) + (available ? "  ·  HANDS" : "  ·  LVL " + unlock);
        }
        foreach (Card card in skinCards)
        {
            card.button.gameObject.SetActive(!handPage);
            if (handPage) continue;
            int unlock = DroneSkins.UnlockLevel(card.index);
            bool available = level >= unlock;
            ShowState(card, available, GameSettings.DroneSkin == card.index, previewSkin == card.index,
                (newSkins & (1 << card.index)) != 0, unlock);
            card.rarityRail.color = UITheme.CosmeticRarityColor(unlock);
            card.description.text = MenuRules.RarityName(unlock) + (available ? "  ·  SHELL AND TRIM" : "  ·  LVL " + unlock);
            Color swatch = DroneBody.SkinColor(DroneSkins.LookOf(card.index).ShellRgb);
            float shown = available || previewSkin == card.index ? 1f : .55f;
            card.gunImage.color = new Color(swatch.r, swatch.g, swatch.b, shown);
            if (card.gunImage.transform.childCount > 0) card.gunImage.transform.GetChild(0).GetComponent<RawImage>().color = new Color(1f, 1f, 1f, shown);
        }

        foreach (Card card in emoteCards)
        {
            bool favourite = card.index == GameSettings.Emote;
            ShowState(card, true, favourite, false, false, 0);
            card.description.text = favourite ? "Your favourite" : "Pick as your favourite";
        }

        int worn = GameSettings.Hat;
        foreach (Card card in hatCards)
        {
            int unlock = Hats.UnlockLevel(card.index);
            bool unlocked = IsUnlocked(card.index);
            ShowState(card, unlocked, card.index == worn, card.index == previewing, newHats.Contains(card.index), unlock, Hats.Requirement(card.index));
        }
        int face = GameSettings.Face;
        foreach (Card card in faceCards)
        {
            int unlock = Faces.UnlockLevel(card.index);
            bool unlocked = IsFaceUnlocked(card.index);
            ShowState(card, unlocked, card.index == face, card.index == pinnedFace, newFaces.Contains(card.index), unlock, Faces.Requirement(card.index));
        }
        Weapon weapon = PlayerWeapon();
        int slot = StartingSlot();
        foreach (Card card in finishCards)
        {
            card.button.gameObject.SetActive(finishes);
            if (!finishes) continue;
            if (card.imageSlot != slot) card.gunImage.enabled = false;
            else card.gunImage.enabled = card.gunImage.texture != null;
            int unlock = GunFinishes.UnlockLevel(card.index);
            bool available = level >= unlock;
            ShowState(card, available, GameSettings.GunFinish == card.index, previewFinish == card.index,
                (newFinishes & (1 << card.index)) != 0, unlock);
            card.rarityRail.color = UITheme.CosmeticRarityColor(unlock);
            card.description.text = MenuRules.RarityName(unlock) + (available ? "  ·  ALL FORMS" : "  ·  LVL " + unlock);
            card.gunImage.color = available || previewFinish == card.index ? Color.white : new Color(.8f, .82f, .86f, .72f);
        }
        foreach (Card card in gunCards)
        {
            card.button.gameObject.SetActive(!finishes);
            ShowState(card, true, card.index == slot, false, false, 0);
            if (weapon != null)
            {
                Gun gun = weapon.loadout[card.index];
                int masterySlot = WeaponMastery.Slot(gun.gunName);
                card.title.text = masterySlot >= 0 ? $"{gun.gunName}  ·  M{Launcher.myProfile.Mastery.Level(masterySlot)}" : gun.gunName;
                card.description.text = GunSummary(gun);
            }
        }

        string gold = UITheme.Hex(UITheme.Reward);
        if (currentTab == HatsTab)
        {
            int next = Hats.NextUnlock(level);
            infoText.text = next >= 0 ? $"NEXT CAP  <color={gold}>LVL {Hats.UnlockLevel(next)}</color>  {Hats.Name(next).ToUpperInvariant()}" : "EVERY CAP UNLOCKED";
        }
        else if (currentTab == FacesTab)
        {
            int next = NextFace(level);
            infoText.text = next >= 0 ? $"NEXT FACE  <color={gold}>LVL {Faces.UnlockLevel(next)}</color>  {Faces.Name(next).ToUpperInvariant()}" : "EVERY FACE UNLOCKED";
        }
        else if (currentTab == DroneTab && handPage)
        {
            int next = -1;
            for (int id = 1; id < HandStyles.Count && next < 0; id++) if (HandStyles.UnlockLevel(id) > level) next = id;
            infoText.text = previewHands >= 0 && level < HandStyles.UnlockLevel(previewHands) ? "PREVIEW  ·  UNLOCKS AT LEVEL " + HandStyles.UnlockLevel(previewHands)
                : next >= 0 ? $"NEXT HANDS  <color={gold}>LVL {HandStyles.UnlockLevel(next)}</color>  {HandStyles.Name(next).ToUpperInvariant()}" : "ALL HANDS UNLOCKED";
        }
        else if (currentTab == DroneTab)
        {
            int next = -1;
            for (int id = 1; id < DroneSkins.Count; id++)
                if (DroneSkins.UnlockLevel(id) > level && (next < 0 || DroneSkins.UnlockLevel(id) < DroneSkins.UnlockLevel(next))) next = id;
            infoText.text = previewSkin >= 0 && level < DroneSkins.UnlockLevel(previewSkin) ? "PREVIEW  ·  UNLOCKS AT LEVEL " + DroneSkins.UnlockLevel(previewSkin)
                : next >= 0 ? $"NEXT SKIN  <color={gold}>LVL {DroneSkins.UnlockLevel(next)}</color>  {DroneSkins.Name(next).ToUpperInvariant()}" : "EVERY SKIN UNLOCKED";
        }
        else if (currentTab == EmoteTab)
            infoText.text = TouchControls.UsingTouch ? "PLAY THEM WITH THE EMOTE BUTTON, IN MATCHES TOO"
                : $"IN THE LOBBY AND MATCHES  ·  TAP {Manager.KeyFor(GameInput.Emote)} TO PLAY IT, HOLD FOR ALL";
        else if (finishes)
            infoText.text = previewFinish >= 0 && level < GunFinishes.UnlockLevel(previewFinish) ? "PREVIEW  ·  UNLOCKS AT LEVEL " + GunFinishes.UnlockLevel(previewFinish)
                : "ONE FINISH FOR ALL FOUR FORMS";
        else if (weapon != null && slot >= 0 && slot < weapon.loadout.Length)
        {
            WeaponMastery mastery = Launcher.myProfile.Mastery;
            int masterySlot = WeaponMastery.Slot(weapon.loadout[slot].gunName);
            infoText.text = masterySlot >= 0
                ? $"MASTERY {mastery.Level(masterySlot)}  ·  {mastery.Progress(masterySlot)}  ·  {mastery.kills[masterySlot]} KILLS  ·  {mastery.capshots[masterySlot]} CAPS"
                : "THE FORM YOUR GUN TAKES WHEN YOU SPAWN";
        }
        else infoText.text = "THE FORM YOUR GUN TAKES WHEN YOU SPAWN";

        if (previewLabel != null)
        {
            if (currentTab == HatsTab)
            {
                int shown = previewing >= 0 ? previewing : worn;
                previewLabel.text = Hats.Name(shown) + PreviewState(shown == worn, IsUnlocked(shown), Hats.UnlockLevel(shown));
            }
            else if (currentTab == FacesTab)
            {
                int shown = previewedFace >= 0 ? previewedFace : face;
                previewLabel.text = Faces.Name(shown) + PreviewState(shown == face, IsFaceUnlocked(shown), Faces.UnlockLevel(shown));
            }
            else if (currentTab == DroneTab && handPage)
                previewLabel.text = HandStyles.Name(DisplayHands).ToUpperInvariant() + " HANDS" + PreviewState(previewHands < 0,
                    level >= HandStyles.UnlockLevel(DisplayHands), HandStyles.UnlockLevel(DisplayHands));
            else if (currentTab == DroneTab)
                previewLabel.text = DroneSkins.Name(DisplaySkin).ToUpperInvariant() + PreviewState(previewSkin < 0,
                    level >= DroneSkins.UnlockLevel(DisplaySkin), DroneSkins.UnlockLevel(DisplaySkin));
            else if (currentTab == EmoteTab)
                previewLabel.text = HandVariants.GestureName(GameSettings.Emote) + "  ·  FAVOURITE";
            else if (finishes)
                previewLabel.text = GunFinishes.Name(DisplayFinish).ToUpperInvariant() + (previewFinish >= 0 ? "  ·  PREVIEW" : "  ·  EQUIPPED");
            else
            {
                int shown = previewedWeapon >= 0 ? previewedWeapon : slot;
                previewLabel.text = shown >= 0 && weapon != null && shown < weapon.loadout.Length
                    ? weapon.loadout[shown].gunName.ToUpperInvariant() + (shown == slot ? "  ·  EQUIPPED" : "  ·  PREVIEW")
                    : "PLAYER PREVIEW";
            }
        }
        if (compareButton != null) UITheme.SetLabel(compareButton, comparing ? "RELEASE TO RETURN" : "HOLD TO COMPARE");
        for (int tab = 0; tab < emptyFilters.Length; tab++)
        {
            if (emptyFilters[tab] == null) continue;
            List<Card> list = tab == HatsTab ? hatCards : faceCards;
            bool any = list.Exists(card => card.button.gameObject.activeSelf);
            emptyFilters[tab].gameObject.SetActive(!any);
        }
    }

    // A card's state: equipped (cyan frame), previewing (grey frame), NEW (gold tag), locked (dimmed,
    // with its level, or for an exclusive one what earns it: requirement) or available
    private void ShowState(Card card, bool unlocked, bool equipped, bool previewingThis, bool isNew, int unlockLevel, string requirement = "")
    {
        MenuRules.CardState state = MenuRules.Cosmetic(unlocked, equipped);
        // In the main menu a locked card can still be clicked, to preview it
        card.button.interactable = unlocked || HasLivePreview;
        Color rarity = UITheme.CosmeticRarityColor(unlockLevel);
        card.title.color = state == MenuRules.CardState.Locked && !previewingThis ? UITheme.MutedText : UITheme.TextColor;
        if (card.icon != null)
        {
            bool visible = MenuRules.CosmeticVisible(cosmeticFilter, unlocked, isNew, unlockLevel);
            card.button.gameObject.SetActive(visible);
            if (card.rarityRail != null) card.rarityRail.color = new Color(rarity.r, rarity.g, rarity.b, unlocked ? 0.85f : 0.4f);
            if (card.detail != null)
            {
                card.detail.text = MenuRules.RarityName(unlockLevel) + (!unlocked && unlockLevel != Hats.Exclusive ? " / LVL " + unlockLevel : "");
                card.detail.color = rarity;
            }
        }
        // A locked one's picture is dimmed and greyed, like its grey preview on the drone
        if (card.icon != null) card.icon.color = state == MenuRules.CardState.Locked ? new Color(0.78f, 0.80f, 0.84f, previewingThis ? 0.90f : 0.68f) : Color.white;
        UITheme.SetSelected(card.button, equipped || previewingThis, UITheme.Accent);
        card.tag.transform.SetAsLastSibling();

        string label;
        Color fill, ink;
        if (equipped)
        {
            label = "EQUIPPED";
            fill = UITheme.Accent;
            ink = UITheme.AccentInk;
            card.description.text = "On your drone";
        }
        else if (state == MenuRules.CardState.Locked)
        {
            label = previewingThis ? "PREVIEW" : UnlockText(unlockLevel);
            fill = previewingThis ? UITheme.Border : UITheme.Track;
            ink = previewingThis ? UITheme.TextColor : rarity;
            card.description.text = unlockLevel == Hats.Exclusive ? requirement : "Unlocks at level " + unlockLevel;
        }
        else if (isNew)
        {
            label = "NEW";
            fill = UITheme.Reward;
            ink = UITheme.AccentInk;
            card.description.text = "Just unlocked";
        }
        else
        {
            label = card.icon != null ? "OWNED" : null;
            fill = UITheme.Track;
            ink = rarity;
            card.description.text = "Ready to equip";
        }
        card.tag.gameObject.SetActive(label != null);
        if (label == null) return;
        card.tag.color = fill;
        Text text = card.tag.GetComponentInChildren<Text>(true);
        if (text != null) text.color = ink;
        UITheme.SetTag(card.tag, label);
    }

    // The face that unlocks soonest after this level, or -1
    private static int NextFace(int level)
    {
        int next = -1;
        for (int i = 0; i < Faces.Count; i++)
        {
            if (Faces.IsExclusive(i)) continue;
            int unlock = Faces.UnlockLevel(i);
            if (unlock > level && (next < 0 || unlock < Faces.UnlockLevel(next))) next = i;
        }
        return next;
    }

    // "AUTO  ·  14 DAMAGE", "SEMI  ·  8 x 10 DAMAGE"
    private static string GunSummary(Gun gun)
    {
        string mode = gun.burst == 1 ? "AUTO" : gun.burst == 2 ? "BURST" : "SEMI";
        string damage = gun.pellets > 1 ? $"{gun.pellets} x {gun.damage}" : gun.damage.ToString();
        return $"{mode}  \u00B7  {damage} DAMAGE";
    }

    private int StartingSlot()
    {
        Weapon weapon = PlayerWeapon();
        return weapon != null ? weapon.PreferredStartingSlot : -1;
    }

    private Weapon PlayerWeapon()
    {
        if (playerWeapon == null)
        {
            GameObject prefab = Resources.Load<GameObject>("Player");
            playerWeapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        }
        return playerWeapon != null && playerWeapon.loadout != null && playerWeapon.loadout.Length > 0 ? playerWeapon : null;
    }

    #endregion
}
