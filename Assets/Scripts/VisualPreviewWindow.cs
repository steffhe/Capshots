#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Fixed-camera art review in offline Play Mode. The preview owns its props and physics scene.
public class VisualPreviewWindow : EditorWindow
{
    private enum Action { Stance, Slide, Morph, Capshot, Reload, Snatch, Shove, Miss, Cook, Throw, Fists, ThumbsUp }
    private Action action;
    private int hat, face, form, seed = 71, distanceIndex = 1;
    private static readonly int[] Distances = { 3, 10, 18, 25 };
    private static readonly string[] DistanceLabels = { "3 m", "10 m", "18 m", "25 m" };
    private static readonly string[] RangeDistanceLabels = { "3 m", "10 m", "18 m" };
    private bool loop;
    private Camera view;
    private RenderTexture texture;
    private Scene studio;
    private GameObject root, actor, gun;
    private Transform body, head;
    private GunSatellites satellites;
    private DroneHands hands;
    private Player template;
    private Gun[] forms;
    private DeadPlayer ragdoll;
    private CapshotBurst burst;
    private float started, physicsTime;
    private bool triggered;
    private string map;
    private static int nextScene;

    [MenuItem("Capshots/Visual Preview")]
    private static void Open() => GetWindow<VisualPreviewWindow>("Visual Preview");

    private bool Available => Application.isPlaying && NetworkSession.IsPractice(NetworkSession.Runner) &&
        Manager.Instance != null && (Manager.Instance.InRange || Manager.Instance.gameObject.scene.name == "Test Site 07");

    private void OnGUI()
    {
        if (!Available)
        {
            EditorGUILayout.HelpBox("Enter Play Mode and open the Shooting Range or offline Test Site 07.", MessageType.Info);
            return;
        }
        EditorGUI.BeginChangeCheck();
        action = (Action)EditorGUILayout.EnumPopup("Action", action);
        distanceIndex = GUILayout.Toolbar(Manager.Instance.InRange ? Mathf.Min(distanceIndex, 2) : distanceIndex,
            Manager.Instance.InRange ? RangeDistanceLabels : DistanceLabels);
        hat = EditorGUILayout.IntSlider(Hats.Name(hat), hat, 0, Hats.Count - 1);
        face = EditorGUILayout.IntSlider(Faces.Name(face), face, 0, Faces.Count - 1);
        form = EditorGUILayout.Popup("Gun form", form, new[] { "Shotgun", "Machine gun", "Pistol", "Sniper" });
        seed = EditorGUILayout.IntField("Shot seed", seed);
        bool changed = EditorGUI.EndChangeCheck();
        loop = EditorGUILayout.Toggle("Loop", loop);
        if (GUILayout.Button("Replay from start") || changed) Restart();
        if (texture != null)
            GUI.DrawTexture(GUILayoutUtility.GetAspectRect(16f / 9f), texture, ScaleMode.ScaleToFit);
    }

