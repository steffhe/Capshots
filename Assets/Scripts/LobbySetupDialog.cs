using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Host edits a local draft; guests see live, read-only rules. The scroll area is separate from
// the pinned modal actions. Team roster revisions alone never discard a match-settings draft.
public sealed class LobbySetupDialog : MonoBehaviour
{
    private LobbyRoom room;
    private LobbyMatchSetup draft, original;
    private bool edit, updatingControls;
    private MenuDialog dialog;
    private RectTransform body, scrollHost, skillRow, limitRow;
    private Text mode, win, limit, bots, skill, difficulty, length, note, fixedRule, limitCaption;
    private Button mapPicker, winPicker, skillPicker, difficultyPicker, runPicker;
    private Image thumbnail;
    private Text map;
    private Slider botSlider, limitSlider;
    private readonly Dictionary<int, Button> modeCards = new Dictionary<int, Button>();
    private readonly List<GridLayoutGroup> modeGrids = new List<GridLayoutGroup>();
    private int scoreLimit = 20, timeLimit = 5, shownScene = -2;
    private float controlWidth;
    private int observedRevision=-1, observedMembers=-1, observedCapacity=-1;
    private bool observedCanManage, observedCurrent;
    private LobbyMatchSetup observedSetup;
    private RectTransform settingsRoot;
    private readonly List<RectTransform> controlSlots=new List<RectTransform>();

    public static void Open(LobbyRoom room)
    {
        if (room == null || !room.Active || room.Setup == null || MenuDialog.IsOpen || room.State.deploying) return;
        bool editable = room.CanManage;
        LobbySetupDialog editor = null;
        float width = Screen.width < Screen.height * 1.18f ? 660f : 960f;
        var modal = MenuDialog.Open(editable ? "Match settings" : "Match rules",
            editable ? "Apply changes to reset readiness. Cancel to keep the current rules." : "The host controls match rules.",
            editable ? "APPLY SETTINGS" : "CLOSE", UITheme.ButtonStyle.Primary, () =>
            {
                if (!editable || editor == null || room == null) return;
                if (!room.ApplySetup(editor.draft, editor.original))
                    MenuDialog.Open("Settings not applied", "The lobby changed or the host no longer has permission. Open match settings again.", "CLOSE",
                        UITheme.ButtonStyle.Primary, null, null);
                else if (!editor.draft.coop) room.RememberEditorLimits(editor.scoreLimit, editor.timeLimit);
            }, editable ? "CANCEL" : null, null, width);
        modal.gameObject.AddComponent<LobbyHideBehind>();
        editor = modal.gameObject.AddComponent<LobbySetupDialog>();
        editor.Build(room, modal, editable, width);
    }

