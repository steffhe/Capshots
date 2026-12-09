using System.Collections.Generic;
using NUnit.Framework;

public class MatchAwardsTests
{
    private static MatchAwards.Tally T(int actor, int kills, int deaths, int capshots = 0, int grenades = 0, int streak = 0)
    {
        return new MatchAwards.Tally { actor = actor, name = "P" + actor, kills = kills, deaths = deaths, capshots = capshots, grenadeKills = grenades, bestStreak = streak };
    }

    private static MatchAwards.Award Find(List<MatchAwards.Award> awards, string title)
    {
        foreach (MatchAwards.Award a in awards) if (a.title == title) return a;
        Assert.Fail("No " + title + " award");
        return default;
    }

    [Test]
    public void CoopAwards_UseRevivesAndUpgradeTiersAndExcludeDownedUntouchable()
    {
        var fighter = T(1, 20, 0, capshots: 7);
        fighter.downs = 1;
        var support = T(2, 4, 0, capshots: 2);
        support.revives = 5;
        support.upgradeTiers = 8;
        var chosen = MatchAwards.ChooseCoop(new List<MatchAwards.Tally> { fighter, support });
        Assert.AreEqual(1, Find(chosen, "SHARPSHOOTER").actor);
        Assert.AreEqual(2, Find(chosen, "LIFELINE").actor);
        Assert.AreEqual(2, Find(chosen, "ENGINEER").actor);
        Assert.LessOrEqual(chosen.FindAll(a => a.actor == 2).Count, MatchAwards.MaxAwardsPerPlayer);
        // Isolate survival from competing categories to check eligibility even when the
        // strongest support player has more qualifying awards than can fit on their card.
        support.revives = 0;
        support.upgradeTiers = 0;
        var survival = MatchAwards.ChooseCoop(new List<MatchAwards.Tally> { fighter, support });
        Assert.AreEqual(2, Find(survival, "UNTOUCHABLE").actor);
    }

    [Test]
    public void NoAwards_WithFewerThanTwoPlayers()
    {
        Assert.IsEmpty(MatchAwards.Choose(new List<MatchAwards.Tally> { T(1, 10, 0, capshots: 5) }));
        Assert.IsEmpty(MatchAwards.Choose(null));
    }

    [Test]
    public void EachAward_GoesToWhoeverDidItMost()
    {
        var players = new List<MatchAwards.Tally>
        {
            T(1, kills: 8, deaths: 2, capshots: 1, grenades: 0, streak: 4),
            T(2, kills: 5, deaths: 6, capshots: 3, grenades: 2, streak: 2),
            T(3, kills: 3, deaths: 0, capshots: 0, grenades: 0, streak: 1),
        };
        var awards = MatchAwards.Choose(players);

        Assert.AreEqual(2, Find(awards, "CAPSHOT KING").actor);
        Assert.AreEqual(1, Find(awards, "ON A ROLL").actor);
        Assert.AreEqual(2, Find(awards, "DEMOLITION EXPERT").actor);
        // Zero deaths and enough kills to qualify.
        Assert.AreEqual(3, Find(awards, "UNTOUCHABLE").actor);
        Assert.LessOrEqual(awards.Count, MatchAwards.MaxAwards);
    }

    [Test]
    public void AwardsNobodyQualifiesFor_AreLeftOut()
    {
        var players = new List<MatchAwards.Tally> { T(1, 2, 0, streak: 2), T(2, 0, 2) };
        var awards = MatchAwards.Choose(players);
        Assert.IsEmpty(awards);
    }

    [Test]
    public void Ties_GoToMoreKills()
    {
        var players = new List<MatchAwards.Tally> { T(1, 3, 2, capshots: 2), T(2, 6, 4, capshots: 2) };
        Assert.AreEqual(2, Find(MatchAwards.Choose(players), "CAPSHOT KING").actor);
    }

    [Test]
    public void UntouchableRequiresZeroDeaths()
    {
        var players = new List<MatchAwards.Tally> { T(1, 10, 1), T(2, 3, 0) };
        var award = Find(MatchAwards.Choose(players), "UNTOUCHABLE");
        Assert.AreEqual(2, award.actor);
        Assert.AreEqual("0 DEATHS", award.detail);
    }

    [Test]
    public void EqualTiesUseActorIdRegardlessOfInputOrder()
    {
        var players = new List<MatchAwards.Tally> { T(8, 5, 0, 4), T(2, 5, 0, 4) };
        var awards = MatchAwards.Choose(players);
        Assert.AreEqual(2, Find(awards, "CAPSHOT KING").actor);
        Assert.AreEqual(2, Find(awards, "UNTOUCHABLE").actor);
    }

    [Test]
    public void PackAndUnpack_RoundTrip_AndKeepSeparatorsOutOfNames()
    {
        var awards = new List<MatchAwards.Award>
        {
            new MatchAwards.Award { title = "CAPSHOT KING", detail = "3 CAPSHOTS", actor = 4, name = "Odd|Name" },
            new MatchAwards.Award { title = "UNTOUCHABLE", detail = "0 DEATHS", actor = 101, name = "Volt BOT" },
        };
        var back = MatchAwards.Unpack(MatchAwards.Pack(awards));
        Assert.AreEqual(2, back.Count);
        Assert.AreEqual("CAPSHOT KING", back[0].title);
        Assert.AreEqual("3 CAPSHOTS", back[0].detail);
        Assert.AreEqual(4, back[0].actor);
        Assert.AreEqual("Odd/Name", back[0].name);
        Assert.AreEqual(101, back[1].actor);
        Assert.IsEmpty(MatchAwards.Unpack(""));
    }

