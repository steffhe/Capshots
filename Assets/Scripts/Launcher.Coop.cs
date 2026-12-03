// Menu-only Outbreak entry points: map (Containment 09, the dedicated map, then Test Site 07 or Office), difficulty and run length (10 waves
// or Endless), a four-player online lobby or offline solo, and the player's Outbreak records.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public partial class Launcher
{
    // Maps Outbreak can run on: scene path and display name
    private static readonly string[,] coopMaps =
    {
        { "Assets/Scenes/Containment 09.unity", "Containment 09" },
        { "Assets/Scenes/Test Site 07.unity", "Test Site 07" },
        { "Assets/Scenes/Office.unity", "Office" },
    };

    private bool browsingCoop;
    private CoopDifficulty selectedCoopDifficulty;
    private bool selectedCoopEndless;
    private int selectedCoopMap;

    private void OpenCoop()
    {
        selectedCoopDifficulty = CoopDifficulty.Normal;
        selectedCoopEndless = false;
        selectedCoopMap = 0;
        OutbreakRecords records = myProfile != null && myProfile.outbreak != null ? myProfile.outbreak : new OutbreakRecords();
        MenuDialog dialog = null;
        dialog = MenuDialog.Open("CO-OP / OUTBREAK",
            "1-4 PLAYERS / PvE  ·  BOSS EVERY 5 WAVES  ·  UPGRADES BETWEEN WAVES\n"
            + $"BEST: NORMAL WAVE {records.bestWaveNormal}  ·  HARD WAVE {records.bestWaveHard}  ·  ENDLESS WAVE {records.bestEndlessWave}",
            CoopHostLabel(), UITheme.ButtonStyle.Primary,
            () => StartCoop(false, selectedCoopDifficulty, selectedCoopEndless, selectedCoopMap), "BACK");
        Button map = null, difficulty = null, length = null;
        map = UITheme.NewButton(dialog.Content, CoopMapLabel(), UITheme.ButtonStyle.Secondary, () =>
        {
            selectedCoopMap = (selectedCoopMap + 1) % coopMaps.GetLength(0);
            RefreshCoopDialog(dialog, map, difficulty, length);
        }, UITheme.MenuBodySize, 56f);
        difficulty = UITheme.NewButton(dialog.Content, CoopDifficultyLabel(), UITheme.ButtonStyle.Secondary, () =>
        {
            selectedCoopDifficulty = selectedCoopDifficulty == CoopDifficulty.Normal ? CoopDifficulty.Hard : CoopDifficulty.Normal;
            RefreshCoopDialog(dialog, map, difficulty, length);
        }, UITheme.MenuBodySize, 56f);
        length = UITheme.NewButton(dialog.Content, CoopLengthLabel(), UITheme.ButtonStyle.Secondary, () =>
        {
            selectedCoopEndless = !selectedCoopEndless;
            RefreshCoopDialog(dialog, map, difficulty, length);
        }, UITheme.MenuBodySize, 56f);
        UITheme.NewButton(dialog.Content, "PLAY SOLO (OFFLINE)", UITheme.ButtonStyle.Secondary,
            () =>
            {
                CoopDifficulty choice = selectedCoopDifficulty;
                bool endless = selectedCoopEndless;
                int mapChoice = selectedCoopMap;
                dialog.Close();
                StartCoop(true, choice, endless, mapChoice);
            },
            UITheme.MenuBodySize, 56f);
        UITheme.NewButton(dialog.Content, "JOIN CO-OP / ROOM CODE", UITheme.ButtonStyle.Secondary,
            () =>
            {
                dialog.Close();
                TabOpenRooms();
                browsingCoop = true;
                if (roomList != null) OnRoomListUpdate(roomList);
            }, UITheme.MenuBodySize, 56f);
    }

    private string CoopMapLabel() => $"MAP: {coopMaps[selectedCoopMap, 1].ToUpperInvariant()}";
    private string CoopDifficultyLabel() => $"DIFFICULTY: {selectedCoopDifficulty.ToString().ToUpperInvariant()}";
    private string CoopLengthLabel() => selectedCoopEndless ? "RUN: ENDLESS" : $"RUN: {WaveRules.FinalWave} WAVES";
    private string CoopHostLabel() => $"HOST {selectedCoopDifficulty.ToString().ToUpperInvariant()}{(selectedCoopEndless ? " ENDLESS" : "")} OUTBREAK";

    private void RefreshCoopDialog(MenuDialog dialog, Button map, Button difficulty, Button length)
    {
        SetButtonText(map, CoopMapLabel());
        SetButtonText(difficulty, CoopDifficultyLabel());
        SetButtonText(length, CoopLengthLabel());
        if (dialog != null) SetButtonText(dialog.Confirm, CoopHostLabel());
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
        string title = $"OUTBREAK / {difficulty.ToString().ToUpperInvariant()}{(endless ? " / ENDLESS" : "")}";
        var properties = new Dictionary<string, SessionProperty>
        {
            ["mode"] = (int)MatchMode.Outbreak,
            ["coop"] = 1,
            ["map"] = map,
            ["mapname"] = mapName,
            ["title"] = title,
            ["bots"] = 0,
            ["killcount"] = 0,
            ["matchlength"] = 0,
            ["coopdifficulty"] = (int)difficulty,
            ["coopendless"] = endless ? 1 : 0,
            ["lobby"] = solo ? 0 : 1,
        };
        LoadingScreen.Show(solo ? "STARTING SOLO OUTBREAK" : "HOSTING OUTBREAK", mapName, title);
        StartGameResult result = solo
            ? await NetworkSession.Practice(properties, scene)
            : await NetworkSession.Host(WaveRules.MaxSurvivors, properties, scene);
        starting = false;
        if (!result.Ok)
        {
            Debug.LogWarning("Outbreak start failed: " + result.ShutdownReason);
            LoadingScreen.Fail("COULDN'T START OUTBREAK");
        }
    }
}