    private void Build(LobbyRoom source, MenuDialog modal, bool editable, float width)
    {
        room = source; dialog = modal; edit = editable;
        original = source.Setup.Copy(); draft = original.Copy();
        scoreLimit=source.RememberedScoreLimit; timeLimit=source.RememberedTimeLimit;
        settingsRoot=modal.Panel;
        if (draft.timed) timeLimit = LobbySetupRules.ClampLimit(draft.limit, true);
        else if (draft.FixedTarget == 0) scoreLimit = LobbySetupRules.ClampLimit(draft.limit, false, draft.AutoAllowed);
        controlWidth = width >= 900f ? 460f : 280f;
        scrollHost = UITheme.NewRect("Settings scroll area", modal.Content);
        UITheme.Size(scrollHost, 520);
        UITheme.NewScroll(scrollHost, out body, UITheme.Space2, true);

        // Mode first (PvP), then the map as one row: its picture beside the picker, then the rules.
        if (draft.coop)
        {
            BuildMapRow();
            difficulty = Selector("DIFFICULTY", out difficultyPicker, PickDifficulty);
            length = Selector("RUN", out runPicker, () => Pick(runPicker,
                WaveRules.HasEndless(draft.MapName) ? new[] { "STANDARD", "ENDLESS" } : new[] { WaveRules.RunLength(draft.MapName, false) },
                draft.endless ? 1 : 0, i => draft.endless = i == 1));
        }
        else
        {
            if (edit)
            {
                BuildModeGroup("CAP MODES", MatchMode.CapGrab, MatchMode.TeamCapGrab, MatchMode.GoldenCap, MatchMode.CapHeist);
                BuildModeGroup("CLASSIC MODES", MatchMode.FreeForAll, MatchMode.TeamDeathmatch, MatchMode.Domination, MatchMode.GunGame);
            }
            else
            {
                mode = UITheme.NewLabel(body, "", 30, UITheme.TextColor, TextAnchor.MiddleLeft, 40);
                UITheme.SetFont(mode, UITheme.FontRole.Display);
            }
            BuildMapRow();
            win = Selector("WIN BY", out winPicker, () => Pick(winPicker, new[] { draft.mode == (int)MatchMode.GunGame ? "LADDER" : "SCORE", "TIME" },
                draft.timed ? 1 : 0, i => { draft.timed = i == 1; SyncLimit(); }));
            if (edit)
            {
                var slot = NewControlSlot("LIMIT");
                limitRow = (RectTransform)slot.parent;
                limitCaption = limitRow.Find("Name")?.GetComponent<Text>();
                limitSlider = UITheme.NewSlider(slot, 1, LobbySetupRules.TargetLimit(draft.timed), true,
                    LobbySetupRules.ClampLimit(draft.limit, draft.timed), LimitText, v =>
                    {
                        if (updatingControls) return;
                        if (draft.timed) timeLimit = Mathf.RoundToInt(v); else scoreLimit = Mathf.RoundToInt(v);
                        SyncLimit(); Refresh();
                    });
                fixedRule = UITheme.NewLabel(body, "", UITheme.MenuBodySize, UITheme.AccentText, TextAnchor.MiddleCenter, 48);
            }
            else limit = UITheme.NewLabel(body, "", UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleCenter, 40);
            skill = Selector("BOT SKILL", out skillPicker, () => Pick(skillPicker, new[] { "EASY", "NORMAL", "HARD" },
                draft.skill, i => draft.skill = i));
            skillRow = (RectTransform)skillPicker.transform.parent.parent;
        }
        if (edit)
        {
            var slot = NewControlSlot("BOT FILL");
            botSlider = UITheme.NewSlider(slot, 0, LobbySetupRules.BotLimit(draft.coop, room.Capacity), true,
                draft.bots, v => Mathf.RoundToInt(v).ToString(), v => { if (!updatingControls) { draft.bots = Mathf.RoundToInt(v); Refresh(); } });
        }
        else bots = UITheme.NewLabel(body, "", UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleCenter, 40);
        note = UITheme.NewLabel(body, "", UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleCenter, 48);
        note.horizontalOverflow = HorizontalWrapMode.Wrap;
        if (edit) SyncLimit();
        Refresh();
    }

    private void BuildMapRow()
    {
        var row = UITheme.NewRect("Map", body);
        UITheme.Size(row, 108);
        var columns = UITheme.Columns(row.gameObject, UITheme.Space3);
        columns.childForceExpandWidth = columns.childForceExpandHeight = false;
        var art = UITheme.NewRect("Selected map artwork", row);
        UITheme.Size(art, 108, 192);
        thumbnail = UITheme.NewImage("Map thumbnail", art, Color.white, 0);
        UITheme.Stretch(thumbnail.rectTransform);
        thumbnail.preserveAspect = true;
        mapPicker = UITheme.NewButton(row, "CHOOSE MAP", UITheme.ButtonStyle.Secondary, PickMap, UITheme.MenuHeadingSize, 52);
        UITheme.Size(mapPicker, 52).flexibleWidth = 1;
        map = mapPicker.GetComponentInChildren<Text>();
        mapPicker.interactable = edit;
    }

    private RectTransform NewControlSlot(string caption)
    {
        var slot=UITheme.NewSettingRow(body,caption,null,48,controlWidth);
        controlSlots.Add(slot);
        return slot;
    }

    private Text Selector(string caption, out Button button, Action click)
    {
        var slot = NewControlSlot(caption);
        button = UITheme.NewSelector(slot, "", () => { if (edit && room.CanManage) click(); });
        button.interactable = edit;
        return button.GetComponentInChildren<Text>();
    }

    private void Pick(Button anchor, string[] labels, int selected, Action<int> apply)
    {
        if (!edit || !room.CanManage) return;
        OptionPicker.Open(anchor, labels, selected, i => { if (room.CanManage) { apply(i); Refresh(); } });
    }

    private void PickMap()
    {
        if (!edit || !room.CanManage) return;
        var indices = new List<int>();
        var names = new List<string>();
        var images = new List<Sprite>();
        if (draft.coop)
        {
            var maps = Launcher.CoopMapNames();
            for (int i = 0; i < maps.Length; i++) { indices.Add(i); names.Add(maps[i]); images.Add(UITheme.MapThumbnail(Launcher.CoopSceneForName(maps[i]))); }
        }
        else if (Launcher.Maps != null)
        {
            for (int i = 0; i < Launcher.Maps.Length; i++)
            {
                var entry = Launcher.Maps[i];
                if (!entry.enabled) continue;
                indices.Add(i); names.Add(entry.name); images.Add(UITheme.MapThumbnail(entry.scene));
            }
        }
        OptionPicker.Open(mapPicker, names.ToArray(), indices.IndexOf(draft.map), i =>
        { if (room.CanManage) { draft.map = indices[i]; Refresh(); } }, null, images.ToArray());
    }