    [Test]
    public void GroupByPlayer_OneGroupPerPlayer_InOrderOfTheirFirstAward()
    {
        var awards = new List<MatchAwards.Award>
        {
            new MatchAwards.Award { title = "CAPSHOT KING", actor = 7 },
            new MatchAwards.Award { title = "ON A ROLL", actor = 3 },
            new MatchAwards.Award { title = "STICKY FINGERS", actor = 7 },
            new MatchAwards.Award { title = "PUNCHING BAG", actor = 9 },
        };
        var groups = MatchAwards.GroupByPlayer(awards);
        Assert.AreEqual(3, groups.Count);
        Assert.AreEqual(7, groups[0][0].actor);
        Assert.AreEqual(2, groups[0].Count);
        Assert.AreEqual("CAPSHOT KING", groups[0][0].title);
        Assert.AreEqual("STICKY FINGERS", groups[0][1].title);
        Assert.AreEqual(3, groups[1][0].actor);
        Assert.AreEqual(9, groups[2][0].actor);
        Assert.IsEmpty(MatchAwards.GroupByPlayer(null));
    }

    [Test]
    public void ObjectiveAwardsRespectModeAndCardBudgets()
    {
        var a = T(1, 8, 2, capshots: 5, grenades: 3, streak: 5);
        a.score = 20; a.denies = 4; a.captures = 3; a.zoneSeconds = 50; a.assists = 5;
        var b = T(2, 4, 2); b.denies = 6; b.assists = 6;
        var players = new List<MatchAwards.Tally> { a, b };
        var chosen = MatchAwards.Choose(players, MatchAwards.Mode.TeamCapGrab);
        Assert.AreEqual(1, Find(chosen, "CAP COLLECTOR").actor);
        Assert.AreEqual(2, Find(chosen, "CAP GUARDIAN").actor);
        Assert.AreEqual(2, Find(chosen, "WINGMAN").actor);
        Assert.IsFalse(chosen.Exists(x => x.title == "CONQUEROR"));
        foreach (var group in MatchAwards.GroupByPlayer(chosen))
            Assert.LessOrEqual(group.Count, MatchAwards.MaxAwardsPerPlayer);
        Assert.LessOrEqual(MatchAwards.GroupByPlayer(chosen).Count, MatchAwards.MaxShowcasedPlayers);
    }

    [Test]
    public void AccuracyRequiresSampleSizeAndArsenalRequiresFourForms()
    {
        var a = T(1, 4, 2); a.shots = 29; a.hits = 29; a.weaponMask = 7;
        var b = T(2, 4, 2); b.shots = 50; b.hits = 35; b.weaponMask = 15;
        var chosen = MatchAwards.Choose(new List<MatchAwards.Tally> { a,b });
        Assert.AreEqual(2, Find(chosen, "DEADEYE").actor);
        Assert.AreEqual("70% SHOT ACCURACY", Find(chosen, "DEADEYE").detail);
        Assert.AreEqual(2, Find(chosen, "ARSENAL MASTER").actor);
    }

    [Test]
    public void GoldenAndHeistAwardsRewardActualObjectives()
    {
        var a = T(1, 3, 1); a.score = 20; a.longestHold = 11; a.returns = 2;
        var b = T(2, 3, 1); b.score = 15; b.longestHold = 14; b.carrierStops = 4;
        var players = new List<MatchAwards.Tally> { a,b };
        var golden = MatchAwards.Choose(players, MatchAwards.Mode.GoldenCap);
        Assert.AreEqual(1, Find(golden, "CROWN KEEPER").actor);
        Assert.AreEqual(2, Find(golden, "ROYAL REIGN").actor);
        var heist = MatchAwards.Choose(players, MatchAwards.Mode.CapHeist);
        Assert.AreEqual(1, Find(heist, "CAP RESCUER").actor);
        Assert.AreEqual(2, Find(heist, "LAST LINE").actor);
        Assert.IsFalse(heist.Exists(x => x.title == "CROWN KEEPER"));
    }

    [Test]
    public void NewAwards_ChainReactionCapThiefAndFirstBlood()
    {
        var players = new List<MatchAwards.Tally>
        {
            new MatchAwards.Tally { actor = 1, name = "P1", kills = 4, deaths = 1, bestMultiKill = 3, firstBlood = true },
            new MatchAwards.Tally { actor = 2, name = "P2", kills = 2, deaths = 1, snatches = 2, bestMultiKill = 1 },
        };
        var awards = MatchAwards.Choose(players);

        Assert.AreEqual(1, Find(awards, "CHAIN REACTION").actor);
        Assert.AreEqual("TRIPLE KILL", Find(awards, "CHAIN REACTION").detail);
        Assert.AreEqual(2, Find(awards, "CAP THIEF").actor);
        Assert.AreEqual(1, Find(awards, "FIRST BLOOD").actor);
        Assert.LessOrEqual(awards.Count, MatchAwards.MaxAwards);
    }
}
