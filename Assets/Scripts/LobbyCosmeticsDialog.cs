using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Same cosmetic catalog, display order, artwork and unlock rules as Customize. Six recycled
// cells, progressive icon assignment, no new render cameras or full-catalog icon generation.
public sealed class LobbyCosmeticsDialog : MonoBehaviour
{
    private const int PageSize = 6;
    private LobbyRoom room;
    private MenuDialog dialog;
    private static bool lastHatsTab=true;
    private bool hatsTab = true;
    private bool docked;
    private LobbyShowcase showcase;
    private int page, selected;
    private int[] hats, faces;
    private Button hatsButton, facesButton, prev, next, filterButton;
    private int filter;
    private int[] filtered = Array.Empty<int>();
    private Text pageLabel, detail;
    private readonly Button[] cards = new Button[PageSize];
    private readonly Image[] artwork = new Image[PageSize], rarityRails = new Image[PageSize];
    private readonly Text[] names = new Text[PageSize], states = new Text[PageSize];
    private Coroutine icons;
    private int[] Catalog => filtered;

    public static void Open(LobbyRoom room)
    {
        if (room == null || !room.CanEditPersonal || MenuDialog.IsOpen) return;
        var modal = MenuDialog.Open("Customize your drone", "Select to equip. Locked items can be previewed.", "DONE",
            UITheme.ButtonStyle.Primary, null, null, null, 720f);
        var picker = modal.gameObject.AddComponent<LobbyCosmeticsDialog>();
        picker.Build(room, modal);
    }

    private void Build(LobbyRoom source, MenuDialog modal)
    {
        room = source; dialog = modal;
        showcase=room.GetComponent<LobbyShowcase>();
        if(showcase!=null && showcase.CanDockCosmetics)
        {
            docked=true;modal.DockLeftForPreview();showcase.BeginCosmeticPreview(null,true);
        }
        else if(showcase!=null)
        {
            var frame=UITheme.NewRect("Live cosmetic preview",modal.Content);
            UITheme.Size(frame,220f);
            var raw=new GameObject("Live drone",typeof(RectTransform),typeof(RawImage)).GetComponent<RawImage>();
            raw.transform.SetParent(frame,false);UITheme.Stretch(raw.rectTransform);raw.raycastTarget=false;
            // The same existing camera and target texture are redirected to this inline view.
            showcase.BeginCosmeticPreview(raw);
        }
        hats = Hats.DisplayOrder(); faces = Faces.DisplayOrder();
        var tabs = UITheme.NewRect("Cosmetic tabs", modal.Content);
        UITheme.Columns(tabs.gameObject, UITheme.Space2); UITheme.Size(tabs, 44f);
        hatsButton = UITheme.NewButton(tabs, "HATS", UITheme.ButtonStyle.Primary, () => SelectTab(true), 21, 44);
        facesButton = UITheme.NewButton(tabs, "FACES", UITheme.ButtonStyle.Secondary, () => SelectTab(false), 21, 44);
        filterButton = UITheme.NewButton(modal.Content, "FILTER / ALL", UITheme.ButtonStyle.Secondary,
            () => { filter = (filter + 1) % 3; SelectTab(hatsTab); }, 18, 40);
        for (int row = 0; row < 2; row++)
        {
            var grid = UITheme.NewRect("Collection row", modal.Content);
            UITheme.Columns(grid.gameObject, UITheme.Space2); UITheme.Size(grid, 136f);
            for (int col = 0; col < 3; col++)
            {
                int i = row * 3 + col;
                cards[i] = UITheme.NewButton(grid, "", UITheme.ButtonStyle.Secondary, () =>
                { SelectCard(page * PageSize + i); }, 18, 136);
                var rail = UITheme.NewImage("Rarity rail", cards[i].transform, Color.white, 0);
                Place(rail.rectTransform, 0f, .04f, .018f, .96f);
                rail.raycastTarget = false; rarityRails[i] = rail;
                var art = UITheme.NewImage("Cosmetic art", cards[i].transform, Color.white, 0f);
                art.preserveAspect = true; art.raycastTarget = false;
                Place(art.rectTransform, .12f, .35f, .88f, .95f); artwork[i] = art;
                names[i] = UITheme.NewText("Cosmetic name", cards[i].transform, 16, UITheme.TextColor, TextAnchor.MiddleCenter);
                states[i] = UITheme.NewText("Cosmetic state", cards[i].transform, 14, UITheme.MutedText, TextAnchor.MiddleCenter);
                Place(names[i].rectTransform, .03f, .18f, .97f, .36f);
                Place(states[i].rectTransform, .03f, .02f, .97f, .18f);
                names[i].raycastTarget = states[i].raycastTarget = false;
                names[i].resizeTextForBestFit = true; names[i].resizeTextMinSize = 11; names[i].resizeTextMaxSize = 16;
            }
        }
        var nav = UITheme.NewRect("Collection pages", modal.Content);
        UITheme.Columns(nav.gameObject, UITheme.Space2); UITheme.Size(nav, 42f);
        prev = UITheme.NewButton(nav, "PREVIOUS", UITheme.ButtonStyle.Secondary, () => MovePage(-1), 18, 42);
        pageLabel = UITheme.NewLabel(nav, "", 18, UITheme.MutedText, TextAnchor.MiddleCenter, 42);
        next = UITheme.NewButton(nav, "NEXT", UITheme.ButtonStyle.Secondary, () => MovePage(1), 18, 42);
        detail = UITheme.NewLabel(modal.Content, "", 18, UITheme.TextColor, TextAnchor.MiddleCenter, 56);
        detail.horizontalOverflow = HorizontalWrapMode.Wrap;
        SelectTab(lastHatsTab);
    }