    private void BuildModeGroup(string title, params MatchMode[] choices)
    {
        UITheme.NewLabel(body, title, UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleLeft, 22);
        var row = UITheme.NewRect(title + " cards", body);
        UITheme.Size(row, 144);
        var grid = row.gameObject.AddComponent<GridLayoutGroup>();
        grid.spacing = new Vector2(8, 8);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 2; grid.cellSize = new Vector2(220, 68);
        modeGrids.Add(grid);
        foreach (MatchMode choice in choices)
        {
            int selected = (int)choice;
            modeCards[selected] = Launcher.NewMatchModeCard(row, choice, () =>
            {
                if (!room.CanManage || draft.mode == selected) return;
                draft.mode = selected; SyncLimit(); Refresh();
            }, 68);
        }
    }

    private void PickDifficulty()
    {
        var order = InfectedRules.DifficultyOrder;
        var labels = Array.ConvertAll(order, value => value.ToString().ToUpperInvariant());
        Pick(difficultyPicker, labels, Array.IndexOf(order, (CoopDifficulty)draft.difficulty), i => draft.difficulty = (int)order[i]);
    }

    private void SyncLimit()
    {
        if (!draft.coop) draft.limit = LobbySetupRules.DraftLimit(draft.timed, scoreLimit, timeLimit, draft.FixedTarget, draft.AutoAllowed);
    }

    // The limit slider's readout: the lowest step of Cap Grab and Team Deathmatch is AUTO (the target follows the player count)
    private string LimitText(float value) => value < 0.5f ? "AUTO" : Mathf.RoundToInt(value).ToString();

    private string ScoreUnit => draft.mode == (int)MatchMode.CapGrab || draft.mode == (int)MatchMode.TeamCapGrab ? "CAPS" :
        draft.mode == (int)MatchMode.Domination ? "POINTS" : draft.mode == (int)MatchMode.GoldenCap ? "SECONDS" :
        draft.mode == (int)MatchMode.CapHeist ? "CAPTURES" : "KILLS";

    private void Refresh()
    {
        if (!edit && room.Setup != null) draft = room.Setup.Copy();
        map.text = (edit ? "CHANGE MAP / " : "MAP / ") + draft.MapName.ToUpperInvariant();
        if (shownScene != draft.SceneIndex)
        {
            shownScene = draft.SceneIndex;
            thumbnail.sprite = shownScene >= 0 ? UITheme.MapThumbnail(shownScene) : null;
        }
        thumbnail.enabled = thumbnail.sprite != null;
        if (mode != null) mode.text = LoadingScreen.ModeName(draft.mode);
        if (win != null) win.text = draft.timed ? "TIME" : draft.mode == (int)MatchMode.GunGame ? "LADDER" : "SCORE";
        string rule = draft.timed ? draft.limit + " MIN" : draft.mode == (int)MatchMode.GunGame ? "WEAPON LADDER" :
            draft.FixedTarget == 0 && draft.limit <= 0 ? "AUTO " + ScoreUnit + " TARGET" :
            (draft.FixedTarget > 0 ? draft.FixedTarget : draft.limit) + " " + ScoreUnit;
        if (limit != null) limit.text = rule;
        bool fixedLimit = !draft.timed && draft.FixedTarget > 0;
        foreach (var card in modeCards) UITheme.SetSelected(card.Value, card.Key == draft.mode);
        if (limitSlider != null)
        {
            limitRow.gameObject.SetActive(!fixedLimit);
            fixedRule.gameObject.SetActive(fixedLimit);
            fixedRule.text = rule;
            if (limitCaption != null) limitCaption.text = draft.timed ? "MINUTES" : ScoreUnit;
            updatingControls = true;
            limitSlider.minValue = !draft.timed && draft.AutoAllowed ? 0 : 1;
            limitSlider.maxValue = LobbySetupRules.TargetLimit(draft.timed);
            UITheme.SetSlider(limitSlider, draft.timed ? timeLimit : LobbySetupRules.ClampLimit(scoreLimit, false, draft.AutoAllowed), LimitText);
            updatingControls = false;
        }
        if (skill != null) skill.text = draft.skill == BotLogic.Easy ? "EASY" : draft.skill == BotLogic.Hard ? "HARD" : "NORMAL";
        if (difficulty != null) difficulty.text = ((CoopDifficulty)draft.difficulty).ToString().ToUpperInvariant();
        if (!WaveRules.HasEndless(draft.MapName)) draft.endless = false;
        if (length != null) length.text = WaveRules.RunLength(draft.MapName, draft.endless);
        if (bots != null) bots.text = "BOT FILL / " + (draft.bots == 0 ? "OFF" : draft.bots.ToString());
        if (botSlider != null)
        {
            updatingControls = true;
            UITheme.SetSlider(botSlider, draft.bots, v => Mathf.RoundToInt(v).ToString());
            updatingControls = false;
        }
        if (skillRow != null) skillRow.gameObject.SetActive(draft.bots > 0);
        int capacity = draft.coop ? Mathf.Min(room.Capacity, WaveRules.MaxSurvivors) : room.Capacity;
        int free = Mathf.Max(0, capacity - room.State.members.Length);
        note.text = capacity + " SLOTS  ·  " + free + " FREE\nBOT FILL " + draft.bots + " REQUESTED  ·  " +
            BotLogic.DesiredBotCount(draft.bots, room.State.members.Length, capacity) + " EXPECTED";
        if (edit)
        {
            var check = draft.Copy();
            bool current = room.Setup != null && room.Setup.Same(original);
            if (!current) note.text = "MATCH RULES CHANGED / CANCEL AND REOPEN";
            dialog.Confirm.interactable = room.CanManage && current && check.Validate(room.Capacity);
        }
    }

