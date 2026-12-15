using Fusion;
using UnityEngine;

// Gun Game (GunGameRules): everyone's gun form follows their place on the ladder, two kills on each
// form; after the last form the player is unarmed (Weapon hides and locks the gun) and a kill with
// the free hand (a snatch or a shove) wins. The ladder kills are the scoreboard's kills, so
// the win check and sorting work unchanged; Weapon asks GunGameSlot which form a player holds.
public partial class Manager
{
    public bool IsGunGame => mode == MatchMode.GunGame;

    // The step this player was last told about, so each climb is called out once
    private int announcedGunGameStep = -1;

    // The loadout index of the form this player holds now
    public int GunGameSlot(int actor, Gun[] loadout, int fallback)
    {
        int index = FindPlayerIndex(actor);
        int kills = index >= 0 ? playerInfo[index].kills : 0;
        return GunGameRules.SlotFor(loadout, GunGameRules.StepFor(kills), fallback);
    }

    // Host only: whether this kill moves the killer up the ladder. Gun kills on the forms; once unarmed,
    // only a snatch or shove kill, which wins. Grenades and falls never.
    private bool GunGameCounts(PlayerRef killer, string weaponName)
    {
        if (!Stats.TryGet(killer, out PlayerStats stats)) return false;
        bool gunKill = weaponName != ShoveWeaponName && weaponName != SnatchWeaponName && GunGameRules.Counts(weaponName, PlasmaWeaponName);
        return GunGameRules.KillCounts(stats.Kills, gunKill, weaponName == SnatchWeaponName || weaponName == ShoveWeaponName);
    }

    // The player has finished the ladder and has no gun: only a snatch or shove kill can win (Weapon, bots)
    public bool GunGameUnarmed(int actor)
    {
        if (!IsGunGame) return false;
        int index = FindPlayerIndex(actor);
        return index >= 0 && GunGameRules.Unarmed(playerInfo[index].kills);
    }

    // The local player climbed the ladder: the new form in the middle of the screen
    private void AnnounceGunGameStep()
    {
        if (!IsGunGame || myind < 0 || myind >= playerInfo.Count) return;
        int kills = playerInfo[myind].kills;
        int step = GunGameRules.StepFor(kills);
        // The unarmed snatch is a step of its own, after the last form
        int announce = HudRules.GunGameForm(kills);
        bool first = announcedGunGameStep < 0;
        if (announce == announcedGunGameStep) return;
        announcedGunGameStep = announce;
        if (first || state != GameState.Playing || kills >= GunGameRules.KillsToWin) return;

        bool last = step == GunGameRules.Ladder.Length - 1;
        if (GunGameRules.Unarmed(kills))
        {
            string key = TouchControls.UsingTouch ? "GRAB" : ControlsHint.UsingGamepad() ? "D-PAD RIGHT" : ControlsHint.Key(GameInput.Snatch);
            FeedbackUI.Callout("NO GUN", $"SNATCH OR SHOVE A KILL TO WIN  ({key})", 1, true, priority: HudAttention.Priority.High);
            return;
        }
        FeedbackUI.Callout(GunGameRules.Ladder[step].ToUpperInvariant(), last ? "LAST FORM: THEN A SNATCH OR SHOVE KILL TO WIN" : $"STEP {step + 1} OF {GunGameRules.Steps}", last ? 1 : 0, last, priority: HudAttention.Priority.High);
    }
}
