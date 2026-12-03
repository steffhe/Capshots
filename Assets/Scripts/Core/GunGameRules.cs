// Gun Game: everyone climbs the same ladder of gun forms, KillsPerStep kills on each. After the last
// form the player has no gun at all, and the first to then get a kill with the free hand (a snatch
// or a shove, Weapon.Snatch) wins. Only gun kills count on the forms (not grenades or shoves), and only
// a grab kill at the end. The
// match (Manager, Weapon) moves each player's gun along as they score; the rules are here so the EditMode
// tests can check them.
public static class GunGameRules
{
    // The ladder, by gun name (Gun.gunName): the forgiving automatic first, the sniper rifle last
    public static readonly string[] Ladder = { "Machine Gun", "Shotgun", "Pistol", "Sniper Rifle" };
    public const int KillsPerStep = 2;
    // Gun kills to finish the ladder; then one grab kill (snatch or shove) wins
    public static int GunKills => Ladder.Length * KillsPerStep;
    public static int KillsToWin => GunKills + 1;
    // Steps in all, for "2/5": the forms, then the snatch
    public static int Steps => Ladder.Length + 1;

    // The ladder is done: no gun, only a grab kill can win
    public static bool Unarmed(int kills) => kills >= GunKills;

    // The form step (0 = first form) for a player with this many ladder kills; the last form once
    // unarmed (see Unarmed)
    public static int StepFor(int kills)
    {
        if (kills < 0) kills = 0;
        int step = kills / KillsPerStep;
        return step < Ladder.Length ? step : Ladder.Length - 1;
    }

    // Kills still needed on this step before the next form (or the win, on the last step)
    public static int KillsLeftOnStep(int kills)
    {
        if (kills < 0) kills = 0;
        if (kills >= KillsToWin) return 0;
        if (Unarmed(kills)) return KillsToWin - kills;
        return KillsPerStep - kills % KillsPerStep;
    }

    // Whether a kill with this weapon is a gun kill, the kind that moves a player up the forms
    public static bool Counts(string weaponName, string grenadeName)
    {
        return !string.IsNullOrEmpty(weaponName) && weaponName != grenadeName && weaponName != "Fell";
    }

    // Whether a kill moves a player with this many ladder kills on: gun kills on the forms, a grab kill
    // (a snatch or a shove) once unarmed, where it wins. Grenades never count.
    public static bool KillCounts(int kills, bool gunKill, bool grab)
    {
        if (kills < 0 || kills >= KillsToWin) return false;
        return Unarmed(kills) ? grab : gunKill;
    }

    // The loadout index of a step's form, or fallback if the loadout hasn't got it
    public static int SlotFor(Gun[] loadout, int step, int fallback)
    {
        if (step < 0) step = 0;
        if (step >= Ladder.Length) step = Ladder.Length - 1;
        return GunForms.IndexOf(loadout, Ladder[step], fallback);
    }
}
