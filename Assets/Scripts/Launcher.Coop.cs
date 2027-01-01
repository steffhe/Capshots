// Menu-only Outbreak entry points, on the top bar's CO-OP tab (Launcher.Home), docked like Create Match: map (Containment 09, the dedicated map, then Test Site 07 or Office,
// with a preview of the picked one, marked OPERATION (an objective chain, no numbered waves) or SURVIVAL (waves only), with a line on what that means), difficulty (Casual, Normal, Hard, Nightmare), run length (10 waves or Endless; Containment 09's operation has 13 objectives and no Endless) and bot squadmates
// (0-3, filling empty places), each picked from a dropdown (OptionPicker), a four-player online lobby or offline solo, and the player's Outbreak records.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public partial class Launcher
{
    // Maps Outbreak can run on: scene path, display name, and whether it's an Operation (an objective
    // chain instead of waves: Containment 09's Operation: Patient Zero) or plain wave Survival
    private static readonly string[,] coopMaps =
    {
        { "Assets/Scenes/Containment 09.unity", "Containment 09", "operation" },
        { "Assets/Scenes/Test Site 07.unity", "Test Site 07", "survival" },
        { "Assets/Scenes/Office.unity", "Office", "survival" },
    };
    internal static string[] CoopMapNames()
    {
        var names = new string[coopMaps.GetLength(0)];
        for (int i = 0; i < names.Length; i++) names[i] = coopMaps[i, 1];
        return names;
    }

    internal static int CoopSceneForName(string name)
    {
        for (int i = 0; i < coopMaps.GetLength(0); i++)
            if (string.Equals(name, coopMaps[i, 1], System.StringComparison.Ordinal))
                return SceneUtility.GetBuildIndexByScenePath(coopMaps[i, 0]);
        return -1;
    }

    private static bool CoopMapIsOperation(int map) => coopMaps[map, 2] == "operation";
    private static string CoopMapKind(int map) => CoopMapIsOperation(map) ? "OPERATION" : "SURVIVAL";
    private static string CoopMapSummary(int map) => CoopMapIsOperation(map)
        ? "No waves: 13 objectives in three acts. Restore power, stabilize the device, defeat Patient Zero and extract."
        : "Survive waves together. Upgrade between waves and face a boss every fifth wave.";

    internal bool IsOutbreakMenu => tabCoop != null && tabCoop.activeInHierarchy;
    private bool browsingCoop;
    private CoopDifficulty selectedCoopDifficulty;
    private bool selectedCoopEndless;
    private int selectedCoopMap;
    private int selectedCoopBots;

    // The Outbreak tab: built in code on first open, a panel docked on the left like the create tab
    // (DockLeft), with the run's options, host / solo / join and the player's records
    private GameObject tabCoop;
    internal bool CoopTabOpen => tabCoop != null && tabCoop.activeInHierarchy;
    private RectTransform coopPanel;
    private Text coopRecordsText;
    private Text coopDifficultyText;
    private Button coopMapButton, coopDifficultyButton, coopLengthButton, coopBotsButton, coopHostButton;
    private Image coopMapPreview, coopMapKindTag;
    private Text coopMapSummary;
    private const float CoopPreviewHeight = 190f;

    private void OpenCoop()
    {
        selectedCoopDifficulty = CoopDifficulty.Normal;
        selectedCoopEndless = false;
        selectedCoopMap = 0;
        selectedCoopBots = 0;
        if (tabCoop == null) BuildCoopTab();
        TabCloseAll();
        tabCoop.SetActive(true);
        OutbreakRecords records = myProfile != null && myProfile.outbreak != null ? myProfile.outbreak : new OutbreakRecords();
        // Only what has been played; nothing at all before the first record
        string best = "";
        void AddBest(string name, int wave) { if (wave > 0) best += $"  ·  {name} {wave}"; }
        AddBest("CASUAL", records.bestWaveCasual);
        AddBest("NORMAL", records.bestWaveNormal);
        AddBest("HARD", records.bestWaveHard);
        AddBest("NIGHTMARE", records.bestWaveNightmare);
        AddBest("ENDLESS", records.bestEndlessWave);
        coopRecordsText.text = "BEST WAVE" + best;
        coopRecordsText.gameObject.SetActive(best.Length > 0);
        RefreshCoopTab();
        MenuNavigation.Focus(coopMapButton);
    }

    private void BuildCoopTab()
    {
        Transform canvas = tabCreate.transform.parent;
        tabCoop = new GameObject("TabCoop", typeof(RectTransform));
        RectTransform root = (RectTransform)tabCoop.transform;
        root.SetParent(canvas, false);
        root.SetSiblingIndex(tabCreate.transform.GetSiblingIndex() + 1);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = root.offsetMax = Vector2.zero;

        Image shade = UITheme.NewImage("Outbreak Backdrop", root, new Color(0.015f, 0.01f, 0.035f, 0.23f), 0f);
        UITheme.Stretch(shade.rectTransform);
        shade.raycastTarget = false;

        // Share Create Match's dimensions and safe-area fit. Keep the preferred-height
        // layout for longer content, but do not grow wider on short/landscape screens
        // simply because the Outbreak content happens to be shorter.
        Image panel = UITheme.NewImage("Outbreak Setup", root, UITheme.Panel, UITheme.PanelRadius);
        coopPanel = panel.rectTransform;
        float referenceHeight = createPanel != null ? createPanel.rect.height : 700f;
        coopPanel.sizeDelta = new Vector2(CreateWidth + CreatePadding * 2f, referenceHeight);
        MakeDockedPanel(coopPanel);
        coopPanel.GetComponent<LayoutElement>().minHeight = referenceHeight;
        VerticalLayoutGroup stack = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = UITheme.Space2;
        stack.padding = new RectOffset((int)CreatePadding, (int)CreatePadding, (int)CreatePadding, (int)CreatePadding);
        stack.childAlignment = TextAnchor.UpperLeft;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true;
        stack.childForceExpandHeight = false;
        ContentSizeFitter fit = panel.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        Text title = UITheme.NewText("Title", coopPanel, UITheme.MenuTitleSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        title.text = "CO-OP / OUTBREAK";
        UITheme.SetFont(title, UITheme.FontRole.Display);
        title.color = UITheme.Warning;
        UITheme.Size(title, 44f);
        Text blurb = UITheme.NewText("Blurb", coopPanel, UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleLeft);
        blurb.text = "1–4 players  ·  Fight the infected together  ·  In development";
        UITheme.Size(blurb, 42f);
        coopRecordsText = UITheme.NewText("Records", coopPanel, UITheme.MenuBodySize, UITheme.AccentText, TextAnchor.MiddleLeft);
        // Five records: two lines' room in case they wrap
        coopRecordsText.horizontalOverflow = HorizontalWrapMode.Wrap;
        UITheme.Size(coopRecordsText, 44f);

        int runStart = coopPanel.childCount;
        CoopCaption("OPERATION / SURVIVAL");
        // The picked map's thumbnail (Resources/MapThumbnails/<build index>), filling a rounded frame
        Image previewFrame = UITheme.NewImage("Map Preview", coopPanel, UITheme.Surface, UITheme.ControlRadius);
        UITheme.Size(previewFrame, UITheme.IsPhone ? 136f : CoopPreviewHeight);
        previewFrame.gameObject.AddComponent<Mask>().showMaskGraphic = true;
        coopMapPreview = UITheme.NewImage("Thumbnail", previewFrame.transform, Color.white, 0f);
        UITheme.Stretch(coopMapPreview.rectTransform);
        coopMapPreview.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        // OPERATION or SURVIVAL over the thumbnail's top left, and what that means under it
        coopMapKindTag = UITheme.NewTag(previewFrame.transform, "OPERATION", UITheme.Warning, UITheme.AccentInk, new Vector2(0f, 1f), new Vector2(10f, -10f));
        coopMapSummary = UITheme.NewText("Map Summary", coopPanel, UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.UpperLeft);
        coopMapSummary.horizontalOverflow = HorizontalWrapMode.Wrap;
        UITheme.Size(coopMapSummary, 54f);

        string[] mapNames = new string[coopMaps.GetLength(0)];
        Sprite[] artwork = new Sprite[mapNames.Length];
        for (int i = 0; i < mapNames.Length; i++)
        {
            mapNames[i] = $"{coopMaps[i, 1].ToUpperInvariant()}  ·  {CoopMapKind(i)}";
            artwork[i] = UITheme.MapThumbnail(SceneUtility.GetBuildIndexByScenePath(coopMaps[i, 0]));
        }
        coopMapButton = CoopSelector(() => OptionPicker.Open(coopMapButton, mapNames, selectedCoopMap, i =>
        {
            selectedCoopMap = i;
            RefreshCoopTab();
        }, artwork: artwork));
        CoopCaption("RUN SETTINGS");
        CoopDifficulty[] difficulties = InfectedRules.DifficultyOrder;
        string[] difficultyNames = System.Array.ConvertAll(difficulties, d => d.ToString().ToUpperInvariant());
        coopDifficultyButton = CoopSelector(() => OptionPicker.Open(coopDifficultyButton, difficultyNames,
            System.Array.IndexOf(difficulties, selectedCoopDifficulty), i =>
        {
            selectedCoopDifficulty = difficulties[i];
            RefreshCoopTab();
        }));
        coopDifficultyText = UITheme.NewText("Difficulty Detail", coopPanel, UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleLeft);
        coopDifficultyText.horizontalOverflow = HorizontalWrapMode.Wrap;
        UITheme.Size(coopDifficultyText, 60f);
        coopLengthButton = CoopSelector(() => OptionPicker.Open(coopLengthButton,
            WaveRules.HasEndless(coopMaps[selectedCoopMap, 1]) ? new[] { $"{WaveRules.FinalWaveFor(coopMaps[selectedCoopMap, 1])} WAVES", "ENDLESS" }
                : new[] { WaveRules.RunLength(coopMaps[selectedCoopMap, 1], false) }, selectedCoopEndless ? 1 : 0, i =>
        {
            selectedCoopEndless = i == 1;
            RefreshCoopTab();
        }));
        string[] botCounts = new string[WaveRules.MaxSurvivors];
        for (int i = 0; i < botCounts.Length; i++) botCounts[i] = CoopBotsText(i);
        coopBotsButton = CoopSelector(() => OptionPicker.Open(coopBotsButton, botCounts, selectedCoopBots, i =>
        {
            selectedCoopBots = i;
            RefreshCoopTab();
        }));

        int playStart = coopPanel.childCount;
        CoopCaption("PLAY");
        coopHostButton = UITheme.NewButton(coopPanel, CoopHostLabel(), UITheme.ButtonStyle.Primary,
            () => StartCoop(false, selectedCoopDifficulty, SelectedCoopEndless, selectedCoopMap), 22, 56f);
        UITheme.NewButton(coopPanel, "PLAY SOLO (OFFLINE)", UITheme.ButtonStyle.Secondary,
            () => StartCoop(true, selectedCoopDifficulty, SelectedCoopEndless, selectedCoopMap), UITheme.MenuBodySize, 52f);
        UITheme.NewButton(coopPanel, "JOIN CO-OP / ROOM CODE", UITheme.ButtonStyle.Secondary, () =>
        {
            TabOpenRooms();
            browsingCoop = true;
            if (roomList != null) OnRoomListUpdate(roomList);
        }, UITheme.MenuBodySize, 52f);
        UITheme.NewButton(coopPanel, "FIELD JOURNAL", UITheme.ButtonStyle.Secondary, OpenContainmentJournal, UITheme.MenuBodySize, 44f);
        UITheme.NewButton(coopPanel, "BACK", UITheme.ButtonStyle.Ghost, TabOpenMain, UITheme.MenuBodySize, 48f);
        ArrangeCoopColumns(runStart, playStart);
        tabCoop.SetActive(false);
    }

    // Use the landscape screen's width instead of shrinking a long single column.
    // The existing buttons and callbacks are reparented, not duplicated.
    private void ArrangeCoopColumns(int runStart, int playStart)
    {
        var children = new List<Transform>();
        foreach (Transform child in coopPanel) children.Add(child);
        RectTransform body = UITheme.NewRect("Run and options", coopPanel);
        body.SetSiblingIndex(runStart);
        UITheme.Columns(body.gameObject, UITheme.Space3);
        RectTransform map = UITheme.NewRect("Map", body);
        RectTransform options = UITheme.NewRect("Run options", body);
        foreach (RectTransform column in new[] { map, options })
        {
            UITheme.Stack(column.gameObject, UITheme.Space2);
            LayoutElement equal = column.gameObject.AddComponent<LayoutElement>();
            equal.minWidth = equal.preferredWidth = 0f;
            equal.flexibleWidth = 1f;
        }

        bool mapComplete = false;
        for (int i = runStart; i < playStart; i++)
        {
            Transform child = children[i];
            child.SetParent(mapComplete ? options : map, false);
            if (child == coopMapButton.transform) mapComplete = true;
        }

        // Two wide rows: the primary online/offline actions, then the secondary actions.
        RectTransform primary = UITheme.NewRect("Host and solo", coopPanel);
        UITheme.Columns(primary.gameObject, UITheme.Space2);
        UITheme.Size(primary, 60f);
        RectTransform secondary = UITheme.NewRect("Join, journal and back", coopPanel);
        UITheme.Columns(secondary.gameObject, UITheme.Space2);
        UITheme.Size(secondary, 56f);
        for (int i = playStart + 1; i < children.Count; i++)
        {
            Transform child = children[i];
            child.SetParent(i <= playStart + 2 ? primary : secondary, false);
            LayoutElement equal = child.GetComponent<LayoutElement>();
            if (equal != null)
            {
                equal.minWidth = equal.preferredWidth = 0f;
                equal.flexibleWidth = 1f;
            }
        }
        LayoutRebuilder.MarkLayoutForRebuild(coopPanel);
    }

    private void OpenContainmentJournal()
    {
        OpenFieldJournal(myProfile != null ? myProfile.outbreak : null);
    }

    // Shared by the menu and the in-match journal. Run clues are supplied only from the current
    // replicated discovery mask; lifetime archive ownership never reveals a new run's sequence.
    internal static MenuDialog OpenFieldJournal(OutbreakRecords records, int runArchiveMask = -1,
        string operation = null, System.Func<int, string> runClue = null)
    {
        if (MenuDialog.IsOpen) return null;
        records ??= new OutbreakRecords();
        bool inRun = runArchiveMask >= 0;
        int mask = (inRun ? runArchiveMask : records.containmentArchive) & SecretRules.ArchiveMask;
        var dialog = MenuDialog.Open("FIELD JOURNAL", inRun
            ? "CURRENT OPERATION / SNAPSHOT AT OPENING" : "PERSONAL DOSSIER / CLASSIFIED INTELLIGENCE",
            "CLOSE", UITheme.ButtonStyle.Primary, null, null, null, 840f);
        var tabs = UITheme.NewRect("Journal navigation", dialog.Content);
        UITheme.Columns(tabs.gameObject, UITheme.Space2);
        UITheme.Size(tabs, 46f);
        var pages = new List<RectTransform>();
        var buttons = new List<Button>();
        void Select(int index)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                pages[i].gameObject.SetActive(i == index);
                buttons[i].interactable = i != index;
            }
        }
        RectTransform Page(string title)
        {
            int index = pages.Count;
            var panel = UITheme.NewImage(title, dialog.Content, UITheme.Surface, UITheme.ControlRadius);
            UITheme.Size(panel, 360f);
            UITheme.Stack(panel.gameObject, UITheme.Space2, new RectOffset(14, 14, 12, 12));
            pages.Add(panel.rectTransform);
            buttons.Add(UITheme.NewButton(tabs, title, UITheme.ButtonStyle.Secondary, () => Select(index), UITheme.MenuLabelSize, 46f));
            return panel.rectTransform;
        }

        RectTransform overview = Page(inRun ? "OPERATION" : "RECORDS");
        if (inRun)
        {
            JournalLabel(overview, "OPERATION: PATIENT ZERO", 22, UITheme.AccentText, 30f);
            JournalLabel(overview, operation ?? "AWAITING FACILITY DATA", UITheme.MenuBodySize, UITheme.TextColor, 250f, TextAnchor.UpperLeft);
            JournalLabel(overview, "CURRENT RUN ONLY  /  REOPEN FOR UPDATED PROGRESS", UITheme.MenuCaptionSize, UITheme.MutedText, 25f);
        }
        else
        {
            JournalLabel(overview, $"OPERATIONS {records.patientZeroOperations}   ·   EXTRACTIONS {records.containmentExtractions}   ·   CONTRACTS {records.containmentContracts}", UITheme.MenuBodySize, UITheme.AccentText, 40f);
            JournalLabel(overview, $"DIFFICULTY                 BEST /{OperationRules.ObjectiveCount}         EXTRACTED       FASTEST", UITheme.MenuLabelSize, UITheme.MutedText, 24f);
            JournalRecord(overview, "CASUAL", records.containmentBestCasual, records.extractionCasual, records.fastestExtractionCasual);
            JournalRecord(overview, "NORMAL", records.containmentBestNormal, records.extractionNormal, records.fastestExtractionNormal);
            JournalRecord(overview, "HARD", records.containmentBestHard, records.extractionHard, records.fastestExtractionHard);
            JournalRecord(overview, "NIGHTMARE", records.containmentBestNightmare, records.extractionNightmare, records.fastestExtractionNightmare);
            JournalLabel(overview, "Extraction times include preparation and combat, excluding migration pauses.", UITheme.MenuCaptionSize, UITheme.MutedText, 28f);
        }

        RectTransform archive = Page("ARCHIVE");
        int found = SecretRules.Count(mask);
        JournalLabel(archive, $"{found}/{SecretRules.ArchiveCount} FILES DECLASSIFIED", UITheme.MenuHeadingSize, UITheme.AccentText, 28f);
        var entries = new Button[SecretRules.ArchiveCount];
        Text fileTitle = null, fileBody = null, clue = null;
        void Read(int file)
        {
            bool discovered = (mask & (1 << file)) != 0;
            fileTitle.text = discovered ? SecretRules.ArchiveNames[file] : $"FILE {file + 1:00} / CLASSIFIED";
            fileTitle.color = discovered ? UITheme.AccentText : UITheme.MutedText;
            fileBody.text = discovered ? SecretRules.ArchiveText[file] : "ACCESS DENIED. Recover this archive in Containment 09 to declassify its contents.";
            // Even a previously discovered lifetime file cannot disclose this run's relay key.
            clue.text = discovered && inRun && runClue != null ? runClue(file).TrimStart(' ', '/') : "";
            if (!inRun && discovered && file % 2 == 0) clue.text = "RELAY INTELLIGENCE / The sequence changes each run.";
            for (int i = 0; i < entries.Length; i++) entries[i].interactable = i != file;
        }
        for (int row = 0; row < 2; row++)
        {
            var files = UITheme.NewRect("Archive files", archive);
            UITheme.Columns(files.gameObject, UITheme.Space2);
            UITheme.Size(files, 44f);
            for (int col = 0; col < 3; col++)
            {
                int index = row * 3 + col;
                bool discovered = (mask & (1 << index)) != 0;
                entries[index] = UITheme.NewButton(files, $"FILE {index + 1:00} / " + (discovered ? "OPEN" : "LOCKED"),
                    UITheme.ButtonStyle.Secondary, () => Read(index), 15, 44f);
            }
        }
        fileTitle = JournalLabel(archive, "", 22, UITheme.AccentText, 32f, TextAnchor.MiddleLeft);
        fileBody = JournalLabel(archive, "", UITheme.MenuBodySize, UITheme.TextColor, 96f, TextAnchor.UpperLeft);
        clue = JournalLabel(archive, "", UITheme.MenuBodySize, UITheme.Warning, 40f, TextAnchor.MiddleLeft);
        int first = 0;
        while (first + 1 < entries.Length && (mask & (1 << first)) == 0) first++;
        Read(mask == 0 ? 0 : first);

        if (!inRun)
        {
            RectTransform unlocks = Page("REWARDS");
            JournalLabel(unlocks, "EXCLUSIVE OUTBREAK COSMETICS", UITheme.MenuHeadingSize, UITheme.AccentText, 34f);
            JournalUnlock(unlocks, Hats.Name(Hats.PatientZeroCrown), records.PatientZeroCrownEarned, "Complete Operation: Patient Zero.");
            JournalUnlock(unlocks, Hats.Name(Hats.ArchiveCap), records.ArchiveCapEarned, "Recover all archive files and complete the classified cache.");
            JournalUnlock(unlocks, Hats.Name(Hats.EvacuationCap), records.EvacuationCapEarned, "Extract on Hard or Nightmare.");
            JournalUnlock(unlocks, Hats.Name(Hats.NightmareCap), records.NightmareCapEarned, "Extract on Nightmare.");
            JournalUnlock(unlocks, Faces.Name(Faces.Infected) + " FACE", records.InfectedFaceEarned, "Win an Outbreak run.");
            RectTransform history = Page("HISTORY");
            JournalLabel(history, "RECENT CONTAINMENT RUNS / SAVED LOCALLY", UITheme.MenuBodySize, UITheme.AccentText, 30f);
            int shown = 0;
            var receipts = records.containmentReceipts;
            if (receipts != null)
                for (int i = receipts.Count - 1; i >= 0 && shown < 5; i--)
                {
                    var receipt = receipts[i];
                    if (receipt == null) continue;
                    string mode = receipt.journalMetadata ? receipt.journalDifficulty.ToString().ToUpperInvariant()
                        + (receipt.journalEndless ? " ENDLESS" : "") : "LEGACY RUN";
                    string result = receipt.extraction ? "EXTRACTED" : receipt.finished
                        ? (receipt.journalMetadata ? (receipt.journalVictory ? "SURVIVED" : "OVERRUN") : "FINISHED")
                        : "LAST SAVED PROGRESS";
                    string details = $"WAVES {receipt.clearedWave}  ·  BOSSES {receipt.bosses}  ·  CONTRACTS {SecretRules.Count(receipt.contracts)}";
                    if (receipt.operation) details += "  ·  PATIENT ZERO";
                    if (receipt.journalSeconds > 0) details += "  ·  " + JournalTime(receipt.journalSeconds);
                    JournalLabel(history, mode + "  /  " + result + "\n" + details, 16,
                        receipt.extraction ? UITheme.AccentText : UITheme.TextColor, 52f, TextAnchor.MiddleLeft);
                    shown++;
                }
            if (shown == 0) JournalLabel(history, "NO SAVED RUNS YET. Play Containment 09 to establish your dossier.", UITheme.MenuBodySize, UITheme.MutedText, 90f);
        }
        Select(0);
        return dialog;
    }

    private static Text JournalLabel(Transform parent, string value, int size, Color color, float height,
        TextAnchor anchor = TextAnchor.MiddleCenter)
    {
        Text label = UITheme.NewLabel(parent, value, size, color, anchor, height);
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Truncate;
        label.resizeTextForBestFit = true;
        label.resizeTextMinSize = 12;
        label.resizeTextMaxSize = size;
        return label;
    }

    private static string JournalTime(int seconds) => seconds > 0 ? $"{seconds / 60:00}:{seconds % 60:00}" : "—";

    private static void JournalRecord(Transform parent, string name, int wave, int extractions, int seconds)
    {
        var row = UITheme.NewRect(name, parent);
        UITheme.Columns(row.gameObject, UITheme.Space2);
        UITheme.Size(row, 34f);
        JournalLabel(row, name, UITheme.MenuBodySize, UITheme.TextColor, 34f);
        JournalLabel(row, wave.ToString(), UITheme.MenuBodySize, UITheme.AccentText, 34f);
        JournalLabel(row, extractions < 0 ? "—" : extractions.ToString(), UITheme.MenuBodySize, UITheme.TextColor, 34f);
        JournalLabel(row, JournalTime(seconds), UITheme.MenuBodySize, UITheme.TextColor, 34f);
    }

    private static void JournalUnlock(Transform parent, string title, bool unlocked, string requirement)
    {
        Image card = UITheme.NewImage("Reward", parent, UITheme.Surface, UITheme.ControlRadius);
        UITheme.Size(card, 68f);
        UITheme.TextBand(card.transform, "Name", title.ToUpperInvariant(), UITheme.MenuBodySize,
            unlocked ? UITheme.Reward : UITheme.MutedText, 12f, 110f, 6f, 26f);
        Text detail = UITheme.TextBand(card.transform, "Requirement", requirement, UITheme.MenuCaptionSize,
            UITheme.MutedText, 12f, 12f, 32f, 28f);
        detail.resizeTextForBestFit = true;
        detail.resizeTextMinSize = 10;
        detail.resizeTextMaxSize = UITheme.MenuCaptionSize;
        UITheme.NewTag(card.transform, unlocked ? "UNLOCKED" : "LOCKED",
            unlocked ? UITheme.Success : UITheme.Track, unlocked ? UITheme.AccentInk : UITheme.MutedText,
            new Vector2(1f, 1f), new Vector2(-10f, -8f));
    }

    private void CoopCaption(string caption)
    {
        Text text = UITheme.NewText(caption, coopPanel, UITheme.MenuBodySize, UITheme.AccentText, TextAnchor.LowerLeft);
        UITheme.SectionHeader(text, caption);
        text.fontSize = UITheme.MenuBodySize;
        UITheme.Size(text, 26f);
    }

    private Button CoopSelector(UnityEngine.Events.UnityAction onClick)
    {
        Button button = UITheme.NewButton(coopPanel, "", UITheme.ButtonStyle.Secondary, onClick, UITheme.IsPhone ? 22 : UITheme.MenuBodySize, UITheme.IsPhone ? 58f : 52f);
        UITheme.StyleSelector(button);
        return button;
    }

    private string CoopMapLabel() => UITheme.Option("MAP", coopMaps[selectedCoopMap, 1].ToUpperInvariant());
    private string CoopDifficultyLabel() => UITheme.Option("DIFFICULTY", selectedCoopDifficulty.ToString().ToUpperInvariant());
    private bool SelectedCoopEndless => selectedCoopEndless && WaveRules.HasEndless(coopMaps[selectedCoopMap, 1]);
    private string CoopLengthLabel() => UITheme.Option("RUN", WaveRules.RunLength(coopMaps[selectedCoopMap, 1], SelectedCoopEndless));
    private static string CoopBotsText(int bots) => bots == 0 ? "NONE" : $"UP TO {bots}";
    private string CoopBotsLabel() => UITheme.Option("BOTS", CoopBotsText(selectedCoopBots));
    private string CoopHostLabel() => $"HOST {selectedCoopDifficulty.ToString().ToUpperInvariant()}{(SelectedCoopEndless ? " ENDLESS" : "")} {CoopMapKind(selectedCoopMap)}";

    private void RefreshCoopTab()
    {
        SetButtonText(coopMapButton, CoopMapLabel());
        SetButtonText(coopDifficultyButton, CoopDifficultyLabel());
        coopDifficultyText.text = InfectedRules.DifficultySummary(selectedCoopDifficulty);
        SetButtonText(coopLengthButton, CoopLengthLabel());
        SetButtonText(coopBotsButton, CoopBotsLabel());
        SetButtonText(coopHostButton, CoopHostLabel());
        RefreshCoopPreview();
    }

    private void RefreshCoopPreview()
    {
        if (coopMapPreview == null) return;
        bool operation = CoopMapIsOperation(selectedCoopMap);
        UITheme.SetTag(coopMapKindTag, operation ? "OPERATION  ·  13 OBJECTIVES" : "SURVIVAL  ·  WAVES ONLY");
        coopMapKindTag.color = operation ? UITheme.Warning : UITheme.Accent;
        coopMapSummary.text = CoopMapSummary(selectedCoopMap);
        Sprite thumb = UITheme.MapThumbnail(SceneUtility.GetBuildIndexByScenePath(coopMaps[selectedCoopMap, 0]));
        coopMapPreview.sprite = thumb != null ? thumb : UITheme.Gradient(Vector2.left);
        coopMapPreview.color = thumb != null ? Color.white : UITheme.Surface;
        AspectRatioFitter fit = coopMapPreview.GetComponent<AspectRatioFitter>();
        fit.enabled = thumb != null;
        if (thumb != null) fit.aspectRatio = thumb.rect.width / thumb.rect.height;
        else UITheme.Stretch(coopMapPreview.rectTransform);
    }

    private static void SetButtonText(Button button, string text)
    {
        Text label = button != null ? button.GetComponentInChildren<Text>(true) : null;
        if (label != null) label.text = text;
    }

    private async void StartCoop(bool solo, CoopDifficulty difficulty, bool endless, int mapChoice)
    {
        if (starting) return;
        mapChoice = Mathf.Clamp(mapChoice, 0, coopMaps.GetLength(0) - 1);
        string mapName = coopMaps[mapChoice, 1];
        int scene = SceneUtility.GetBuildIndexByScenePath(coopMaps[mapChoice, 0]);
        if (scene < 0)
        {
            Debug.LogError($"Outbreak: {mapName} is missing from Build Settings.");
            LoadingScreen.Fail("OUTBREAK MAP IS MISSING");
            return;
        }
        starting = true;
        PrepareProfile();
        int map = System.Array.FindIndex(maps, entry => entry.scene == scene);
        string title = $"OUTBREAK / {CoopMapKind(mapChoice)} / {difficulty.ToString().ToUpperInvariant()}{(endless ? " / ENDLESS" : "")}";
        // Fusion allows at most 10 custom session properties (NetworkSession.Host adds "web"). The
        // kill limit and match length aren't sent: Manager.ReadMatchSettings turns them off for
        // Outbreak anyway. With "mapname" and "bots" that's all ten.
        var properties = new Dictionary<string, SessionProperty>
        {
            ["mode"] = (int)MatchMode.Outbreak,
            ["coop"] = 1,
            ["map"] = map,
            ["title"] = title,
            ["coopdifficulty"] = (int)difficulty,
            ["coopendless"] = endless ? 1 : 0,
            ["lobby"] = solo ? 0 : LobbyRules.FriendsLobby,
        };
        // Named by its number if it's on the menu's map list, otherwise by name (NetworkSession.MapName)
        if (map < 0) properties["mapname"] = mapName;
        // Bot squadmates fill places nobody has taken (Manager.UpdateBots)
        if (selectedCoopBots > 0) properties["bots"] = selectedCoopBots;
        if(solo) LoadingScreen.Show("STARTING SOLO OUTBREAK",mapName,title);
        else ShowPartyConnection("CREATING OUTBREAK LOBBY");
        StartGameResult result;
        try
        {
            result = solo ? await NetworkSession.Practice(properties, scene)
                : await NetworkSession.Host(WaveRules.MaxSurvivors, properties, scene);
        }
        catch (System.OperationCanceledException) { return; }
        catch (System.Exception error) { Debug.LogException(error); if (this != null && !partyConnectionCancelling) CancelConnection("CONNECTION FAILED"); return; }
        if (this == null || partyConnectionCancelling) return;
        starting = false;
        if (!result.Ok)
        {
            Debug.LogWarning("Outbreak start failed: " + result.ShutdownReason);
            Telemetry.ConnectFailed("outbreak", result.ShutdownReason);
            string failure="COULDN'T START OUTBREAK / "+ConnectionFailure(result.ShutdownReason);
            if(solo)LoadingScreen.Fail(failure);
            else PartyConnectionFailed(failure);
        }
    }
}
