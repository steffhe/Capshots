using System;
using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

// One transition owner for dedicated parties. It survives scene destruction, holds admissions
// closed, verifies metadata before starting Fusion's asynchronous operation, and never lets a
// stale coroutine manipulate a replacement runner. Legacy Quick Play/practice are unchanged.
public partial class NetworkSession
{
    private enum PartyLoadPhase { Idle, Synchronizing, Loading, Restoring, Following }
    private PartyLoadPhase partyPhase;
    private NetworkRunner partyRunner;
    private int partyTicket;
    private float partyDeadline;
    private bool partySceneStarted, partySceneDone;
    private const float MetadataTimeout = 8f;
    private static float SceneTimeout => LobbyRules.ConnectionTimeout(LobbyRules.ConnectionPhase.LoadingScene);

    public static bool IsPartyTransitionPending(NetworkRunner source) =>
        instance != null && source != null && instance.partyRunner == source && instance.partyPhase != PartyLoadPhase.Idle;

    public static void ExpectPartyTransition(NetworkRunner source)
    {
        if (instance == null || source == null || source != Runner || source.IsServer || LeavingOrMigrating ||
            IsPartyTransitionPending(source)) return;
        instance.partyRunner = source;
        instance.partyPhase = PartyLoadPhase.Following;
        instance.partyDeadline = Time.realtimeSinceStartup + SceneTimeout + MetadataTimeout;
        instance.partySceneStarted = instance.partySceneDone = false;
    }

    public static void CancelPartyExpectation(NetworkRunner source)
    {
        if (instance != null && source == instance.partyRunner && instance.partyPhase == PartyLoadPhase.Following &&
            !instance.partySceneStarted) instance.CancelPartyTransition();
    }

    public static bool BeginPartyLoad(NetworkRunner source, int destination, LobbyMatchSetup setup,
        Dictionary<string, SessionProperty> desired, Action onRestored)
    {
        if (instance == null || source == null || source != Runner || !source.IsServer || !source.IsSceneAuthority ||
            !source.IsRunning || source.IsSceneManagerBusy || LeavingOrMigrating || IsPartyTransitionPending(source) ||
            setup == null || desired == null || destination < MenuScene || destination >= SceneManager.sceneCountInBuildSettings ||
            !desired.TryGetValue("lobby", out SessionProperty rawFlags) ||
            (destination == MenuScene && (!LobbyRules.IsDedicated((int)rawFlags) || !LobbyRules.NeedsReadyUp((int)rawFlags)))) return false;
        var previous = MatchProperties(source);
        if (previous == null) return false;
        var original = new Dictionary<string, SessionProperty>();
        foreach (var p in previous) original[p.Key] = p.Value;
        var target = new Dictionary<string, SessionProperty>(desired);
        // The validated host draft is the source of truth, including mode and both win limits.
        // Do not rely on a copied session-property dictionary that can be one update behind.
        setup.Write(target);
        if (target.Count > 10) return false;
        int flags = LobbyRules.WithTransition((int)rawFlags, true);
        target["lobby"] = flags;
        instance.partyRunner = source;
        instance.partyPhase = PartyLoadPhase.Synchronizing;
        instance.partySceneStarted = instance.partySceneDone = false;
        int ticket = ++instance.partyTicket;
        instance.StartCoroutine(instance.LoadParty(source, ticket, destination, setup.Copy(), target, flags, original, onRestored));
        return true;
    }

    private bool OwnsTransition(NetworkRunner source, int ticket) =>
        partyRunner == source && runner == source && partyTicket == ticket && source != null && source.IsRunning && !leaving && !migrating;

    private void CancelPartyTransition()
    {
        partyTicket++;
        partyRunner = null;
        partyPhase = PartyLoadPhase.Idle;
        partySceneStarted = partySceneDone = false;
        partyDeadline = 0;
    }

