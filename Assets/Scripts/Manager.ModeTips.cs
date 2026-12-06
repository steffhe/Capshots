// First-match tips: the first time this device plays a mode, a few short tips about it appear (one at a
// time, as info messages) once the player has spawned and the map intro has had its moment. Which modes
// have shown their tips is remembered in PlayerPrefs (a bit per MatchMode value), so they never repeat.
// Local only; the shooting range has its own tutorial (Manager.Range.cs).
using System.Collections;
using UnityEngine;

public partial class Manager
{
    private const string ModeTipsKey = "ModeTipsSeen";
    private const float ModeTipsDelay = 5f, ModeTipsGap = 6.5f;
    private bool modeTipsStarted;

    // Local, every frame
    private void UpdateModeTips()
    {
        if (modeTipsStarted || InRange || state != GameState.Playing || Player.Local == null || Player.Local.IsDead) return;
        modeTipsStarted = true;
        int bit = 1 << (int)mode;
        int seen = PlayerPrefs.GetInt(ModeTipsKey, 0);
        if ((seen & bit) != 0) return;
        PlayerPrefs.SetInt(ModeTipsKey, seen | bit);
        PlayerPrefs.Save();
        StartCoroutine(ShowModeTips(ModeTips()));
    }

    private IEnumerator ShowModeTips(string[] tips)
    {
        yield return new WaitForSecondsRealtime(ModeTipsDelay);
        foreach (string tip in tips)
        {
            if (state != GameState.Playing || matchEnded) yield break;
            ShowMessage(tip);
            yield return new WaitForSecondsRealtime(ModeTipsGap);
        }
    }

    private string[] ModeTips()
    {
        bool touch = TouchControls.UsingTouch;
        bool pad = !touch && ControlsHint.UsingGamepad();
        string Bound(UnityEngine.InputSystem.InputAction action, string touchLabel) => (touch ? touchLabel
            : pad ? GameInput.BindingText(action, GameInput.GamepadBindingIndex(action)) : ControlsHint.Key(action)).ToUpperInvariant();
        string grab = Bound(GameInput.Snatch, "GRAB");
        string ping = Bound(GameInput.Ping, "PING");
        string swap = touch ? "SWAP" : pad ? "THE BUMPERS" : "THE MOUSE WHEEL";
        string cap = "AIM FOR THE CAP: HEAD HITS DEAL EXTRA DAMAGE, AND A KILL THAT WAY IS A CAPSHOT";
        string forms = $"{swap} CHANGES GUN FORM  ·  SHOTGUN, MACHINE GUN, PISTOL, SNIPER";
        string snatch = $"GET BEHIND A DRONE AND PRESS {grab} TO SNATCH ITS CAP: AN INSTANT KILL";
        string teamPing = $"TAP {ping} TO MARK AN ENEMY OR A SPOT FOR YOUR TEAM";
        switch (mode)
        {
            case MatchMode.TeamDeathmatch:
                return new[] { cap, teamPing, forms };
            case MatchMode.CapGrab:
                return new[] { "ONLY A CAPSHOT KILL DROPS A CAP  ·  COLLECT ENEMY CAPS TO SCORE", "CATCH A CAP IN THE AIR OR PICK IT UP BEFORE IT VANISHES", snatch };
            case MatchMode.TeamCapGrab:
                return new[] { "ONLY A CAPSHOT KILL DROPS A CAP  ·  COLLECT ENEMY CAPS TO SCORE", "PICK UP A TEAMMATE'S DROPPED CAP TO DENY IT", teamPing };
            case MatchMode.GunGame:
                return new[] { $"{GunGameRules.KillsPerStep} KILLS WITH EACH FORM MOVE YOU UP THE LADDER", $"AFTER THE LAST FORM YOU'RE UNARMED: SNATCH OR SHOVE ({grab}) TO WIN", cap };
            case MatchMode.Domination:
                return new[] { "STAND IN A POINT TO CAPTURE IT  ·  HELD POINTS SCORE OVER TIME", "AN ENEMY IN THE POINT CONTESTS IT: CLEAR THEM OUT", teamPing };
            case MatchMode.Outbreak:
                return new[] { "SHOOT TOGETHER: INFECTED HIT HARD AND COME IN WAVES", $"A DOWNED SQUADMATE CAN BE REVIVED: HOLD {grab} BESIDE THEM", $"TAP {ping} TO MARK, HOLD IT FOR CALLOUTS" };
            default:
                return new[] { cap, forms, snatch };
        }
    }
}
