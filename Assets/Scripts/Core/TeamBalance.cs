// Evening out the teams during a match (Manager.Spawning.cs, host only): when people leave and one team
// ends up two or more bigger, the next player on it to respawn moves to the other team. A bot on the
// bigger team is moved before any person (so people only move when there's no bot to move), and the
// moved player's score stays with the team they earned it for (Manager.Teams.cs).
public static class TeamBalance
{
    // How much bigger a team must be before anyone is moved (one more is just an odd number of players)
    public const int Gap = 2;

    public static bool ShouldMove(int ownTeamSize, int otherTeamSize, bool isBot, int botsOnOwnTeam) =>
        ownTeamSize - otherTeamSize >= Gap && (isBot || botsOnOwnTeam == 0);
}
