// First-match tips: the first time this device plays a mode, a few short tips about it appear (one at a
// time, as tips with an illustration (after two about the on-screen controls, the first time on touch) that stay up long enough to read) once the player has spawned and the map intro has had its moment. Which modes
// have shown their tips is remembered in PlayerPrefs (a bit per MatchMode value), so they never repeat.
// Settings can show them all again (ResetTips). Local only; the shooting range has its own tutorial
// (Manager.Range.cs).
using System.Collections;
using UnityEngine;

public partial class Manager
{
    private const string ModeTipsKey = "ModeTipsSeen";
    private const float ModeTipsDelay = 5f, ModeTipsGap = 1.5f;
    private bool modeTipsStarted;

    // Settings' SHOW TIPS AGAIN: every tip shows again the next time it applies
    public static void ResetTips()
    {
        PlayerPrefs.DeleteKey(ModeTipsKey);
        PlayerPrefs.DeleteKey(FacilityTipsKey);
        ControlsHint.ResetShown();
        PlayerPrefs.Save();
    }

    // Local, every frame
    private void UpdateModeTips()
    {
        if (modeTipsStarted || InRange || state != GameState.Playing || Player.Local == null || Player.Local.IsDead) return;
        modeTipsStarted = true;
        var tips = new System.Collections.Generic.List<Tip>();
        // Touch players get no controls card (ControlsHint): two tips about the on-screen controls instead
        if (TouchControls.UsingTouch && ControlsHint.ClaimTouchIntro())
        {
            tips.Add(new Tip("LEFT THUMB: MOVE  ·  PUSH FAR FORWARD TO SPRINT", UITheme.Ring));
            tips.Add(new Tip("DRAG ANYWHERE ELSE TO LOOK  ·  DRAG ON FIRE TO AIM WHILE SHOOTING", GunTipIcon()));
        }
        int bit = 1 << (int)mode;
        int seen = PlayerPrefs.GetInt(ModeTipsKey, 0);
        if ((seen & bit) == 0)
        {
            PlayerPrefs.SetInt(ModeTipsKey, seen | bit);
            tips.AddRange(ModeTips());
        }
        if (tips.Count == 0) return;
        PlayerPrefs.Save();
        StartCoroutine(ShowModeTips(tips.ToArray()));
    }

    private struct Tip
    {
        public string text;
        public Sprite icon;
        public Tip(string text, Sprite icon) { this.text = text; this.icon = icon; }
    }

    private IEnumerator ShowModeTips(Tip[] tips)
    {
        yield return new WaitForSecondsRealtime(ModeTipsDelay);
        foreach (Tip tip in tips)
        {
            if (state != GameState.Playing || matchEnded) yield break;
            string text = TipText(tip.text);
            ShowTip(text, tip.icon);
            // The next one once this one has been read
            yield return new WaitForSecondsRealtime(PopupQueue.HoldSeconds(text, PopupQueue.Kind.Tip, false) + ModeTipsGap);
        }
    }

    // A tip's parts ("A  ·  B", "A / B") on lines of their own
    private static string TipText(string tip) => tip.Replace("  ·  ", "\n").Replace(" / ", "\n");

    // The first gun form's image, for the gun-form tips
    private static Sprite GunTipIcon()
    {
        GameObject prefab = Resources.Load<GameObject>("Player");
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        if (weapon == null || weapon.loadout == null) return UITheme.Ring;
        foreach (Gun gun in weapon.loadout)
        {
            Sprite icon = gun != null ? HudFeedback.IconFor(gun.image) : null;
            if (icon != null) return icon;
        }
        return UITheme.Ring;
    }