    private void Update()
    {
        if (room == null || !room.Active || room.State.deploying || room.State.countdown >= 0 || (edit && !room.IsHost))
        { OptionPicker.Close(); if (dialog != null) dialog.Close(); return; }
        var state=room.State;
        var setup=room.Setup;
        bool current=setup!=null && setup.Same(original);
        bool canManage=room.CanManage;
        // Update UI on meaningful changes, not on aim/pose traffic or a periodic redraw.
        if (observedRevision!=state.settingsRevision || observedMembers!=state.members.Length ||
            observedCapacity!=room.Capacity || observedCanManage!=canManage || observedCurrent!=current ||
            (setup!=null && (observedSetup==null || !setup.Same(observedSetup))))
        {
            observedRevision=state.settingsRevision; observedMembers=state.members.Length;
            observedCapacity=room.Capacity; observedCanManage=canManage; observedCurrent=current;
            observedSetup=setup?.Copy();
            Refresh();
        }
    }

    private void LateUpdate()
    {
        if (body == null || dialog == null) return;
        if (settingsRoot.parent is RectTransform safeArea)
        {
            float aspect=safeArea.rect.width/Mathf.Max(1f,safeArea.rect.height);
            float desiredWidth=aspect<1.18f?660f:960f;
            if (Mathf.Abs(settingsRoot.sizeDelta.x-desiredWidth)>.5f)
                settingsRoot.sizeDelta=new Vector2(desiredWidth,settingsRoot.sizeDelta.y);
            float desiredControl=desiredWidth>=900f?460f:280f;
            if (Mathf.Abs(controlWidth-desiredControl)>.5f)
            {
                controlWidth=desiredControl;
                foreach (RectTransform slot in controlSlots)
                {
                    slot.offsetMin=new Vector2(-controlWidth-UITheme.Space4,slot.offsetMin.y);
                    var label=slot.parent.Find("Name") as RectTransform;
                    if (label!=null) label.offsetMax=new Vector2(-controlWidth-UITheme.Space5,label.offsetMax.y);
                }
            }
        }
        // Grid uses the actual scroll width; the fixed-height viewport keeps actions visible.
        foreach (GridLayoutGroup grid in modeGrids)
        {
            var rect = (RectTransform)grid.transform;
            float width = rect.rect.width;
            if (width <= 0) continue;
            int columns = LobbySetupRules.ModeColumns(UITheme.IsPhone, width);
            Vector2 cell = new Vector2((width - (columns - 1) * 8f) / columns, 68f);
            if (grid.constraintCount == columns && (grid.cellSize - cell).sqrMagnitude < .5f) continue;
            grid.constraintCount = columns; grid.cellSize = cell;
            UITheme.Size(rect, columns == 2 ? 144f : 68f);
        }
        if (dialog.Panel.parent is RectTransform safe)
        {
            float widthFit = Mathf.Min(1f, (safe.rect.width - 24f) / Mathf.Max(1f, dialog.Panel.rect.width));
            float height = Mathf.Clamp((safe.rect.height - 24f) / Mathf.Max(.1f, widthFit) - 240f, 260f, 620f);
            var layout = scrollHost.GetComponent<LayoutElement>();
            if (layout != null && Mathf.Abs(layout.preferredHeight - height) > 2f) UITheme.Size(scrollHost, height);
        }
    }

