// First-match tips: the first time this device plays a mode, a few short tips about it appear (one at a
// time, as tips with an illustration (after tips about the on-screen controls, the first time on touch) that stay up long enough to read) once the player has spawned and the map intro has had its moment. Which modes
// have shown their tips is remembered in PlayerPrefs (a bit per MatchMode value), so they never repeat.
// Settings can show them all again (ResetTips). Local only; the shooting range has its own tutorial
// (Manager.Range.cs). Containment 09 adds an operation briefing (a few tips in the first preparation of
// a player's first two runs, never blocking play; the full card opens from the pause menu's BRIEFING)
// and the field guide (Core/FieldGuide): the next step as a tip at each preparation until the player
// has finished an operation. Tips queue one after another (tipQueue), so mode tips, the briefing and
// the guide never crowd each other out. The briefing stands in for that preparation's guide tip, and an
// offline run without squadmates skips the squad's tips (AloneInRun).
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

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
        PlayerPrefs.DeleteKey(BriefingKey);
        ControlsHint.ResetShown();
        PlayerPrefs.Save();
    }

    // Tips waiting to show, one after another, and whether the queue is running
    private readonly System.Collections.Generic.Queue<Tip> tipQueue = new System.Collections.Generic.Queue<Tip>();
    private bool tipQueueRunning;

    // Times the operation briefing has shown; -1 once the player asked not to see it (or the guide) again
    private const string BriefingKey = "ContainmentBriefing";
    private const int BriefingRuns = 2;
    private bool briefingChecked, guideWorkshopReached;
    private int guidedWave = -1;
    private MenuDialog briefingDialog;

    private bool FieldGuideActive => PlayerPrefs.GetInt(BriefingKey, 0) >= 0
        && Profile.outbreak.patientZeroOperations == 0 && Profile.outbreak.containmentExtractions == 0;

    // Local, every frame in a Containment 09 operation
    private void UpdateOperationGuide()
    {
        if (!IsCoop || !FacilityBalanceEnabled || InRange || state != GameState.Playing || Object == null || !Object.IsValid) return;
        if (promptWorkshop) guideWorkshopReached = true;
        if (OutbreakPhase != CoopPhase.Preparing || Player.Local == null || Player.Local.IsDead) return;
        if (!briefingChecked)
        {
            briefingChecked = true;
            int shown = PlayerPrefs.GetInt(BriefingKey, 0);
            if (shown >= 0 && shown < BriefingRuns)
            {
                PlayerPrefs.SetInt(BriefingKey, shown + 1);
                PlayerPrefs.Save();
                QueueTips(BriefingTips());
                guidedWave = OutbreakWave;
            }
        }
        if (guidedWave == OutbreakWave || !FieldGuideActive) return;
        guidedWave = OutbreakWave;
        FieldGuide.Step step = FieldGuide.Next(OutbreakWave, OpenDoors, guideWorkshopReached || !HasWorkshop, PowerRestored,
            QuestRules.Count(QuestLogs), QuestRules.LogCount, QuestDecoded, QuestComplete, ExtractionStarted);
        if (step != FieldGuide.Step.None) QueueTips(new[] { new Tip("NEXT  ·  " + FieldGuide.Text(step), UITheme.Sparkle) });
    }

    // The briefing as tips in play: the essentials, then where the full card is
    private Tip[] BriefingTips()
    {
        return new[]
        {
            new Tip("CONTAINMENT 09  ·  NO WAVES: 13 OBJECTIVES IN THREE ACTS", UITheme.ThinRing),
            new Tip("START EACH OBJECTIVE DURING A PREPARATION  ·  WAIT TOO LONG AND THE FACILITY ALARM SENDS THEM TO YOU", UITheme.Ring),
            new Tip("THE TRACKER SHOWS YOUR NEXT STEP  ·  THE FULL BRIEFING IS IN THE PAUSE MENU", UITheme.Sparkle),
        };
    }

    // An offline run without bot squadmates: nobody can join, so nothing about a squad applies
    private bool AloneInRun => IsCoop && botSetting == 0 && NetworkSession.IsPractice(Runner);

    // In a Containment 09 operation: the pause menu's BRIEFING
    public bool CanOpenOperationBriefing => IsCoop && FacilityBalanceEnabled && !InRange && state == GameState.Playing
        && Object != null && Object.IsValid;

    // The one-screen briefing (from the pause menu): what the operation is and how its systems fit together
    public void OpenOperationBriefing()
    {
        if (briefingDialog != null || MenuDialog.IsOpen) return;
        briefingDialog = MenuDialog.Open("OPERATION BRIEFING  ·  CONTAINMENT 09",
            "NO WAVES: 13 OBJECTIVES IN THREE ACTS. START EACH ONE DURING A PREPARATION, OR THE FACILITY ALARM SENDS THEM TO YOU. THE TRACKER SHOWS YOUR NEXT STEP.",
            "GOT IT", UITheme.ButtonStyle.Primary, () => briefingDialog = null,
            "HIDE GUIDE", () =>
            {
                briefingDialog = null;
                PlayerPrefs.SetInt(BriefingKey, -1);
                PlayerPrefs.Save();
            }, 760f);
        string[] lines =
        {
            "SCRAP  ·  ELIMINATIONS AND DAMAGE PAY YOU. CAPSHOTS PAY DOUBLE, CHAINS MORE.",
            "DOORS  ·  PRESS READY AT A DOOR. THE SQUAD'S FACILITY FUND PAYS FIRST, THEN YOUR SCRAP.",
            "WORKSHOP  ·  ONE UPGRADE CARD PER CLEARED OBJECTIVE, REROLL FOR SCRAP. DRONE MODS ANY TIME.",
            "REACTOR  ·  RESTORE POWER FOR POWERED ROUTES, TRAPS, CONSOLES AND CHEAPER UPGRADES.",
            "OPERATION  ·  LOGS, THE WARDEN, THREE DEVICE STAGES, THE OVERSEER, THE DECODE, THEN PATIENT ZERO IN THE VAULT.",
            "ALARM  ·  LET A PREPARATION RUN OUT WITHOUT AN OBJECTIVE AND THE FACILITY SENDS THEM TO YOU, HARDER EACH TIME.",
            "SQUAD  ·  HOLD GRAB BY A DOWNED SQUADMATE TO REVIVE. PING ENEMIES AND PLACES FOR THE TEAM.",
        };
        for (int i = 0; i < lines.Length - (AloneInRun ? 1 : 0); i++) // the last line is about the squad
        {
            Text text = UITheme.NewLabel(briefingDialog.Content, lines[i], UITheme.MenuBodySize - 4, UITheme.HudText, TextAnchor.MiddleLeft, 34f);
            UITheme.SetFont(text, UITheme.FontRole.Data);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
        }
    }

    // Local, every frame
    private void UpdateModeTips()
    {
        UpdateOperationGuide();
        if (modeTipsStarted || InRange || state != GameState.Playing || Player.Local == null || Player.Local.IsDead) return;
        modeTipsStarted = true;
        var tips = new System.Collections.Generic.List<Tip>();
        // Touch players get no controls card (ControlsHint): tips about the on-screen controls instead
        if (TouchControls.UsingTouch && ControlsHint.ClaimTouchIntro())
        {
            tips.Add(new Tip("LEFT THUMB: MOVE  ·  PUSH FAR FORWARD TO SPRINT", UITheme.Ring));
            tips.Add(new Tip("MOVE MIDAIR AND TAP JUMP AGAIN TO DASH", UITheme.ThinRing));
            tips.Add(new Tip("DRAG ANYWHERE ELSE TO LOOK  ·  DRAG ON FIRE TO AIM WHILE SHOOTING", GunTipIcon()));
        }
        int bit = 1 << (int)mode;
        int seen = PlayerPrefs.GetInt(ModeTipsKey, 0);
        // Outbreak's are all about the squad: kept for the first run with one
        if ((seen & bit) == 0 && !AloneInRun)
        {
            PlayerPrefs.SetInt(ModeTipsKey, seen | bit);
            tips.AddRange(ModeTips());
        }
        if (tips.Count == 0) return;
        PlayerPrefs.Save();
        QueueTips(tips.ToArray());
    }

    private void QueueTips(Tip[] tips)
    {
        foreach (Tip tip in tips) tipQueue.Enqueue(tip);
        if (tipQueueRunning || tipQueue.Count == 0) return;
        tipQueueRunning = true;
        StartCoroutine(ShowQueuedTips());
    }

    private struct Tip
    {
        public string text;
        public Sprite icon;
        public Tip(string text, Sprite icon) { this.text = text; this.icon = icon; }
    }

    private IEnumerator ShowQueuedTips()
    {
        yield return new WaitForSecondsRealtime(ModeTipsDelay);
        while (tipQueue.Count > 0)
        {
            while (Pause.paused) yield return null;
            if (state != GameState.Playing || matchEnded)
            {
                tipQueue.Clear();
                break;
            }
            Tip tip = tipQueue.Dequeue();
            string text = TipText(tip.text);
            ShowTip(text, tip.icon);
            // The next one once this one has been read
            yield return new WaitForSecondsRealtime(PopupQueue.HoldSeconds(text, PopupQueue.Kind.Tip, false) + ModeTipsGap);
        }
        tipQueueRunning = false;
    }

    // A tip's parts ("A  ·  B", "A / B") on lines of their own; on a phone they run on, to stay clear of
    // the crosshair
    private static string TipText(string tip) => UITheme.IsPhone ? tip : tip.Replace("  ·  ", "\n").Replace(" / ", "\n");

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
