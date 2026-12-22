using NUnit.Framework;

public class LobbyRulesTests
{
    [TestCase(LobbyRules.ConnectionPhase.Discovery, 20f)]
    [TestCase(LobbyRules.ConnectionPhase.Connecting, 45f)]
    [TestCase(LobbyRules.ConnectionPhase.LoadingScene, 90f)]
    [TestCase(LobbyRules.ConnectionPhase.Presentation, 30f)]
    [TestCase(LobbyRules.ConnectionPhase.Shutdown, 12f)]
    public void ConnectionDeadlinesArePhaseSpecific(LobbyRules.ConnectionPhase phase, float duration)
    {
        Assert.AreEqual(duration, LobbyRules.ConnectionTimeout(phase));
        Assert.IsFalse(LobbyRules.PhaseExpired(phase, 100f, 100f + duration - .01f));
        Assert.IsTrue(LobbyRules.PhaseExpired(phase, 100f, 100f + duration));
        Assert.IsFalse(LobbyRules.PhaseExpired(phase, 100f, 99f));
    }

    [TestCase(LobbyRules.ConnectionPhase.Discovery)]
    [TestCase(LobbyRules.ConnectionPhase.Connecting)]
    [TestCase(LobbyRules.ConnectionPhase.LoadingScene)]
    [TestCase(LobbyRules.ConnectionPhase.Presentation)]
    public void LateCompletionCannotReviveCancelledGeneration(LobbyRules.ConnectionPhase phase)
    {
        int generation = 7;
        Assert.IsTrue(LobbyRules.RequestCurrent(generation, generation, false, false));
        Assert.IsFalse(LobbyRules.RequestCurrent(generation, generation + 1, true, false));
        Assert.IsFalse(LobbyRules.RequestCurrent(generation, generation + 1, false, false));
        Assert.IsFalse(LobbyRules.RequestCurrent(generation + 1, generation + 1, false, true));
        Assert.IsFalse(LobbyRules.PhaseExpired(phase, 100, 100));
        Assert.IsTrue(LobbyRules.RequestCurrent(generation + 1, generation + 1, false, false));
    }

    [TestCase(true, false, false, true, true)]
    [TestCase(false, false, false, true, false)] // Replaced runner completes late
    [TestCase(true, true, false, true, false)]   // Shutdown wins even with a valid lobby
    [TestCase(true, false, true, true, false)]   // Leave and migration complete together
    [TestCase(true, false, false, false, false)] // Simulation stopped without a callback
    public void SuccessfulTaskStillRequiresLiveConnection(bool owns, bool stopped, bool leaving, bool ready, bool expected)
    {
        Assert.AreEqual(expected, LobbyRules.CanAcceptConnection(owns, stopped, leaving, ready));
    }