    public static void OpenTeams(LobbyRoom room)
    {
        if (room == null || !room.CanEditPersonal || room.Setup == null || !LobbySetupRules.IsTeamMode(room.Setup.mode) || MenuDialog.IsOpen) return;
        int choice = room.LocalTeamPreference;
        int assigned = -1;
        var modal = MenuDialog.Open("Choose your team", "Pick a side. Teams are balanced before deployment, and changing your pick resets readiness.",
            "CONFIRM", UITheme.ButtonStyle.Primary, () => { if (room != null) room.RequestTeam(choice); }, "CANCEL", null, 640);
        // Two team cards side by side, each listing who is on that side now, and AUTO BALANCE below.
        var sides = UITheme.NewRect("Team cards", modal.Content);
        UITheme.Columns(sides.gameObject, UITheme.Space3);
        UITheme.Size(sides, 190);
        Button[] buttons = new Button[3];
        Text[] lists = new Text[2];
        Action refresh = null;
        for (int t = 0; t < 2; t++)
        {
            int pick = t;
            Button card = UITheme.NewButton(sides, "", UITheme.ButtonStyle.Secondary, () => { choice = pick; refresh(); }, 20, 190);
            buttons[t + 1] = card;
            Text heading = card.GetComponentInChildren<Text>();
            UITheme.SetFont(heading, UITheme.FontRole.Display);
            heading.fontSize = 30;
            heading.text = Manager.TeamNames[t];
            heading.color = Manager.TeamColors[t];
            heading.alignment = TextAnchor.UpperCenter;
            heading.rectTransform.offsetMax = new Vector2(heading.rectTransform.offsetMax.x, -14);
            lists[t] = UITheme.NewText("Members", card.transform, UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.UpperCenter);
            lists[t].supportRichText = false;
            lists[t].rectTransform.offsetMin = new Vector2(10, 8);
            lists[t].rectTransform.offsetMax = new Vector2(-10, -56);
        }
        buttons[0] = UITheme.NewButton(modal.Content, "AUTO BALANCE", UITheme.ButtonStyle.Secondary, () => { choice = -1; refresh(); }, 20, 48);
        var label = UITheme.NewLabel(modal.Content, "", UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleCenter, 30);
        refresh = () =>
        {
            label.text = "YOUR PICK / " + (choice < 0 ? "AUTO BALANCE" : Manager.TeamNames[choice]) +
                "    NOW ON / " + (assigned >= 0 && assigned <= 1 ? Manager.TeamNames[assigned] : "AUTO");
            for (int i = 0; i < buttons.Length; i++)
                UITheme.SetSelected(buttons[i], i - 1 == choice, i == 0 ? UITheme.Accent : Manager.TeamColors[i - 1]);
        };
        // The member lists and your current side follow the live roster while the window is open.
        Action fill = () =>
        {
            assigned = -1;
            var names = new System.Text.StringBuilder();
            for (int t = 0; t < lists.Length; t++)
            {
                names.Clear();
                int members = 0;
                foreach (var member in room.State.members)
                {
                    if (member.actor == room.LocalActor) assigned = member.team;
                    if (member.team != t || !member.registered) continue;
                    if (members < 5) names.Append(members > 0 ? "\n" : "").Append(TextRules.Truncate(member.name, 16)).Append(member.actor == room.LocalActor ? " (YOU)" : "");
                    members++;
                }
                if (members > 5) names.Append("\n+" + (members - 5) + " MORE");
                lists[t].text = members == 0 ? "NO PLAYERS YET" : names.ToString();
            }
            refresh();
        };
        modal.gameObject.AddComponent<LobbyRosterWatch>().Watch(room, fill);
    }
}

// Calls back whenever the lobby roster revision changes, for windows that show live roster data.
internal sealed class LobbyRosterWatch : MonoBehaviour
{
    private LobbyRoom room;
    private Action changed;
    private int revision = -1;

    internal void Watch(LobbyRoom source, Action callback)
    {
        room = source;
        changed = callback;
        revision = room.State.revision;
        changed();
    }

    private void Update()
    {
        if (room == null || changed == null || room.State.revision == revision) return;
        revision = room.State.revision;
        changed();
    }
}