    private void Restart()
    {
        Stop();
        map = Manager.Instance.gameObject.scene.name;
        bool range = Manager.Instance.InRange;
        int metres = Distances[distanceIndex];
        // Look down the lane or across the street at the test cottages.
        Vector3 eye = range ? new Vector3(-2f, 1.7f, -3f) : new Vector3(44f, 1.7f, 34f);
        Vector3 forward = range ? Vector3.forward : Vector3.back;
        // Keep the background and subject fixed when comparing the cottages at different distances.
        if (!range) eye.z = 26f + metres;
        studio = SceneManager.CreateScene("Visual Preview " + ++nextScene, new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        root = new GameObject("Visual Preview");
        SceneManager.MoveGameObjectToScene(root, studio);
        view = new GameObject("Preview Camera").AddComponent<Camera>();
        view.transform.SetParent(root.transform, false);
        view.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(forward));
        view.cullingMask &= ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Gun) | (1 << Layers.LocalGun));
        view.fieldOfView = 55f;
        texture = new RenderTexture(960, 540, 24);
        view.targetTexture = texture;
        GameObject floor = new GameObject("Preview collision floor");
        floor.transform.SetParent(root.transform, false);
        floor.transform.position = eye + forward * metres + Vector3.down * (eye.y + 0.5f);
        floor.AddComponent<BoxCollider>().size = new Vector3(30f, 1f, 30f);
        GameObject prefab = Resources.Load<GameObject>("Player");
        template = prefab.GetComponent<Player>();
        forms = prefab.GetComponent<Weapon>().loadout;
        actor = new GameObject("Preview Drone");
        actor.transform.SetParent(root.transform, false);
        actor.transform.SetPositionAndRotation(eye + forward * metres + Vector3.down * 0.7f,
            Quaternion.LookRotation(Quaternion.Euler(0f, 25f, 0f) * -forward));
        body = Shell(PrimitiveType.Capsule, actor.transform, template.standingCollider.transform);
        head = Shell(PrimitiveType.Sphere, body, template.standingColliderHead.transform);
        DroneBody.Dress(body, head, PlayerCap.LogoColor, false, false, face);
        PlayerCap.Attach(head, PlayerCap.LogoColor, false, hat);
        Equip(action == Action.Morph ? (form + forms.Length - 1) % forms.Length : form);
        started = Time.time;
        triggered = false;
        physicsTime = 0f;
    }

    private static Transform Shell(PrimitiveType type, Transform parent, Transform reference)
    {
        GameObject shell = GameObject.CreatePrimitive(type);
        DestroyImmediate(shell.GetComponent<Collider>());
        shell.transform.SetParent(parent, false);
        shell.transform.SetLocalPositionAndRotation(reference.localPosition, reference.localRotation);
        shell.transform.localScale = reference.localScale;
        return shell.transform;
    }

    private void Equip(int index)
    {
        GameObject old = gun;
        gun = Instantiate(forms[index].prefab, actor.transform, false);
        gun.transform.localPosition = new Vector3(-0.03f, 0.2f, 0.35f);
        GunModel.Build(gun, forms[index]);
        foreach (Transform part in gun.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = 0;
        if (hands != null) Destroy(hands.gameObject);
        if (satellites != null) Destroy(satellites.gameObject);
        hands = DroneHands.AttachToDisplay(actor.transform, gun, PlayerCap.LogoColor);
        satellites = GunSatellites.AttachToDisplay(actor.transform, gun, forms[index], PlayerCap.LogoColor);
        satellites.demoShots = false;
        foreach (Collider c in gun.GetComponentsInChildren<Collider>()) c.enabled = false;
        foreach (Sway s in gun.GetComponentsInChildren<Sway>()) s.enabled = false;
        foreach (LineRenderer line in gun.GetComponentsInChildren<LineRenderer>()) line.enabled = false;
        if (old != null)
        {
            GunMorph.Begin(gun, old, 0.5f);
            old.SetActive(false);
            Destroy(old);
        }
    }

    private void Update()
    {
        if (root == null) { if (texture != null) Stop(); return; }
        if (!Available || Manager.Instance.gameObject.scene.name != map) { Stop(); return; }
        float t = Time.time - started;
        if (loop && t >= 2.6f) { Restart(); return; }
        if (action == Action.Slide)
        {
            float blend = Mathf.SmoothStep(0f, 1f, t / 0.10f) * (1f - Mathf.SmoothStep(0f, 1f, (t - 0.75f) / 0.18f));
            Transform standing = template.standingCollider.transform, upper = template.standingColliderHead.transform;
            Player.ApplyShellPose(body, head, standing.localRotation, standing.localPosition, standing.localScale,
                upper.localPosition, upper.localScale, template.crouchingCollider.transform,
                template.crouchingColliderHead.transform.localPosition, blend, blend);
            Vector3 pos = actor.transform.position;
            pos.x = view.transform.position.x - 1.5f + 3f * Mathf.SmoothStep(0f, 1f, t / 0.75f);
            actor.transform.position = pos;
        }
        PlayHands(t);
        if (!triggered && t >= 0.35f)
        {
            triggered = true;
            if (action == Action.Morph) Equip(form);
            if (action == Action.Capshot)
            {
                var saved = Random.state;
                try
                {
                    Random.InitState(seed);
                    GameObject dead = Instantiate(Resources.Load<GameObject>("Dead Player"), actor.transform.position, actor.transform.rotation);
                    SceneManager.MoveGameObjectToScene(dead, studio);
                    ragdoll = dead.GetComponent<DeadPlayer>();
                    ragdoll.Dress(PlayerCap.LogoColor, false);
                    ragdoll.Launch(Vector3.zero, view.transform.forward, Vector3.up * 0.75f, 4f, true, PlayerCap.LogoColor, hat, seed, root.transform);
                    ragdoll.ShowInReplay();
                    burst = root.GetComponentInChildren<CapshotBurst>();
                    if (burst != null) burst.enabled = false;
                    actor.SetActive(false);
                }
                finally { Random.state = saved; }
            }
        }
        if (ragdoll != null)
            while (physicsTime + 0.02f <= Mathf.Min(t - 0.35f, 2.2f))
            {
                ragdoll.StepReplayPhysics(physicsTime);
                if (burst != null) burst.Step(0.02f);
                studio.GetPhysicsScene().Simulate(0.02f);
                physicsTime += 0.02f;
            }
        Repaint();
    }

    // The hands' actions, through the same clock a kill replay drives them with
    private void PlayHands(float t)
    {
        if (action < Action.Reload || hands == null) return;
        if (hands.ReplayClock == null) hands.ReplayClock = new ReplayGunClock();
        if (satellites != null) satellites.ReplayClock = hands.ReplayClock;
        ReplayGunClock clock = hands.ReplayClock;
        clock.Time = t;
        // The shot seed steps through the variations and the gestures
        clock.FirstTick = seed * 100f;
        hands.Gesture = (HandVariants.Gesture)((seed & 0x7fffffff) % HandVariants.Gestures);
        hands.GestureSeed = seed;
        hands.GestureHead = head;
        clock.Delta = Time.deltaTime;
        float acted = t - 0.35f;
        float Through(float seconds) => acted >= 0f && acted < seconds ? acted / seconds : -1f;
        clock.Reload = action == Action.Reload ? Through(clock.CellSwapTime) : -1f;
        clock.Cook = action == Action.Cook ? Through(2f) : -1f;
        clock.Throw = action == Action.Throw ? Through(PlasmaGrenadeRules.ThrowTime) : -1f;
        hands.ReplayUnarmed = action == Action.Fists;
        hands.CelebrateProgress = action == Action.ThumbsUp ? Through(HandMoves.CelebrateTime) : -1f;
        if (triggered || acted < 0f || action < Action.Snatch || action > Action.Miss) return;
        hands.Grab(action == Action.Snatch ? DroneHands.GrabKind.Snatch : action == Action.Shove ? DroneHands.GrabKind.Shove : DroneHands.GrabKind.Miss,
            true, hat, PlayerCap.LogoColor, seed * 100);
    }

    private void Stop()
    {
        if (view != null) { view.enabled = false; view.targetTexture = null; }
        if (texture != null) { texture.Release(); DestroyImmediate(texture); }
        if (Application.isPlaying && studio.IsValid() && studio.isLoaded)
        {
            foreach (GameObject obj in studio.GetRootGameObjects()) obj.SetActive(false);
            SceneManager.UnloadSceneAsync(studio);
        }
        studio = default;
        root = gun = null;
        ragdoll = null;
        burst = null;
        hands = null;
        satellites = null;
    }

    private void OnDisable() => Stop();
}
#endif