    private static void Place(RectTransform rect, float x0, float y0, float x1, float y1)
    {
        rect.anchorMin = new Vector2(x0,y0); rect.anchorMax = new Vector2(x1,y1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void SelectTab(bool hat)
    {
        hatsTab = lastHatsTab = hat;
        var list = new List<int>();
        foreach (int id in hat ? hats : faces)
            if (filter == 0 || (filter == 1 && Unlocked(id)) || (filter == 2 && !Unlocked(id))) list.Add(id);
        filtered = list.ToArray();
        UITheme.SetLabel(filterButton, filter == 1 ? "FILTER / UNLOCKED" : filter == 2 ? "FILTER / LOCKED" : "FILTER / ALL");
        selected = filtered.Length == 0 ? -1 : Mathf.Max(0, Array.IndexOf(Catalog, hat ? GameSettings.Hat : GameSettings.Face));
        page = Mathf.Max(0, selected / PageSize);
        UITheme.StyleButton(hatsButton, hat ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, 21);
        UITheme.StyleButton(facesButton, hat ? UITheme.ButtonStyle.Secondary : UITheme.ButtonStyle.Primary, 21);
        Refresh(true);
    }

    private void MovePage(int direction)
    {
        int pages = Mathf.Max(1, (Catalog.Length + PageSize - 1) / PageSize);
        page = Mathf.Clamp(page + direction, 0, pages - 1);
        selected = Catalog.Length == 0 ? -1 : page * PageSize;
        Refresh(true);
    }

    private bool Unlocked(int id)
    {
        var profile = Launcher.myProfile;
        return profile != null && (hatsTab ? Hats.IsUnlocked(id, profile.level, Hats.Earned(id, profile.outbreak))
            : Faces.IsUnlocked(id, profile.level, Faces.Earned(id, profile.outbreak)));
    }

    private bool Equipped(int id) => id == (hatsTab ? GameSettings.Hat : GameSettings.Face);
    private string NameOf(int id) => hatsTab ? Hats.Name(id) : Faces.Name(id);
    private string Requirement(int id) => hatsTab
        ? (Hats.IsExclusive(id) ? Hats.Requirement(id) : "UNLOCKS AT LEVEL " + Hats.UnlockLevel(id))
        : (Faces.IsExclusive(id) ? Faces.Requirement(id) : "UNLOCKS AT LEVEL " + Faces.UnlockLevel(id));

    private int UnlockLevel(int id) => hatsTab ? Hats.UnlockLevel(id) : Faces.UnlockLevel(id);

    private void SelectCard(int index)
    {
        if (room == null || !room.CanEditPersonal || index < 0 || index >= Catalog.Length) return;
        selected = index;
        int id = Catalog[selected];
        // Same as the main menu: unlocked cards equip immediately; locked cards are local previews.
        if (MenuRules.CanEquip(Unlocked(id)))
        {
            if (hatsTab) GameSettings.Hat = id; else GameSettings.Face = id;
        }
        Refresh(false);
    }

    private void Refresh(bool refreshArt)
    {
        int[] catalog = Catalog;
        int pages = Mathf.Max(1, (catalog.Length + PageSize - 1) / PageSize);
        pageLabel.text = (page + 1) + " / " + pages;
        prev.interactable = page > 0; next.interactable = page + 1 < pages;
        for (int i = 0; i < PageSize; i++)
        {
            int index = page * PageSize + i;
            bool exists = index < catalog.Length;
            cards[i].interactable = exists;
            cards[i].gameObject.SetActive(exists);
            if (!exists) continue;
            int id = catalog[index];
            bool unlocked = Unlocked(id);
            UITheme.SetSelected(cards[i], Equipped(id) || index == selected);
            Color rarity = UITheme.CosmeticRarityColor(UnlockLevel(id));
            rarityRails[i].color = new Color(rarity.r, rarity.g, rarity.b, unlocked ? .85f : .4f);
            names[i].text = NameOf(id);
            names[i].color = unlocked || index == selected ? UITheme.TextColor : UITheme.MutedText;
            states[i].text = Equipped(id) ? "EQUIPPED" : unlocked ? MenuRules.RarityName(UnlockLevel(id)) :
                index == selected ? "PREVIEW / LOCKED" : "LOCKED";
            states[i].color = Equipped(id) ? UITheme.Success : rarity;
            artwork[i].color = unlocked ? Color.white : new Color(.78f,.80f,.84f,.68f);
            if (refreshArt) { artwork[i].sprite = null; artwork[i].enabled = false; }
        }
        if (refreshArt)
        {
            if (icons != null) StopCoroutine(icons);
            icons = StartCoroutine(LoadIcons());
        }
        if (selected < 0 || selected >= catalog.Length)
        {
            detail.text = "NO COSMETICS MATCH THIS FILTER";
            if (showcase != null) showcase.PreviewCosmetic(hatsTab, hatsTab ? GameSettings.Hat : GameSettings.Face);
            return;
        }
        int chosen = catalog[selected];
        if(showcase!=null) showcase.PreviewCosmetic(hatsTab,chosen);
        bool available = Unlocked(chosen), equipped = Equipped(chosen);
        detail.text = NameOf(chosen).ToUpperInvariant() + "  /  " + MenuRules.RarityName(UnlockLevel(chosen)) + "\n" +
            (equipped ? "CURRENTLY EQUIPPED" : available ? "SELECT TO EQUIP" : "PREVIEW  /  " + Requirement(chosen));
    }

    private IEnumerator LoadIcons()
    {
        for (int i = 0; i < PageSize; i++)
        {
            int index = page * PageSize + i;
            if (index >= Catalog.Length) break;
            yield return null;
            int id = Catalog[index];
            artwork[i].sprite = hatsTab ? CosmeticIcons.Hat(id) : CosmeticIcons.Face(id);
            artwork[i].enabled = artwork[i].sprite != null;
        }
        icons = null;
    }

    private void OnDestroy()
    {
        if (showcase != null) showcase.EndCosmeticPreview();
        if (room != null && room.Active)
            room.GetComponent<LobbyRoomUI>()?.RestoreCosmeticPage();
    }

    private void Update()
    {
        if (room == null || !room.CanEditPersonal || (docked && (Screen.width<Screen.height*1.3f || showcase==null)))
            if (dialog != null) dialog.Close();
    }
}
