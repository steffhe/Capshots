// Menu-only Outbreak entry points: one prototype map, a four-player online lobby or offline solo.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public partial class Launcher
{
    private bool browsingCoop;
    private CoopDifficulty selectedCoopDifficulty;

    private void OpenCoop()
    {
        MenuDialog dialog = null;
        dialog = MenuDialog.Open("CO-OP / OUTBREAK",
            "1-4 PLAYERS / PvE\nTEST SITE 07 / 10 WAVES\nChoose a difficulty, then survive the corruption together.",
            "HOST NORMAL OUTBREAK", UITheme.ButtonStyle.Primary, () => StartCoop(false, selectedCoopDifficulty), "BACK");
        selectedCoopDifficulty = CoopDifficulty.Normal;
        Button difficulty = null;
        difficulty = UITheme.NewButton(dialog.Content, "DIFFICULTY: NORMAL", UITheme.ButtonStyle.Secondary,
            () =>
            {
                selectedCoopDifficulty = selectedCoopDifficulty == CoopDifficulty.Normal
                    ? CoopDifficulty.Hard
                    : CoopDifficulty.Normal;
                string choice = selectedCoopDifficulty.ToString().ToUpperInvariant();
                Text label = difficulty.GetComponentInChildren<Text>(true);
                if (label != null) label.text = $"DIFFICULTY: {choice}";
                Text confirm = dialog.Confirm != null ? dialog.Confirm.GetComponentInChildren<Text>(true) : null;
                if (confirm != null) confirm.text = $"HOST {choice} OUTBREAK";
            }, UITheme.MenuBodySize, 56f);
        UITheme.NewButton(dialog.Content, "PLAY SOLO (OFFLINE)", UITheme.ButtonStyle.Secondary,
            () => { CoopDifficulty choice = selectedCoopDifficulty; dialog.Close(); StartCoop(true, choice); },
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

    private async void StartCoop(bool solo, CoopDifficulty difficulty)
    {
        if (starting) return;
        int scene = SceneUtility.GetBuildIndexByScenePath("Assets/Scenes/Test Site 07.unity");
        if (scene < 0)
        {
            Debug.LogError("Outbreak: Test Site 07 is missing from Build Settings.");
            LoadingScreen.Fail("OUTBREAK MAP IS MISSING");
            return;
        }
        starting = true;
        PrepareProfile();
        int map = System.Array.FindIndex(maps, entry => entry.scene == scene);
        var properties = new Dictionary<string, SessionProperty>
        {
            ["mode"] = (int)MatchMode.Outbreak,
            ["coop"] = 1,
            ["map"] = map,
            ["mapname"] = "Test Site 07",
            ["title"] = $"OUTBREAK / {difficulty.ToString().ToUpperInvariant()}",
            ["bots"] = 0,
            ["killcount"] = 0,
            ["matchlength"] = 0,
            ["coopdifficulty"] = (int)difficulty,
            ["lobby"] = solo ? 0 : 1,
        };
        LoadingScreen.Show(solo ? "STARTING SOLO OUTBREAK" : "HOSTING OUTBREAK", "Test Site 07",
            $"OUTBREAK / {difficulty.ToString().ToUpperInvariant()}");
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
