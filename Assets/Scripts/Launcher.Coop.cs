// Menu-only Outbreak entry points: one prototype map, a four-player online lobby or offline solo.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

public partial class Launcher
{
    private bool browsingCoop;

    private void OpenCoop()
    {
        MenuDialog dialog = null;
        dialog = MenuDialog.Open("CO-OP / OUTBREAK",
            "1-4 PLAYERS / PvE\nTEST SITE 07 / 10 WAVES\nSurvive the corruption together. Eliminated drones return between waves.",
            "HOST CO-OP GAME", UITheme.ButtonStyle.Primary, () => StartCoop(false), "BACK");
        UITheme.NewButton(dialog.Content, "PLAY SOLO (OFFLINE)", UITheme.ButtonStyle.Secondary,
            () => { dialog.Close(); StartCoop(true); }, UITheme.MenuBodySize, 56f);
        UITheme.NewButton(dialog.Content, "JOIN CO-OP / ROOM CODE", UITheme.ButtonStyle.Secondary,
            () =>
            {
                dialog.Close();
                TabOpenRooms();
                browsingCoop = true;
                if (roomList != null) OnRoomListUpdate(roomList);
            }, UITheme.MenuBodySize, 56f);
    }

    private async void StartCoop(bool solo)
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
            ["title"] = "OUTBREAK / CO-OP",
            ["bots"] = 0,
            ["killcount"] = 0,
            ["matchlength"] = 0,
            ["lobby"] = solo ? 0 : 1,
        };
        LoadingScreen.Show(solo ? "STARTING SOLO OUTBREAK" : "HOSTING OUTBREAK", "Test Site 07", "OUTBREAK");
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