    private IEnumerator LoadParty(NetworkRunner source, int ticket, int destination, LobbyMatchSetup setup,
        Dictionary<string, SessionProperty> target, int flags, Dictionary<string, SessionProperty> original, Action onRestored)
    {
        // Direct visibility change is intentional here: SetOpen(false) always works.
        SetOpen(source, false);
        UpdateMatchProperties(source, target);
        float until = Time.realtimeSinceStartup + MetadataTimeout;
        while (OwnsTransition(source, ticket) && Time.realtimeSinceStartup < until &&
            (LobbyFlags(source) != flags || !setup.Matches(MatchProperties(source))))
            yield return null;
        if (!OwnsTransition(source, ticket)) yield break;

        if (LobbyFlags(source) != flags || !setup.Matches(MatchProperties(source)))
        {
            // Only roll back before issuing LoadScene. Once Fusion starts a load it may still
            // complete on some peers, so reopening the old scene would create a split party.
            if (onRestored == null) { FailParty("MATCH SETTINGS COULD NOT SYNCHRONIZE"); yield break; }
            partyPhase = PartyLoadPhase.Restoring;
            UpdateMatchProperties(source, original);
            int oldFlags = original.TryGetValue("lobby", out SessionProperty old) ? (int)old : 0;
            var oldSetup = LobbyMatchSetup.Read(original);
            until = Time.realtimeSinceStartup + MetadataTimeout;
            while (OwnsTransition(source, ticket) && Time.realtimeSinceStartup < until &&
                (LobbyFlags(source) != oldFlags || !oldSetup.Matches(MatchProperties(source))))
                yield return null;
            if (!OwnsTransition(source, ticket)) yield break;
            if (LobbyFlags(source) != oldFlags || !oldSetup.Matches(MatchProperties(source)))
            { FailParty("LOBBY RECOVERY FAILED"); yield break; }
            CancelPartyTransition();
            SetOpen(source, true);
            onRestored();
            yield break;
        }

        partyPhase = PartyLoadPhase.Loading;
        NetworkSceneAsyncOp operation;
        try { operation = source.LoadScene(SceneRef.FromIndex(destination), LoadSceneMode.Single); }
        catch (Exception error) { Debug.LogException(error); FailParty("MATCH SCENE COULD NOT LOAD"); yield break; }
        until = Time.realtimeSinceStartup + SceneTimeout;
        while (OwnsTransition(source, ticket) && Time.realtimeSinceStartup < until)
        {
            if (!operation.IsValid || (operation.IsDone && operation.Error != null))
            {
                Debug.LogWarning("Party scene operation failed: " + operation.Error);
                FailParty("MATCH SCENE COULD NOT LOAD");
                yield break;
            }
            // IsDone alone is not sufficient for same-map reloads; require the actual Fusion
            // scene completion callback and the intended active scene.
            if (operation.IsDone && partySceneDone && !source.IsSceneManagerBusy &&
                SceneManager.GetActiveScene().buildIndex == destination) break;
            yield return null;
        }
        if (!OwnsTransition(source, ticket)) yield break;
        if (!operation.IsDone || !partySceneDone || source.IsSceneManagerBusy || SceneManager.GetActiveScene().buildIndex != destination)
        { FailParty("MATCH SCENE LOAD TIMED OUT"); yield break; }

        // Destination lobby may already have normalized its flags. Clear the transition bit
        // without overwriting its other current properties.
        var actual = MatchProperties(source);
        if (actual == null) { FailParty("ROOM CONNECTION LOST"); yield break; }
        var settled = new Dictionary<string, SessionProperty>();
        foreach (var pair in actual) settled[pair.Key] = pair.Value;
        int finalFlags = LobbyRules.WithTransition(flags, false);
        settled["lobby"] = finalFlags;
        UpdateMatchProperties(source, settled);
        until = Time.realtimeSinceStartup + MetadataTimeout;
        while (OwnsTransition(source, ticket) && Time.realtimeSinceStartup < until && LobbyFlags(source) != finalFlags)
            yield return null;
        if (!OwnsTransition(source, ticket)) yield break;
        if (LobbyFlags(source) != finalFlags) { FailParty("ROOM SYNCHRONIZATION FAILED"); yield break; }
        CancelPartyTransition();
        if (Manager.Instance == null || !Manager.Instance.MatchOver) SetOpen(source, true);
        if (LobbyRoom.IsScene && LobbyRoom.Current != null && LobbyRoom.Current.Owns(source))
            LobbyRoom.Current.TransitionSettled();
    }

    private void ObservePartySceneStart(NetworkRunner source)
    {
        if (source == null || !LobbyRules.IsDedicated(LobbyFlags(source))) return;
        if (!source.IsServer) ExpectPartyTransition(source);
        if (partyRunner == source)
        {
            partySceneStarted = true;
            partySceneDone = false;
        }
    }

    private void ObservePartySceneDone(NetworkRunner source)
    {
        if (partyRunner != source || !partySceneStarted) return;
        partySceneDone = true;
        if (partyPhase == PartyLoadPhase.Following) CancelPartyTransition();
    }

    private void TickPartyTransition()
    {
        if (partyPhase == PartyLoadPhase.Following && !leaving && !migrating &&
            Time.realtimeSinceStartup >= partyDeadline)
            FailParty("SQUAD TRANSITION TIMED OUT");
    }

    public static void FailParty(string reason)
    {
        Debug.LogWarning(reason);
        // The same recovery owner retires the divergent peer and preserves the
        // failure message through shutdown. Other peers can still migrate.
        if (instance != null) instance.RecoverMenu(reason);
        else Leave();
    }
}