    [TestCase(false, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    public void OnlySuccessfulSettledShutdownPermitsReplacement(bool settled, bool succeeded, bool expected)
        => Assert.AreEqual(expected, LobbyRules.MayReplacePeer(settled, succeeded));

    [Test]
    public void DuplicateRecoveryAndInterruptedMigrationCannotReusePriorRequest()
    {
        Assert.IsFalse(LobbyRules.RequestCurrent(12, 12, true, false));
        Assert.IsFalse(LobbyRules.RequestCurrent(12, 13, false, false));
        Assert.IsFalse(LobbyRules.RequestCurrent(13, 13, false, true));
        Assert.IsTrue(LobbyRules.RequestCurrent(13, 13, false, false));
    }

    [Test]
    public void LaunchChargesThenClimbsIntoTheSkyAndVanishesBeforeTheCover()
    {
        float apexAt=LobbyPresentationRules.LaunchBoostAt+LobbyPresentationRules.LaunchBoostTime;
        Assert.AreEqual(0f,LobbyPresentationRules.LaunchHeight(0f));
        Assert.Less(LobbyPresentationRules.LaunchHeight(1.5f),.55f);
        Assert.AreEqual(.55f,LobbyPresentationRules.LaunchHeight(LobbyPresentationRules.LaunchBoostAt),.001f);
        // Still hovering halfway through the countdown, at the apex by the cover even with the full stagger
        Assert.Less(LobbyPresentationRules.LaunchHeight(1.5f,.18f),.55f);
        Assert.Greater(LobbyPresentationRules.LaunchHeight(2.2f),12f);
        Assert.AreEqual(.55f+LobbyPresentationRules.LaunchApex,LobbyPresentationRules.LaunchHeight(LobbyPresentationRules.LaunchCoverAt,.18f),.001f);
        Assert.LessOrEqual(apexAt+.18f,LobbyPresentationRules.LaunchCoverAt);
        Assert.LessOrEqual(LobbyPresentationRules.LaunchCoverAt + .25f, 3f, "Loading fade must finish before scene handoff");
        Assert.AreEqual(0f,LobbyPresentationRules.LaunchThrust(3.2f,.18f));
        Assert.AreEqual(0f,LobbyPresentationRules.LaunchThrust(apexAt+.001f));
        Assert.Greater(LobbyPresentationRules.LaunchThrust(2.1f),LobbyPresentationRules.LaunchThrust(.7f));
        float last=0;
        for(int i=0;i<=300;i++)
        {
            float height=LobbyPresentationRules.LaunchHeight(i*.01f);
            Assert.GreaterOrEqual(height,last);
            last=height;
        }
    }

    [Test]
    public void LaunchedDroneShrinksAwayAndVanishesAtTheStarBlinksPeak()
    {
        float apexAt=LobbyPresentationRules.LaunchBoostAt+LobbyPresentationRules.LaunchBoostTime;
        Assert.AreEqual(1f,LobbyPresentationRules.LaunchShrink(LobbyPresentationRules.LaunchBoostAt));
        Assert.Less(LobbyPresentationRules.LaunchShrink(apexAt-.05f),.4f);
        Assert.AreEqual(0f,LobbyPresentationRules.LaunchShrink(apexAt+.001f));
        Assert.Greater(LobbyPresentationRules.LaunchShrink(apexAt,.18f),0f,"A staggered drone is still climbing");
        Assert.AreEqual(0f,LobbyPresentationRules.LaunchBlink(LobbyPresentationRules.LaunchBoostAt));
        Assert.AreEqual(DeploymentRules.BlinkPeak,LobbyPresentationRules.LaunchBlink(apexAt),.001f);
        Assert.AreEqual(1f,LobbyPresentationRules.LaunchBlink(apexAt+LobbyPresentationRules.LaunchBlinkTime+.001f));
        // The camera holds its framing through the hover and pans up after the boost
        Assert.AreEqual(0f,LobbyPresentationRules.LaunchPan(.3f));
        Assert.Greater(LobbyPresentationRules.LaunchPan(LobbyPresentationRules.LaunchApex),.9f);
        Assert.LessOrEqual(LobbyPresentationRules.LaunchPan(LobbyPresentationRules.LaunchApex),1f);
    }

    [TestCase(-1,0f)]
    [TestCase(0,0f)]
    [TestCase(1,.06f)]
    [TestCase(3,.18f)]
    [TestCase(17,.06f)]
    public void LaunchStaggerIsBoundedAndActorBased(int actor,float stagger)
        => Assert.AreEqual(stagger,LobbyPresentationRules.LaunchStagger(actor),.0001f);

    [TestCase(-1,0,0f)]
    [TestCase(3,3000,0f)]
    [TestCase(2,1650,1.35f)]
    [TestCase(1,350,2.65f)]
    [TestCase(2,0,1f)]
    [TestCase(3,9000,0f)]
    public void CountdownClockUsesBoundedHostRemainingTime(int countdown,int remaining,float elapsed)
        => Assert.AreEqual(elapsed,LobbyPresentationRules.CountdownElapsed(countdown,remaining),.001f);

    [TestCase(1, 1, false, true)]
    [TestCase(3, 3, false, true)]
    [TestCase(3, 2, false, false)]
    [TestCase(3, 0, false, false)]
    [TestCase(0, 0, false, false)]
    [TestCase(3, 0, true, true)]
    [TestCase(0, 0, true, true)]
    public void CanStart_WhenEveryoneIsReady_OrTheHostForcesIt(int people, int ready, bool forced, bool expected)
    {
        Assert.AreEqual(expected, LobbyRules.CanStart(people, ready, forced));
    }

    [Test]
    public void Status_CountsWhoIsStillNotReady()
    {
        Assert.AreEqual("WAITING FOR 1 PLAYER TO READY UP", LobbyRules.Status(3, 2, false));
        Assert.AreEqual("WAITING FOR 3 PLAYERS TO READY UP", LobbyRules.Status(3, 0, false));
        Assert.AreEqual("EVERYONE'S READY", LobbyRules.Status(3, 3, false));
        Assert.AreEqual("WAITING FOR PLAYERS", LobbyRules.Status(0, 0, false));
    }

    [Test]
    public void Status_DuringTheCountdown_SaysWhoStartedIt()
    {
        Assert.AreEqual("EVERYONE'S READY", LobbyRules.Status(2, 2, true));
        Assert.AreEqual("THE HOST STARTED THE MATCH", LobbyRules.Status(2, 1, true));
    }

    [Test]
    public void DiscoveryPolicySurvivesMapVoteWithoutRequiringReadyUp()
    {
        int flags = LobbyRules.FriendsLobby;
        Assert.IsTrue(LobbyRules.NeedsReadyUp(flags));
        Assert.IsTrue(LobbyRules.IsUnlisted(flags));
        flags = LobbyRules.AfterVote(flags);
        Assert.IsFalse(LobbyRules.NeedsReadyUp(flags));
        Assert.IsTrue(LobbyRules.IsUnlisted(flags));
        Assert.AreEqual(LobbyRules.ReadyUp, LobbyRules.WithUnlisted(LobbyRules.FriendsLobby, false));
        Assert.AreEqual(0, LobbyRules.AfterVote(LobbyRules.ReadyUp));
    }

    [Test]
    public void DedicatedDeploymentRequiresRegisteredHumansEvenWhenForced()
    {
        Assert.IsFalse(LobbyRules.CanDeploy(0, 0, 0, true));
        Assert.IsFalse(LobbyRules.CanDeploy(3, 2, 2, true));
        Assert.IsFalse(LobbyRules.CanDeploy(3, 3, 2, false));
        Assert.IsTrue(LobbyRules.CanDeploy(3, 3, 2, true));
        Assert.IsTrue(LobbyRules.CanDeploy(1, 1, 1, false));
    }

    [Test]
    public void DedicatedIdentitySurvivesDeploymentAndDiscoveryChanges()
    {
        int flags = LobbyRules.EnterDedicated(LobbyRules.FriendsLobby);
        Assert.IsTrue(LobbyRules.IsDedicated(flags));
        Assert.IsTrue(LobbyRules.NeedsReadyUp(flags));
        flags = LobbyRules.AfterVote(flags);
        Assert.IsFalse(LobbyRules.NeedsReadyUp(flags));
        Assert.IsTrue(LobbyRules.IsDedicated(flags));
        Assert.IsTrue(LobbyRules.IsUnlisted(flags));
        Assert.IsTrue(LobbyRules.IsDedicated(LobbyRules.WithUnlisted(flags, false)));
    }

    [Test]
    public void PartyReturnPreservesDiscoveryAndIncrementsGeneration()
    {
        int flags = LobbyRules.EnterDedicated(LobbyRules.FriendsLobby);
        int playing = LobbyRules.AfterVote(flags);
        Assert.IsTrue(LobbyRules.ReturnsToLobby(playing, false));
        Assert.IsFalse(LobbyRules.ReturnsToLobby(playing, true));
        Assert.IsFalse(LobbyRules.ReturnsToLobby(0, false));
        int returned = LobbyRules.NextLobby(playing);
        Assert.IsTrue(LobbyRules.NeedsReadyUp(returned));
        Assert.IsTrue(LobbyRules.IsUnlisted(returned));
        Assert.IsTrue(LobbyRules.IsDedicated(returned));
        Assert.AreEqual(1, LobbyRules.Generation(returned));
        Assert.AreEqual(1, LobbyRules.Generation(LobbyRules.WithUnlisted(LobbyRules.AfterVote(returned), false)));
        Assert.AreEqual(2, LobbyRules.Generation(LobbyRules.NextLobby(LobbyRules.AfterVote(returned))));
    }

    [Test]
    public void PartyRotationUsesVoteOrRetainsCurrentMap()
    {
        Assert.AreEqual(3, LobbyRules.ReturnMap(1, 3, false));
        Assert.AreEqual(1, LobbyRules.ReturnMap(1, 3, true));
        Assert.AreEqual(1, LobbyRules.ReturnMap(1, -1, false));
    }

    [Test]
    public void TransitionMarkerDoesNotAlterGenerationOrDiscovery()
    {
        int stable = LobbyRules.NextLobby(LobbyRules.EnterDedicated(LobbyRules.FriendsLobby));
        int marked = LobbyRules.WithTransition(stable, true);
        Assert.IsTrue(LobbyRules.IsTransitioning(marked));
        Assert.IsTrue(LobbyRules.IsUnlisted(marked));
        Assert.AreEqual(LobbyRules.Generation(stable), LobbyRules.Generation(marked));
        Assert.AreEqual(stable, LobbyRules.WithTransition(marked, false));
        Assert.IsFalse(LobbyRules.IsTransitioning(LobbyRules.NextLobby(marked)));
    }

    [TestCase(1, 0, true)]
    [TestCase(0, 1, false)]
    [TestCase(2, 2, false)]
    [TestCase(0, 134217727, true)]
    [TestCase(134217727, 0, false)]
    [TestCase(-1, 0, false)]
    public void GenerationsNeverRollBack(int candidate, int current, bool expected)
    {
        Assert.AreEqual(expected, LobbyRules.IsNewerGeneration(candidate, current));
    }

    [Test]
    public void MigrationRecoversTransitionsButNotAnActiveMatch()
    {
        int playing = LobbyRules.AfterVote(LobbyRules.EnterDedicated(LobbyRules.FriendsLobby));
        Assert.IsFalse(LobbyRules.RecoverToLobby(playing, false, false, false));
        Assert.IsTrue(LobbyRules.RecoverToLobby(LobbyRules.WithTransition(playing, true), false, false, false));
        Assert.IsTrue(LobbyRules.RecoverToLobby(playing, true, false, false));
        Assert.IsTrue(LobbyRules.RecoverToLobby(playing, false, true, false));
        Assert.IsTrue(LobbyRules.RecoverToLobby(playing, false, false, true));
        Assert.IsFalse(LobbyRules.RecoverToLobby(0, true, true, true));
    }

    [Test]
    public void RegistrationTimeoutUsesElapsedTime()
    {
        Assert.IsFalse(LobbyRules.RegistrationExpired(100f, 144.9f, 45f));
        Assert.IsTrue(LobbyRules.RegistrationExpired(100f, 145f, 45f));
        Assert.IsFalse(LobbyRules.RegistrationExpired(100f, 99f, 45f));
    }

    [Test]
    public void PerspectiveAllowanceAccountsForCloserDronesAndOffCenterStage()
    {
        float centered = LobbyPresentationRules.PerspectiveDepthAllowance(-1f, 1f, .5f, .5f, .6f, .6f);
        float offset = LobbyPresentationRules.PerspectiveDepthAllowance(-1f, 1f, .75f, .5f, .45f, .6f);
        Assert.GreaterOrEqual(centered, 1.2f);
        Assert.Greater(offset, centered);
        Assert.AreEqual(0f, LobbyPresentationRules.PerspectiveCenterOffset(5f,-1f,1f,.5f,.6f,.5f), .001f);
        Assert.Greater(LobbyPresentationRules.PerspectiveCenterOffset(5f,-1f,1f,.75f,.45f,.5f),0f);
        Assert.AreEqual(0f, LobbyShowcaseRules.FormationDepth(0, 1, true));
        Assert.Less(LobbyShowcaseRules.FormationDepth(1, 4, true), LobbyShowcaseRules.FormationDepth(0, 4, false));
        Assert.Greater(LobbyShowcaseRules.FormationDepth(3, 4, false), LobbyShowcaseRules.FormationDepth(2, 4, false));
    }

    [Test]
    public void HostReturnIntentAllowsRecoveryBeforeReadyFlagSettles()
    {
        int playing = LobbyRules.AfterVote(LobbyRules.EnterDedicated(0));
        Assert.IsTrue(LobbyRules.IsMenuParty(true, true, playing, false, true));
        Assert.IsFalse(LobbyRules.IsMenuParty(true, false, playing, false, true));
        Assert.IsFalse(LobbyRules.IsMenuParty(false, true, playing, false, true));
    }

    [TestCase(true, false, 65f, true)]
    [TestCase(true, false, 64f, false)]
    [TestCase(true, true, 65f, false)]
    [TestCase(false, false, 65f, false)]
    public void LobbyEntryDeadlineOnlyAppliesToWaitingUninitializedParty(bool waiting, bool owns, float elapsed, bool expected)
        => Assert.AreEqual(expected, LobbyRules.LobbyEntryExpired(waiting, owns, 10f, 10f + elapsed, 65f));

    [TestCase(true,true,false,true)]
    [TestCase(true,true,true,true)]
    [TestCase(true,false,false,false)]
    [TestCase(true,false,true,true)]
    [TestCase(false,true,true,false)]
    public void HostLocalActorDoesNotRequireRemoteCommit(bool real, bool localHost, bool committed, bool expected)
        => Assert.AreEqual(expected, LobbyRules.IsParticipant(real, localHost, committed));

    [Test]
    public void MainMenuAndConnectedPartyAreDistinctDespiteSharedScene()
    {
        int waiting=LobbyRules.EnterDedicated(LobbyRules.FriendsLobby);
        int playing=LobbyRules.AfterVote(waiting);
        Assert.IsFalse(LobbyRules.IsMenuParty(true,false,waiting,false));
        Assert.IsFalse(LobbyRules.IsMenuParty(true,true,LobbyRules.FriendsLobby,false));
        Assert.IsFalse(LobbyRules.IsMenuParty(true,true,playing,false));
        Assert.IsTrue(LobbyRules.IsMenuParty(true,true,waiting,false));
        Assert.IsTrue(LobbyRules.IsMenuParty(true,true,playing,true));
        Assert.IsFalse(LobbyRules.IsMenuParty(false,true,waiting,true));
    }

    [TestCase(true,true,false,true)]
    [TestCase(true,true,true,false)]
    [TestCase(true,false,false,false)]
    [TestCase(false,true,false,false)]
    public void OnlyInitialOnlineMenuCanAdoptLoadedScene(bool menu,bool online,bool owns,bool expected)
        => Assert.AreEqual(expected,LobbyRules.MayAdoptMenuScene(menu,online,owns));
}
