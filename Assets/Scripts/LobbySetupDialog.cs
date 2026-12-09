using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// A complete local draft is applied atomically. Guests see the same rules without edit controls.
public sealed class LobbySetupDialog : MonoBehaviour
{
    private LobbyRoom room;
    private LobbyMatchSetup draft;
    private bool edit;
    private MenuDialog dialog;
    private Text mode, map, win, limit, bots, skill, difficulty, length, note;
    private Button limitDown, limitUp;
    private Image thumbnail;

    public static void Open(LobbyRoom room)
    {
        if (room == null || !room.Active || room.Setup == null || MenuDialog.IsOpen || room.State.deploying) return;
        bool editable = room.CanManage;
        LobbySetupDialog editor = null;
        var modal = MenuDialog.Open(editable ? "Match settings" : "Match rules",
            editable ? "Review the setup before applying. Changing rules resets everyone's readiness." : "The host controls match rules.",
            editable ? "APPLY SETTINGS" : "CLOSE", UITheme.ButtonStyle.Primary, () =>
            {
                if (editable && editor != null && room != null && room.CanManage) room.ApplySetup(editor.draft);
            }, editable ? "CANCEL" : null, null, 720f);
        editor = modal.gameObject.AddComponent<LobbySetupDialog>();
        editor.Build(room, modal, editable);
    }

    private void Build(LobbyRoom source, MenuDialog modal, bool editable)
    {
        room = source;
        dialog = modal;
        edit = editable;
        draft = source.Setup.Copy();
        var art = UITheme.NewRect("Selected map artwork", modal.Content);
        UITheme.Size(art, 116);
        thumbnail = UITheme.NewImage("Map thumbnail", art, Color.white, 0);
        UITheme.Stretch(thumbnail.rectTransform);
        thumbnail.preserveAspect = true;
        map = Cycle("MAP", () => CycleMap(-1), () => CycleMap(1));
        if (draft.coop)
        {
            difficulty = Cycle("DIFFICULTY", () => CycleDifficulty(-1), () => CycleDifficulty(1));
            length = Cycle("RUN", () => draft.endless = !draft.endless, () => draft.endless = !draft.endless);
        }
        else
        {
            mode = Cycle("MODE", () => CycleMode(-1), () => CycleMode(1));
            win = Cycle("WIN BY", () => ChangeWin(), () => ChangeWin());
            limit = Cycle("LIMIT", () => ChangeLimit(-1), () => ChangeLimit(1), out limitDown, out limitUp);
            skill = Cycle("BOT SKILL", () => draft.skill = Wrap(draft.skill - 1, 3), () => draft.skill = Wrap(draft.skill + 1, 3));
        }
        bots = Cycle("BOT FILL", () => CycleBots(-1), () => CycleBots(1));
        note = UITheme.NewLabel(modal.Content, "", 16, UITheme.MutedText, TextAnchor.MiddleCenter, 36);
        note.horizontalOverflow = HorizontalWrapMode.Wrap;
        Refresh();
    }

    private Text Cycle(string caption, Action previous, Action next) =>
        Cycle(caption, previous, next, out _, out _);

    private Text Cycle(string caption, Action previous, Action next, out Button back, out Button forward)
    {
        var row = UITheme.NewRect(caption, dialog.Content);
        UITheme.Size(row, 48);
        var label = UITheme.NewText("Setting", row, 18, UITheme.MutedText, TextAnchor.MiddleLeft);
        label.text = caption;
        SetRect(label.rectTransform, 0, .29f);
        Text value = UITheme.NewText("Value", row, 21, UITheme.TextColor, TextAnchor.MiddleCenter);
        UITheme.SetFont(value, UITheme.FontRole.Data);
        SetRect(value.rectTransform, edit ? .38f : .30f, edit ? .89f : 1f);
        back = forward = null;
        if (edit)
        {
            back = UITheme.NewButton(row, "<", UITheme.ButtonStyle.Secondary, () => { previous(); Refresh(); }, 21, 44);
            forward = UITheme.NewButton(row, ">", UITheme.ButtonStyle.Secondary, () => { next(); Refresh(); }, 21, 44);
            SetRect(back.GetComponent<RectTransform>(), .29f, .37f);
            SetRect(forward.GetComponent<RectTransform>(), .90f, 1f);
        }
        return value;
    }

