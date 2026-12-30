using UnityEngine;

// The squad's deployment, between the countdown's map overview and the fight (GameState.Deploying,
// Core/DeploymentRules). The host brings everyone in at fresh spawn points and holds them in place
// through the arrival and the 3-2-1 that follows it.
// - Host: a drone whose spawn point has open sky above it comes in DropHeight above the point and
//   descends on its thrusters (Player.Move, predicted by its owner); under a roof it warps in on the
//   spot (Player.Spawned picks the effects on every machine).
// - Everyone, locally: for the arrival's seconds the map camera circles this machine's drone as it
//   comes down or warps in and ends in its eyes (MapCamera.ShowArrival), so the view passes to the
//   first-person camera without a cut as the 3-2-1 starts. With Reduced Motion, or when joining too
//   late for it, the drone's own view fades in instead.
// The shooting range has no deployment: its countdown ends straight in the match.
public partial class Manager
{
    private bool DeploysSquad => !InRange;

    #region Host

    // Metres above its spawn point a deploying drone comes in: the full drop where a column the width
    // of a drone is clear all the way up, none under a roof or overhang (or once the arrival is underway)
    private float ArrivalDrop(Transform spawn)
    {
        if (State != GameState.Deploying || !DeploysSquad || !DeploymentRules.CanDropIn(MatchTime)) return 0f;
        float radius = DeploymentRules.DropRadius;
        Vector3 sky = spawn.position + Vector3.up * DeploymentRules.DropHeight;
        if (Physics.CheckSphere(sky, radius, Player.WorldMask, QueryTriggerInteraction.Ignore)) return 0f;
        // Down to just above the point itself (the floor under it is no obstacle)
        return Physics.SphereCast(sky, radius, Vector3.down, out _, DeploymentRules.DropHeight - radius - 0.1f,
            Player.WorldMask, QueryTriggerInteraction.Ignore) ? 0f : DeploymentRules.DropHeight;
    }

    #endregion

    // The arrival's seconds, before the 3-2-1 (from the networked clock, the same on every machine)
    internal bool ArrivalUnderway => Deploying && MatchTime > CountdownCardSeconds;

    #region Arrival shot (local)

    // When this machine saw the deployment begin, less the seconds the host had already counted
    private float deploymentBegan = -1f;
    private bool arrivalShot;
    private MapCamera arrivalDirector;
    // The shortest arrival worth a camera move
    private const float ArrivalShotMin = 1.5f;

    private void NoteDeploymentBegan()
        => deploymentBegan = Time.unscaledTime - Mathf.Clamp(DeploymentSeconds - currentMatchTime, 0, DeploymentSeconds);

    private float ArrivalLeft => state == GameState.Deploying && deploymentBegan >= 0f
        ? DeploymentRules.ArrivalSeconds - (Time.unscaledTime - deploymentBegan) : 0f;

    private bool ArrivalShotAllowed => !GameSettings.ReducedMotion && mapcam != null && !matchEnded;

    // Whether this machine watches (or is about to watch) its drone arrive from the map camera rather
    // than through the drone's own. From the networked clock: Player.Spawned asks before Render has
    // seen the state change.
    internal bool ArrivalShotDue => arrivalShot || (ArrivalShotAllowed && Deploying &&
        MatchTime - CountdownCardSeconds >= Mathf.CeilToInt(ArrivalShotMin));
    // The cut from black into the arrival is quick, so the stars the squad comes out of are seen
    private const float ArrivalFadeTime = 0.25f;

    // From RevealDeployment, under black, once this machine's drone is in
    private void BeginArrivalShot()
    {
        Player hero = Player.Local;
        float left = ArrivalLeft;
        if (hero == null || !ArrivalShotAllowed || left < ArrivalShotMin) return;
        if (arrivalDirector == null) arrivalDirector = mapcam.GetComponent<MapCamera>();
        if (arrivalDirector == null || !arrivalDirector.ShowArrival(hero.transform, hero.normalCam, left)) return;
        arrivalShot = true;
        // The HUD comes back in as the view reaches the drone's eyes (UpdateIntroHud)
        introHudAlpha = 0f;
        if (hudIntroGroup == null && Hud != null) hudIntroGroup = IntroGroup(Hud);
        if (hudIntroGroup != null) hudIntroGroup.alpha = 0f;
    }

    // Every frame (Update): the shot ends in the drone's eyes, or at once when the drone or the deployment is gone
    private void UpdateArrivalShot()
    {
        if (!arrivalShot) return;
        if (Player.Local != null && state == GameState.Deploying && !matchEnded &&
            arrivalDirector != null && arrivalDirector.ShowingArrival) return;
        arrivalShot = false;
        if (arrivalDirector != null) arrivalDirector.EndArrival();
    }

    #endregion

    // The camera this machine's player sees the world through now: a kill replay, the awards stage or
    // the winner shot while one covers the screen, else the local drone's own, the death camera, or the
    // map camera (waiting to spawn, the intro, the arrival shot). In the menus, the scene's main camera.
    // Local effects use this, not Camera.main: only the map and menu cameras carry the MainCamera tag,
    // so that is null for most of a match.
    internal static Camera ViewCamera
    {
        get
        {
            Manager match = Instance;
            if (match == null) return Camera.main;
            Camera cover = match.replayView != null ? match.replayView.View
                : match.activeAwardsStage != null ? match.activeAwardsStage.View : match.winnerCamera;
            if (Drawing(cover)) return cover;
            Player local = Player.Local;
            if (local != null && Drawing(local.normalCam)) return local.normalCam;
            Camera death = DeathCam.ViewCamera;
            if (Drawing(death)) return death;
            if (match.mapCamera == null && match.mapcam != null) match.mapCamera = match.mapcam.GetComponentInChildren<Camera>(true);
            return Drawing(match.mapCamera) ? match.mapCamera : Camera.main;
        }
    }

    private static bool Drawing(Camera view) => view != null && view.isActiveAndEnabled;
}
