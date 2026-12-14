using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// A modal dialog over any menu (main menu, pause menu, end of match): a title, a message, optional
// custom content and up to two buttons, on its own overlay canvas above the menus (below the
// loading screen and the controller's selection frame). A full-screen dim layer swallows clicks,
// and MenuNavigation's modal scope keeps the controller inside it, so nothing underneath can be
// used while it's open. Esc / B cancels (when it has a cancel). Closing it hands focus back to
// what was selected before. Exists only while open. Local presentation only.
[DefaultExecutionOrder(-400)]
public class MenuDialog : MonoBehaviour
{
    public const int SortingOrder = 900;

    private static MenuDialog top;
    private static int closedFrame = -1;

    // Whether a dialog is open (or closed this frame, by the same Esc / B press): menus underneath
    // leave Esc / B alone while it is
    public static bool IsOpen => top != null || closedFrame == Time.frameCount;

    public RectTransform Panel { get; private set; }
    // Where a dialog's own controls go, between its message and its buttons (a Stack)
    public RectTransform Content { get; private set; }
    public Button Confirm { get; private set; }
    public Button Cancel { get; private set; }

    private Action onCancel;
    internal Action BeforeClose;
    private Selectable returnTo;
    private MenuDialog below;
    private bool closed;
    private bool dockLeft, customPanel;
    private float keyboardOcclusion;

    internal void SetKeyboardOcclusion(float fraction) => keyboardOcclusion = Mathf.Clamp(fraction, 0f, .8f);
    private Image dimmer;

    // Keep the modal input/navigation scope, but expose the live world on the right.
    internal void DockLeftForPreview()
    {
        dockLeft=true;
        if(dimmer!=null) dimmer.color=new Color(0,0,0,.10f);
        Panel.anchorMin=Panel.anchorMax=Panel.pivot=new Vector2(0,.5f);
        Panel.anchoredPosition=new Vector2(16,0);
    }

    // Keep the overlay and modal navigation scope, but let an existing full-featured menu own
    // its responsive layout rather than nesting and scaling two independent panels.
    internal RectTransform UseCustomPanel(bool docked)
    {
        customPanel = true;
        SetCustomPanelDocked(docked);
        Panel.gameObject.SetActive(false);
        return (RectTransform)Panel.parent;
    }

    internal void SetCustomPanelDocked(bool docked)
    {
        if (dimmer != null) dimmer.color = docked ? new Color(0,0,0,.10f) : UITheme.Dim;
    }

