using System.Collections.Generic;
using UnityEngine;
using Fusion;

// Bots' small talk (host only): now and then a bot says hello when the match starts, "gg" when it
// ends, and reacts to a capshot it took or landed (BotLogic.ChatLine). Lines go out through the
// ordinary chat RPC under the bot's actor, so everyone sees them like anyone's chat and can mute
// them. Cosmetic: not in Outbreak or the range, rate-limited, and not carried through host migration.
public partial class Manager
{
    private struct BotChatLine
    {
        public float at;
        public PlayerRef bot;
        public string line;
    }

    private const float BotChatGap = 6f, BotChatOwnGap = 25f;
    private readonly List<BotChatLine> botChatQueue = new List<BotChatLine>();
    private readonly Dictionary<PlayerRef, float> botChatNext = new Dictionary<PlayerRef, float>();
    private float botChatReady;

    private bool BotChatAllowed => HasStateAuthority && !IsCoop && !InRange;

    // Host: maybe queue a line for this bot, after a human-like pause
    private void BotSay(PlayerRef bot, BotLogic.ChatMoment moment, float delay)
    {
        if (!BotChatAllowed || !IsBot(bot) || Random.value > BotLogic.ChatChance(moment)) return;
        float at = Time.unscaledTime + delay;
        if (botChatNext.TryGetValue(bot, out float next) && at < next) return;
        botChatNext[bot] = at + BotChatOwnGap;
        botChatQueue.Add(new BotChatLine { at = at, bot = bot, line = BotLogic.ChatLine(moment, Random.Range(0, 1000)) });
    }

    // Host: a few bots greet or sign off together (match start and end)
    private void BotsSay(BotLogic.ChatMoment moment, int most)
    {
        if (!BotChatAllowed) return;
        int said = 0;
        for (int i = 0; i < bots.Count && said < most; i++)
        {
            int before = botChatQueue.Count;
            BotSay(bots[(i + Random.Range(0, bots.Count)) % bots.Count], moment, Random.Range(1.2f, 4.5f) + said * 1.5f);
            if (botChatQueue.Count > before) said++;
        }
    }

    // Host: reactions to a capshot kill between a bot and someone else
    private void BotChatOnKill(PlayerRef victim, PlayerRef killer, bool capshot)
    {
        if (!capshot || killer == victim || !killer.IsRealPlayer) return;
        if (IsBot(victim) && !IsBot(killer)) BotSay(victim, BotLogic.ChatMoment.WasCapshot, Random.Range(1.5f, 3f));
        else if (IsBot(killer) && !IsBot(victim)) BotSay(killer, BotLogic.ChatMoment.LandedCapshot, Random.Range(1f, 2.5f));
    }

    // Host, every tick: send lines that are due, spaced out so the chat never floods
    private void UpdateBotChat()
    {
        if (botChatQueue.Count == 0) return;
        float now = Time.unscaledTime;
        if (now < botChatReady) return;
        for (int i = 0; i < botChatQueue.Count; i++)
        {
            BotChatLine entry = botChatQueue[i];
            if (entry.at > now) continue;
            botChatQueue.RemoveAt(i);
            if (!Stats.ContainsKey(entry.bot)) return;
            RPC_Chat(entry.bot.PlayerId, entry.line);
            botChatReady = now + BotChatGap * Random.Range(.5f, 1f);
            return;
        }
    }
}
