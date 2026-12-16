using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Player cards in a match (PlayerCardUI, opened from the PLAYERS list): every human sends the host its
// shared profile facts (PlayerCardRules) after registering; the host cleans them, passes each one on to
// everyone and sends a newcomer the cards it already has. Display only: no simulation or scoreboard
// state, nothing for bots, and after a host migration every peer registers and sends its card again.
public partial class Manager
{
    // Everyone: cards by actor. Host: the same, to hand to newcomers.
    private readonly Dictionary<int, string> playerCards = new Dictionary<int, string>();

    private void SendCard()
    {
        if (Runner == null || Runner.IsSinglePlayer || InRange) return;
        RPC_SendCard(PlayerCardRules.Clean(PlayerCardRules.FromProfile(Launcher.myProfile, Friends.MyTag)));
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SendCard(string card, RpcInfo info = default)
    {
        PlayerRef owner = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        card = PlayerCardRules.Clean(card);
        if (card.Length == 0) return;
        if (owner != Runner.LocalPlayer)
            foreach (KeyValuePair<int, string> known in playerCards)
                if (known.Key != owner.PlayerId) RPC_CardFor(owner, PlayerRef.FromEncoded(known.Key + 1), known.Value);
        RPC_CardOf(owner, card);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CardOf(PlayerRef owner, string card) => playerCards[owner.PlayerId] = PlayerCardRules.Clean(card);

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CardFor([RpcTarget] PlayerRef target, PlayerRef owner, string card) => playerCards[owner.PlayerId] = PlayerCardRules.Clean(card);

    // From the PLAYERS list: the card of a human in this match
    private void OpenPlayerCard(PlayerRef player)
    {
        if (!Stats.TryGet(player, out PlayerStats stats)) return;
        string name = stats.Username.ToString();
        string state = "LEVEL " + stats.Level + (IsTeamMode && stats.Team <= 1 ? "  ·  " + TeamNames[stats.Team] : "") +
                       (player == HostPlayer ? "  ·  HOST" : "");
        PlayerCard card = playerCards.TryGetValue(player.PlayerId, out string text) ? PlayerCardRules.Decode(text) : null;
        PlayerCardUI.Open(name, state, stats.Hat, stats.Face, stats.Level, card, IsCoop, true);
    }
}