    // Opens a dialog. confirm / cancel labels of null leave that button out; with no cancel button
    // Esc / B does nothing (cancellable decides). Both buttons close it before calling back.
    public static MenuDialog Open(string title, string message, string confirm, UITheme.ButtonStyle confirmStyle, Action onConfirm,
        string cancel = "CANCEL", Action onCancel = null, float width = 620f, bool cancellable = true)
    {
        GameObject root = new GameObject("Menu Dialog", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder + (top != null ? 1 : 0);
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(MenuRules.ReferenceWidth, MenuRules.ReferenceHeight);
        UITheme.ScaleForPhone(scaler);
        scaler.matchWidthOrHeight = 1f;

        MenuDialog dialog = root.AddComponent<MenuDialog>();
        MenuAudio.DialogOpened();
        dialog.below = top;
        top = dialog;
        dialog.returnTo = MenuNavigation.Current;
        dialog.onCancel = cancellable ? (onCancel ?? (() => { })) : null;

        // Swallows every click outside the panel
        Image blocker = UITheme.NewImage("Blocker", root.transform, UITheme.Dim, 0f);
        blocker.raycastTarget = true;
        dialog.dimmer=blocker;
        UITheme.Stretch(blocker.rectTransform);

        RectTransform safe = UITheme.NewSafeArea(root.transform);
        Image panel = UITheme.NewImage("Panel", safe, UITheme.Panel, UITheme.PanelRadius);
        panel.raycastTarget = true;
        UITheme.PanelChrome(panel);
        dialog.Panel = panel.rectTransform;
        RectTransform p = dialog.Panel;
        p.anchorMin = p.anchorMax = p.pivot = new Vector2(0.5f, 0.5f);
        p.sizeDelta = new Vector2(width, 0f);
        UITheme.Stack(panel.gameObject, UITheme.Space4, new RectOffset(40, 40, 36, 32));
        ContentSizeFitter fit = panel.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        Text heading = UITheme.NewLabel(panel.transform, title.ToUpperInvariant(), UITheme.MenuTitleSize - 4, UITheme.TextColor, TextAnchor.MiddleCenter, 44f);
        UITheme.SetFont(heading, UITheme.FontRole.Display);
        if (!string.IsNullOrEmpty(message))
        {
            Text body = UITheme.NewText("Message", panel.transform, UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.UpperCenter);
            UITheme.SetFont(body, UITheme.FontRole.Body);
            body.text = message;
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            body.verticalOverflow = VerticalWrapMode.Overflow;
            // Wraps to the panel's width; its height follows its lines
            float inner = width - 80f;
            TextGenerationSettings settings = body.GetGenerationSettings(new Vector2(inner, 0f));
            float h = body.cachedTextGeneratorForLayout.GetPreferredHeight(message, settings) / body.pixelsPerUnit;
            UITheme.Size(body, Mathf.Max(UITheme.MenuBodySize + 6f, h + 4f));
        }

        dialog.Content = UITheme.NewRect("Content", panel.transform);
        UITheme.Stack(dialog.Content.gameObject, UITheme.Space3);
        ContentSizeFitter contentFit = dialog.Content.gameObject.AddComponent<ContentSizeFitter>();
        contentFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        RectTransform buttons = UITheme.NewRect("Buttons", panel.transform);
        UITheme.Columns(buttons.gameObject, UITheme.Space3);
        UITheme.Size(buttons, 56f);
        if (cancel != null)
        {
            dialog.Cancel = UITheme.NewButton(buttons, cancel, UITheme.ButtonStyle.Secondary, () =>
            {
                Action callback = dialog.onCancel ?? onCancel;
                dialog.Close();
                callback?.Invoke();
            }, UITheme.MenuBodySize, 56f);
        }
        if (confirm != null)
        {
            dialog.Confirm = UITheme.NewButton(buttons, confirm, confirmStyle, () =>
            {
                dialog.Close();
                onConfirm?.Invoke();
            }, UITheme.MenuBodySize, 56f);
        }
        if (cancel == null && confirm == null) buttons.gameObject.SetActive(false);

        UITheme.Reveal(panel.gameObject);
        MenuNavigation.PushModal(root.transform);
        Selectable first = dialog.Confirm != null ? dialog.Confirm : dialog.Cancel;
        if (first != null) MenuNavigation.Focus(first);
        return dialog;
    }

    // Esc / B: cancel, if this dialog can be cancelled and it's the one on top
    private void LateUpdate()
    {
        if (customPanel || Panel == null || !(Panel.parent is RectTransform safe)) return;
        float inset = keyboardOcclusion * safe.rect.height;
        float fit = Mathf.Max(0.01f, MenuRules.FitScale(Panel.rect.width, Panel.rect.height,
            Mathf.Max(1f, safe.rect.width - 24f), Mathf.Max(1f, safe.rect.height - inset - 24f)));
        if (!dockLeft) Panel.anchoredPosition = new Vector2(0f, inset * .5f);
        if(dockLeft) fit=Mathf.Min(fit, Mathf.Max(.01f,(safe.rect.width*.42f-24f)/Mathf.Max(1f,Panel.rect.width)));
        Panel.localScale = new Vector3(fit, fit, 1f);
    }

    private void Update()
    {
        if (top != this || onCancel == null || OptionPicker.Showing) return;
        Keyboard keyboard = Keyboard.current;
        bool escape = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
        if (escape || MenuNavigation.TakeBack())
        {
            Action callback = onCancel;
            Close();
            callback();
        }
    }

    // Lobby deployment is authoritative: dismiss local dialogs without invoking their actions.
    internal static void CloseForLobbyTransition()
    {
        while (top != null)
        {
            MenuDialog current = top;
            current.Close();
            if (top == current) top = current.below;
            current.gameObject.SetActive(false);
        }
    }

    private void RunCloseCleanup()
    {
        Action cleanup=BeforeClose; BeforeClose=null;
        if (cleanup==null) return;
        try { cleanup(); }
        catch (Exception error) { Debug.LogException(error); }
    }

    public void Close()
    {
        if (closed) return;
        closed = true;
        MenuAudio.DialogClosed();
        RunCloseCleanup();
        closedFrame = Time.frameCount;
        if (top == this) top = below;
        MenuNavigation.PopModal(transform);
        if (returnTo != null) MenuNavigation.Focus(returnTo);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        RunCloseCleanup();
        if (top == this) top = below;
        MenuNavigation.PopModal(transform);
    }
}