    private static void SetRect(RectTransform rect, float left, float right)
    {
        rect.anchorMin = new Vector2(left, 0);
        rect.anchorMax = new Vector2(right, 1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static int Wrap(int n, int size) => size <= 0 ? 0 : (n % size + size) % size;
    private void CycleMap(int direction)
    {
        if (draft.coop) { draft.map = Wrap(draft.map + direction, Launcher.CoopMapNames().Length); return; }
        var maps = Launcher.Maps;
        if (maps == null || maps.Length == 0) return;
        for (int i = 0; i < maps.Length; i++)
        {
            draft.map = Wrap(draft.map + direction, maps.Length);
            if (maps[draft.map].enabled) break;
        }
    }
    private void CycleMode(int direction)
    {
        int[] modes = ModeOrder.Menu;
        draft.mode = modes[Wrap(Array.IndexOf(modes, draft.mode) + direction, modes.Length)];
        if (!draft.timed && draft.FixedTarget == 0) draft.limit = 20;
    }
    private void CycleDifficulty(int direction)
    {
        var order = InfectedRules.DifficultyOrder;
        draft.difficulty = (int)order[Wrap(Array.IndexOf(order, (CoopDifficulty)draft.difficulty) + direction, order.Length)];
    }
    private void ChangeWin() { draft.timed = !draft.timed; draft.limit = draft.timed ? 5 : 20; }
    private void ChangeLimit(int direction) { draft.limit = LobbySetupRules.ClampLimit(draft.limit + direction * (draft.timed ? 1 : 5), draft.timed); }
    private void CycleBots(int direction) { draft.bots = Wrap(draft.bots + direction, LobbySetupRules.BotLimit(draft.coop, room.Capacity) + 1); }

    private void Refresh()
    {
        if (!edit && room != null && room.Setup != null) draft = room.Setup.Copy();
        map.text = draft.MapName.ToUpperInvariant();
        thumbnail.sprite = draft.SceneIndex >= 0 ? UITheme.MapThumbnail(draft.SceneIndex) : null;
        thumbnail.enabled = thumbnail.sprite != null;
        if (mode != null) mode.text = LoadingScreen.ModeName(draft.mode);
        if (win != null) win.text = draft.timed ? "TIME" : draft.mode == (int)MatchMode.GunGame ? "LADDER" : "SCORE";
        if (limit != null) limit.text = draft.WinRule;
        bool fixedLimit = !draft.timed && draft.FixedTarget > 0;
        if (limitDown != null) limitDown.interactable = limitUp.interactable = !fixedLimit;
        if (skill != null) skill.text = draft.skill == BotLogic.Easy ? "EASY" : draft.skill == BotLogic.Hard ? "HARD" : "NORMAL";
        if (difficulty != null) difficulty.text = ((CoopDifficulty)draft.difficulty).ToString().ToUpperInvariant();
        if (length != null) length.text = draft.endless ? "ENDLESS" : WaveRules.FinalWaveFor(draft.MapName) + " WAVES";
        bots.text = draft.bots == 0 ? "OFF" : draft.bots.ToString();
        note.text = draft.coop ? "OUTBREAK / " + room.Capacity + " SURVIVOR SLOTS" : room.Capacity + " PLAYER SLOTS / BOTS MAKE WAY FOR HUMANS";
        if (edit)
        {
            var check = draft.Copy();
            dialog.Confirm.interactable = room.CanManage && check.Validate(room.Capacity);
        }
    }

    private float nextRefresh;
    private void Update()
    {
        if (room == null || !room.Active || room.State.deploying || room.State.countdown >= 0)
        { if (dialog != null) dialog.Close(); return; }
        if (!edit && Time.unscaledTime >= nextRefresh)
        { nextRefresh = Time.unscaledTime + .5f; Refresh(); }
    }

    public static void OpenTeams(LobbyRoom room)
    {
        if (room == null || !room.CanEditPersonal || room.Setup == null || !LobbySetupRules.IsTeamMode(room.Setup.mode) || MenuDialog.IsOpen) return;
        int choice = room.LocalTeamPreference;
        var modal = MenuDialog.Open("Choose your team", "Your preference is respected where possible. Teams are balanced before deployment; changing a preference resets readiness.",
            "CONFIRM", UITheme.ButtonStyle.Primary, () => { if (room != null) room.RequestTeam(choice); }, "CANCEL", null, 640);
        var label = UITheme.NewLabel(modal.Content, "", 24, UITheme.TextColor, TextAnchor.MiddleCenter, 46);
        Button[] buttons = new Button[3];
        Action refresh = () =>
        {
            label.text = choice < 0 ? "AUTO BALANCE" : Manager.TeamNames[choice];
            label.color = choice < 0 ? UITheme.AccentText : Manager.TeamColors[choice];
            for (int i = 0; i < buttons.Length; i++)
                if (buttons[i] != null) buttons[i].interactable = i - 1 != choice;
        };
        for (int i = 0; i < buttons.Length; i++)
        {
            int pick = i - 1;
            buttons[i] = UITheme.NewButton(modal.Content, pick < 0 ? "AUTO BALANCE" : Manager.TeamNames[pick], UITheme.ButtonStyle.Secondary,
                () => { choice = pick; refresh(); }, 21, 52);
        }
        refresh();
    }
}