    private Tip[] ModeTips()
    {
        bool touch = TouchControls.UsingTouch;
        bool pad = !touch && ControlsHint.UsingGamepad();
        string Bound(UnityEngine.InputSystem.InputAction action, string touchLabel) => (touch ? touchLabel
            : pad ? GameInput.BindingText(action, GameInput.GamepadBindingIndex(action)) : ControlsHint.Key(action)).ToUpperInvariant();
        string grab = Bound(GameInput.Snatch, "GRAB");
        string ping = Bound(GameInput.Ping, "PING");
        string swap = touch ? "SWAP" : pad ? "THE BUMPERS" : "THE MOUSE WHEEL";
        Sprite capshot = UITheme.SparkleTrio != null ? UITheme.SparkleTrio : UITheme.Sparkle;
        Sprite gunIcon = GunTipIcon();
        Tip cap = new Tip("AIM FOR THE CAP: HEAD HITS DEAL EXTRA DAMAGE, AND A KILL THAT WAY IS A CAPSHOT", capshot);
        Tip forms = new Tip($"{swap} CHANGES GUN FORM  ·  SHOTGUN, MACHINE GUN, PISTOL, SNIPER", gunIcon);
        Tip snatch = new Tip($"GET BEHIND A DRONE AND PRESS {grab} TO SNATCH ITS CAP: AN INSTANT KILL", UITheme.SnatchIcon);
        Tip teamPing = new Tip($"TAP {ping} TO MARK AN ENEMY OR A SPOT FOR YOUR TEAM", UITheme.Ring);
        Tip capDrop = new Tip("ONLY A CAPSHOT KILL DROPS A CAP  ·  COLLECT ENEMY CAPS TO SCORE", capshot);
        switch (mode)
        {
            case MatchMode.TeamDeathmatch:
                return new[] { cap, teamPing, forms };
            case MatchMode.CapGrab:
                return new[] { capDrop, new Tip("CATCH A CAP IN THE AIR OR PICK IT UP BEFORE IT VANISHES", UITheme.SnatchIcon), snatch };
            case MatchMode.TeamCapGrab:
                return new[] { capDrop, new Tip("PICK UP A TEAMMATE'S DROPPED CAP TO DENY IT", UITheme.SnatchIcon), teamPing };
            case MatchMode.GunGame:
                return new[] { new Tip($"{GunGameRules.KillsPerStep} KILLS WITH EACH FORM MOVE YOU UP THE LADDER", UITheme.UpgradeIcon),
                    new Tip($"AFTER THE LAST FORM YOU'RE UNARMED: SNATCH OR SHOVE ({grab}) TO WIN", UITheme.ShoveIcon), cap };
            case MatchMode.Domination:
                return new[] { new Tip("STAND IN A POINT TO CAPTURE IT  ·  HELD POINTS SCORE OVER TIME", UITheme.ThinRing),
                    new Tip("AN ENEMY IN THE POINT CONTESTS IT: CLEAR THEM OUT", gunIcon), teamPing };
            case MatchMode.GoldenCap:
                return new[] { new Tip("FIND THE GOLDEN CAP · EACH SECOND YOU HOLD IT SCORES", UITheme.SnatchIcon), new Tip("ELIMINATE ITS CARRIER OR SNATCH THE CAP FROM BEHIND", capshot) };
            case MatchMode.CapHeist:
                return new[] { new Tip("STEAL THE ENEMY CAP AND BRING IT TO YOUR BASE", UITheme.SnatchIcon), new Tip("YOUR OWN CAP MUST BE HOME TO SCORE · TOUCH IT TO RETURN IT", UITheme.ThinRing), teamPing };
            case MatchMode.Outbreak:
                return new[] { new Tip("SHOOT TOGETHER: INFECTED HIT HARD AND COME IN WAVES", gunIcon),
                    new Tip($"A DOWNED SQUADMATE CAN BE REVIVED: HOLD {grab} BESIDE THEM", UITheme.EquipmentIcon((int)CoopUpgrade.FieldMedic, false)),
                    new Tip($"TAP {ping} TO MARK, HOLD IT FOR CALLOUTS", UITheme.Ring) };
            default:
                return new[] { cap, forms, snatch };
        }
    }
}
