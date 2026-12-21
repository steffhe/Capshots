using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// A dead player's body, tumbling around under physics for a few seconds.
// Purely cosmetic: every client spawns its own copy (see Manager.SpawnRagdoll_R) and simulates it
// locally, so nothing is synced over the network and the body never gets pulled back to where the
// player died. On death the head comes off and flies separately, harder on a headshot, which also
// knocks the cap off the head; the broken neck, on the body and on the head, sparks as it shorts out
// (NeckSparks). Outbreak's infected leave the same body in their own shape and armour
// (DressAsInfected, from InfectedDrone.ShowDeath). Outbreak's quest finale plays Patient Zero's body
// in slow motion (PlaySlowMotion).
public class DeadPlayer : MonoBehaviour
{
    // For Launch: a head with no hat (in Cap Grab the cap has dropped as a pickup instead)
    public const int NoHat = -1;

    public float lifetime = 5f;
    // How long the body takes to shrink away at the end of its lifetime
    public float shrinkTime = 0.4f;

    private Rigidbody body;
    private Transform head, cap;
    // The hat on the head (also when it stays on), for LoseCap
    private Transform headHat;
    private Rigidbody capBody;
    private TrailRenderer capTrail;
    // Only ordinary live ragdolls are reused. Local camera targets, snatched hats, replay
    // bodies and infected with per-death armour/pose keep their existing independent lifetime.
    private static readonly List<DeadPlayer> idle = new List<DeadPlayer>();
    private static readonly List<DeadPlayer> replayIdle = new List<DeadPlayer>();
    private bool replayPooled;
    private Scene replayHome;
    private static int replayPoolHits, replayPoolMisses;
    internal static int ReplayPoolHits => replayPoolHits;
    internal static int ReplayPoolMisses => replayPoolMisses;
    private static GameObject prefab;
    private bool reusable, prepared;
    private int pooledHat;
    private bool pooledHeadshot;
    private Transform headParent;
    private Vector3 attachedHeadPosition, attachedHeadScale, attachedCapPosition, attachedCapScale;
    private Quaternion attachedHeadRotation, attachedCapRotation;
    private float initialLifetime;
    private Rigidbody headBody;
    private readonly List<(Collider[] First, Collider[] Second)> liveIgnored = new();

    internal static DeadPlayer Acquire(Vector3 position, Quaternion rotation, Color accent, bool teamMode,
        int hat, bool headshot, bool allowPool, int skin = 0)
    {
        DeadPlayer dead = null;
        if (allowPool)
        {
            for (int i = idle.Count - 1; i >= 0; i--)
            {
                DeadPlayer candidate = idle[i];
                if (candidate == null) { idle.RemoveAt(i); continue; }
                if (candidate.pooledHat != hat || candidate.pooledHeadshot != headshot) continue;
                dead = candidate;
                idle.RemoveAt(i);
                break;
            }
        }
        if (dead == null)
        {
            if (prefab == null) prefab = Resources.Load<GameObject>("Dead Player");
            if (prefab == null) return null;
            dead = Instantiate(prefab, position, rotation).GetComponent<DeadPlayer>();
            if (dead == null) return null;
            dead.reusable = allowPool;
            dead.pooledHat = hat;
            dead.pooledHeadshot = headshot;
            if (allowPool) dead.Prepare(accent, teamMode);
            else dead.Dress(accent, teamMode, skin);
        }
        dead.transform.SetPositionAndRotation(position, rotation);
        dead.gameObject.SetActive(true);
        if (dead.prepared)
        {
            dead.Dress(accent, teamMode, skin);
            if (dead.headHat != null) dead.headHat.GetComponent<PlayerCap>().SetColor(accent);
        }
        return dead;
    }

    // Replay bodies never enter the live pool. Store inactive assembled bodies in the map
    // scene; move them to an isolated physics scene before detaching the head/cap.
    internal static DeadPlayer AcquireReplay(Scene home, Scene simulation, Vector3 position, Quaternion rotation,
        Color accent, bool teamMode, int hat, bool headshot, int skin = 0)
    {
        DeadPlayer dead = null;
        for (int i = replayIdle.Count-1; i >= 0; i--)
        {
            DeadPlayer candidate = replayIdle[i];
            if (candidate == null) { replayIdle.RemoveAt(i); continue; }
            if (candidate.gameObject.scene != home || candidate.pooledHat != hat || candidate.pooledHeadshot != headshot) continue;
            dead = candidate; replayIdle.RemoveAt(i); break;
        }
        if (dead == null)
        {
            replayPoolMisses++;
            dead = CreateReplayBody(home,hat,headshot);
            if (dead == null) return null;
        }
        else replayPoolHits++;
        SceneManager.MoveGameObjectToScene(dead.gameObject,simulation);
        dead.transform.SetPositionAndRotation(position,rotation);
        dead.gameObject.SetActive(true);
        dead.Dress(accent,teamMode,skin);
        if (dead.headHat != null) dead.headHat.GetComponent<PlayerCap>().SetColor(accent);
        return dead;
    }

    private static DeadPlayer CreateReplayBody(Scene home,int hat,bool headshot)
    {
        if (prefab == null) prefab = Resources.Load<GameObject>("Dead Player");
        if (prefab == null) return null;
        DeadPlayer dead = Instantiate(prefab).GetComponent<DeadPlayer>();
        if (dead == null) return null;
        dead.pooledHat = hat;
        dead.pooledHeadshot = headshot;
        dead.replayHome = home;
        dead.Prepare(Color.white,false);
        dead.replayPooled = dead.prepared;
        dead.gameObject.SetActive(false);
        if (home.IsValid() && home.isLoaded) SceneManager.MoveGameObjectToScene(dead.gameObject,home);
        return dead;
    }

    internal static System.Collections.IEnumerator PrewarmReplay()
    {
        Scene home = SceneManager.GetActiveScene();
        int target = Application.isMobilePlatform || Application.platform == RuntimePlatform.WebGLPlayer ? 2 : 4;
        for (int i = 0; i < target; i++)
        {
            int hat = i < 2 ? NoHat : Hats.Cap;
            bool headshot = (i & 1) != 0;
            if (replayIdle.Exists(d => d != null && d.gameObject.scene == home && d.pooledHat == hat && d.pooledHeadshot == headshot)) continue;
            DeadPlayer dead = CreateReplayBody(home,hat,headshot);
            if (dead == null) yield break;
            if (!dead.replayPooled) { Destroy(dead.gameObject); continue; }
            replayIdle.Add(dead);
            yield return null;
        }
    }

    internal void ReleaseReplay()
    {
        if (!replayPooled || !prepared || !replayHome.IsValid() || !replayHome.isLoaded)
        { gameObject.SetActive(false); Destroy(gameObject); return; }
        ResetForPool();
        PutOnRagdollLayer();
        SceneManager.MoveGameObjectToScene(gameObject,replayHome);
        replayIdle.RemoveAll(d => d == null);
        int limit = Application.isMobilePlatform || Application.platform == RuntimePlatform.WebGLPlayer ? 4 : 8;
        if (replayIdle.Count < limit) replayIdle.Add(this);
        else Destroy(gameObject);
    }

    private void Prepare(Color accent, bool teamMode)
    {
        initialLifetime = lifetime;
        bodyScale = transform.localScale;
        SphereCollider collider = GetComponentInChildren<SphereCollider>(true);
        if (collider == null) { reusable = false; Dress(accent, teamMode); return; }
        head = collider.transform;
        headParent = head.parent;
        attachedHeadPosition = head.localPosition;
        attachedHeadRotation = head.localRotation;
        attachedHeadScale = head.localScale;
        Dress(accent, teamMode);
        PlayerCap hat = pooledHat == NoHat ? null : PlayerCap.Attach(head, accent, true, pooledHat);
        headHat = hat != null ? hat.transform : null;
        if (headHat != null)
        {
            attachedCapPosition = headHat.localPosition;
            attachedCapRotation = headHat.localRotation;
            attachedCapScale = headHat.localScale;
        }
        headBody = head.GetComponent<Rigidbody>();
        if (headBody == null) headBody = head.gameObject.AddComponent<Rigidbody>();
        StopBody(headBody);
        if (pooledHeadshot && headHat != null)
        {
            capBody = headHat.GetComponent<Rigidbody>();
            if (capBody == null) capBody = headHat.gameObject.AddComponent<Rigidbody>();
            StopBody(capBody);
        }
        body = GetComponent<Rigidbody>();
        StopBody(body);
        PutOnRagdollLayer();
        prepared = true;
    }

    internal static System.Collections.IEnumerator Prewarm()
    {
        idle.RemoveAll(d => d == null);
        if (prefab == null) prefab = Resources.Load<GameObject>("Dead Player");
        if (prefab == null) yield break;
        int target = Application.isMobilePlatform ? 2 : 4;
        for (int i = 0; i < target; i++)
        {
            int hat = i < 2 ? Hats.Cap : GameSettings.Hat;
            bool headshot = (i & 1) != 0;
            if (idle.Exists(d => d != null && d.pooledHat == hat && d.pooledHeadshot == headshot)) continue;
            DeadPlayer dead = Instantiate(prefab).GetComponent<DeadPlayer>();
            if (dead == null) yield break;
            dead.reusable = true;
            dead.pooledHat = hat;
            dead.pooledHeadshot = headshot;
            dead.Prepare(Color.white, false);
            if (!dead.prepared) { Destroy(dead.gameObject); continue; }
            dead.gameObject.SetActive(false);
            idle.Add(dead);
            yield return null;
        }
    }

    private static void StopBody(Rigidbody part)
    {
        if (part == null) return;
        if (!part.isKinematic)
        {
            part.linearVelocity = Vector3.zero;
            part.angularVelocity = Vector3.zero;
        }
        part.collisionDetectionMode = CollisionDetectionMode.Discrete;
        part.isKinematic = true;
        part.useGravity = false;
    }

    private void ResetForPool()
    {
        StopAllCoroutines();
        foreach (var pair in replayIgnored) SetIgnored(pair.First,pair.Second,false);
        replayIgnored.Clear();
        foreach (var pair in liveIgnored) SetIgnored(pair.First, pair.Second, false);
        liveIgnored.Clear();
        if (cap != null && head != null)
            SetIgnored(cap.GetComponentsInChildren<Collider>(), head.GetComponentsInChildren<Collider>(), false);
        // Detached pieces are independent scene roots while live. Stop physics and effects
        // before reparenting; no stale transform, force or collision-ignore survives a reuse.
        foreach (NeckSparks emitter in GetComponentsInChildren<NeckSparks>(true)) emitter.StopAndRemove();
        if (head != null)
            foreach (NeckSparks emitter in head.GetComponentsInChildren<NeckSparks>(true)) emitter.StopAndRemove();
        StopBody(body);
        StopBody(headBody);
        StopBody(capBody);
        if (capTrail != null) { capTrail.emitting = false; capTrail.Clear(); }
        gameObject.SetActive(false);
        if (cap != null)
        {
            cap.gameObject.SetActive(false);
            cap.SetParent(head, false);
            cap.localPosition = attachedCapPosition;
            cap.localRotation = attachedCapRotation;
            cap.localScale = attachedCapScale;
            cap.gameObject.SetActive(true);
        }
        if (head != null)
        {
            head.gameObject.SetActive(false);
            head.SetParent(headParent, false);
            head.localPosition = attachedHeadPosition;
            head.localRotation = attachedHeadRotation;
            head.localScale = attachedHeadScale;
            head.gameObject.SetActive(true);
        }
        transform.localScale = bodyScale;
        cap = null;
        age = slowMotionLeft = 0f;
        slowSpeed = 1f;
        lifetime = initialLifetime;
        manualPhysics = false;
    }

    private void ReturnToPool()
    {
        ResetForPool();
        int limit = Application.isMobilePlatform ? 4 : 10;
        idle.RemoveAll(d => d == null);
        if (idle.Count < limit) idle.Add(this);
        else Destroy(gameObject);
    }
    private Vector3 bodyScale, headScale, capScale;
    private float age;
    private bool manualPhysics;
    // PlaySlowMotion: how much longer, and the speed everything moves at meanwhile
    private float slowMotionLeft;
    private float slowSpeed = 1f;
    private const float CollisionGrace = 0.25f;
    private readonly System.Collections.Generic.List<(Collider[] First, Collider[] Second)> replayIgnored = new();

    internal void StepReplayPhysics(float elapsed)
    {
        UpdateCapDamping();
        if (elapsed < CollisionGrace) return;
        foreach (var pair in replayIgnored) SetIgnored(pair.First, pair.Second, false);
        replayIgnored.Clear();
    }

    // What the death camera watches: the cap if a headshot knocked it off, else the head
    public Transform FocusPoint => cap != null ? cap : head != null ? head : transform;

    // Makes the body and head look like the player's drone, switched off (eyes shut, lights out).
    // Call before Launch, which takes the head off.
    public DroneBody Dress(Color accent, bool teamMode, int skin = 0)
    {
        SphereCollider headCollider = GetComponentInChildren<SphereCollider>();
        CapsuleCollider bodyCollider = GetComponentInChildren<CapsuleCollider>();
        MeshFilter bodyMesh = bodyCollider != null ? bodyCollider.GetComponent<MeshFilter>() : null;
        if (bodyMesh == null)
        {
            // The body mesh is whichever one isn't the head
            foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>())
                if (headCollider == null || filter.transform != headCollider.transform) { bodyMesh = filter; break; }
        }
        if (bodyMesh == null) return null;
        return DroneBody.Dress(bodyMesh.transform, headCollider != null ? headCollider.transform : null, accent, teamMode, true, -1, skin);
    }

    // Outbreak's infected, instead of Dress (before Launch): the body and head (and their colliders)
    // take the infected's own shell and head size and pose, dressed as a switched-off corrupted drone,
    // and wear still copies of its other parts: bodyParts (armour, plates, wounds, cables) on the body,
    // headParts (visor damage, head armour) on the head.
    public void DressAsInfected(Transform shell, Transform headVisual, IEnumerable<Transform> bodyParts,
        IEnumerable<Transform> headParts, Color accent)
    {
        SphereCollider headCollider = GetComponentInChildren<SphereCollider>();
        CapsuleCollider bodyCollider = GetComponentInChildren<CapsuleCollider>();
        if (bodyCollider != null && shell != null) MatchPose(bodyCollider.transform, shell);
        if (headCollider != null && headVisual != null) MatchPose(headCollider.transform, headVisual);
        DroneBody drone = Dress(accent, true);
        if (drone != null) drone.SetColor(accent, true, true);
        if (bodyParts != null)
            foreach (Transform part in bodyParts) CopyVisuals(part, transform);
        if (headParts != null && headCollider != null)
            foreach (Transform part in headParts) CopyVisuals(part, headCollider.transform);
    }

    private static void MatchPose(Transform target, Transform source)
    {
        target.SetPositionAndRotation(source.position, source.rotation);
        Vector3 parentScale = target.parent != null ? target.parent.lossyScale : Vector3.one;
        Vector3 scale = source.lossyScale;
        target.localScale = new Vector3(scale.x / parentScale.x, scale.y / parentScale.y, scale.z / parentScale.z);
    }

    // Still copies (mesh and look only, no scripts or colliders) of the visible meshes under source,
    // in the same place, parented to parent
    private static void CopyVisuals(Transform source, Transform parent)
    {
        if (source == null) return;
        MaterialPropertyBlock block = null;
        foreach (MeshRenderer renderer in source.GetComponentsInChildren<MeshRenderer>())
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (!renderer.enabled || filter == null || filter.sharedMesh == null) continue;
            var copy = new GameObject(renderer.name, typeof(MeshFilter), typeof(MeshRenderer));
            Transform t = copy.transform;
            t.SetPositionAndRotation(renderer.transform.position, renderer.transform.rotation);
            t.localScale = renderer.transform.lossyScale;
            t.SetParent(parent, true);
            copy.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            MeshRenderer look = copy.GetComponent<MeshRenderer>();
            look.sharedMaterials = renderer.sharedMaterials;
            look.shadowCastingMode = renderer.shadowCastingMode;
            look.receiveShadows = renderer.receiveShadows;
            bool glow = renderer.sharedMaterial == DroneBody.GlowMaterial;
            if (!renderer.HasPropertyBlock() && !glow) continue;
            if (block == null) block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            if (glow)
            {
                // Lights out: the corruption only smoulders on the dead body
                Color lit = block.HasColor(BaseColorId) ? block.GetColor(BaseColorId)
                    : renderer.sharedMaterial.HasProperty(BaseColorId) ? renderer.sharedMaterial.GetColor(BaseColorId) : Color.white;
                block.SetColor(BaseColorId, Color.Lerp(lit, Color.black, 0.6f));
                block.SetColor(ColorId, Color.Lerp(lit, Color.black, 0.6f));
                block.SetColor(EmissionColorId, lit * DeadGlow);
            }
            look.SetPropertyBlock(block);
        }
    }

    // How brightly a dead infected's corruption still glows, of its full colour
    private const float DeadGlow = 0.25f;
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    // Sets the ragdoll going.
    // velocity: the player's movement at death. hitDirection: the killing bullet's direction.
    // hitOffset: where the bullet hit, relative to the player's position. knockback: how hard (m/s) the hit throws the body.
    // capColor: the colour of the hat on the head (see PlayerCap.ColorFor). hat: which hat (see Hats),
    // or NoHat.
    public void Launch(Vector3 velocity, Vector3 hitDirection, Vector3 hitOffset, float knockback, bool headshot, Color capColor, int hat = Hats.Cap, int launchSeed = 0, Transform replayEffects = null)
    {
        manualPhysics = replayEffects != null;
        age = 0f;
        body = GetComponent<Rigidbody>();
        body.isKinematic = false;
        body.useGravity = true;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        Vector3 push = hitDirection.sqrMagnitude > 0.001f ? hitDirection.normalized : -transform.forward;

        var random = new System.Random(launchSeed);
        DetachHead(velocity, push, knockback, headshot, capColor, hat, replayEffects, random);
        // The head is no longer part of the body: work out the body's own balance point before pushing it
        body.ResetCenterOfMass();
        body.ResetInertiaTensor();

        // Body: keeps the player's momentum plus a small lift so it doesn't just slide along the floor
        body.linearVelocity = velocity + Vector3.up * 0.5f;
        body.angularVelocity = InsideUnitSphere(random) * 1.5f;

        // The bullet's push, applied where it hit: a chest shot from the front tips the body over backwards,
        // a shot from above slams it down, one to the side spins it round. A headshot already took the
        // head off, so the body only gets part of that push.
        Vector3 hitPoint = transform.position + hitOffset;
        float bodyShare = headshot ? 0.5f : 1f;
        body.AddForceAtPosition(push * knockback * bodyShare * body.mass, hitPoint, ForceMode.Impulse);

        PutOnRagdollLayer();
        if (manualPhysics)
        {
            foreach (Rigidbody part in new[] { body, head != null ? head.GetComponent<Rigidbody>() : null, capBody })
                if (part != null) part.interpolation = RigidbodyInterpolation.None;
        }
    }

    // Every machine has its own copy of this body, in its own place, so it must never affect anything
    // that is simulated or decided by the host: on the Ragdoll layer it doesn't block players
    // (Player.LetPlayersPassThrough), and shots, ground checks and grenades leave the layer out. It
    // still tumbles against the world and other bodies. (This also stops the dying player's own
    // object, still there for a moment on other clients, from shoving it away.) Renderers also use
    // that layer so the replay camera can exclude the live body, including detached head and cap.
    private void PutOnRagdollLayer()
    {
        foreach (Collider part in AllColliders()) part.gameObject.layer = Layers.Ragdoll;
        foreach (Renderer part in GetComponentsInChildren<Renderer>(true)) part.gameObject.layer = Layers.Ragdoll;
        if (head != null)
            foreach (Renderer part in head.GetComponentsInChildren<Renderer>(true)) part.gameObject.layer = Layers.Ragdoll;
        if (cap != null)
            foreach (Renderer part in cap.GetComponentsInChildren<Renderer>(true)) part.gameObject.layer = Layers.Ragdoll;
    }

    // Every collider of the ragdoll: body, head and (when knocked off) cap
    private Collider[] AllColliders()
    {
        var all = new System.Collections.Generic.List<Collider>(GetComponentsInChildren<Collider>());
        if (head != null) all.AddRange(head.GetComponentsInChildren<Collider>());
        if (cap != null) all.AddRange(cap.GetComponentsInChildren<Collider>());
        return all.ToArray();
    }

    // Keep launch motion independent of confetti, sounds and other random cosmetic effects.
    private static Vector3 InsideUnitSphere(System.Random random)
    {
        Vector3 sample;
        do
        {
            sample = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble()) * 2f - Vector3.one;
        } while (sample.sqrMagnitude > 1f);
        return sample;
    }

    private void DetachHead(Vector3 velocity, Vector3 push, float knockback, bool headshot, Color capColor, int hat, Transform replayEffects, System.Random random)
    {
        SphereCollider headCollider = GetComponentInChildren<SphereCollider>();
        if (headCollider == null) return;

        head = headCollider.transform;
        PlayerCap headCap = prepared
            ? (headHat != null ? headHat.GetComponent<PlayerCap>() : null)
            : hat == NoHat ? null : PlayerCap.Attach(head, capColor, true, hat);
        if (headCap != null) headHat = headCap.transform;

        // Where the head joined the body: the bottom of the head, towards the body
        Vector3 scale = head.lossyScale;
        float headRadius = headCollider.radius * Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z));
        Vector3 neck = headCollider.bounds.center - transform.up * headRadius;

        head.SetParent(null, true);

        // Both broken ends short out: the stump on the body sparks upwards, the head's underside downwards
        NeckSparks.Attach(transform, transform.InverseTransformPoint(neck), Vector3.up, capColor);
        NeckSparks.Attach(head, head.InverseTransformPoint(neck), head.InverseTransformDirection(-transform.up), capColor);

        headBody = head.GetComponent<Rigidbody>();
        if (headBody == null) headBody = head.gameObject.AddComponent<Rigidbody>();
        headBody.isKinematic = false;
        headBody.useGravity = true;
        headBody.mass = 0.25f;
        headBody.angularDamping = 0.3f;
        headBody.interpolation = RigidbodyInterpolation.Interpolate;
        headBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        // A headshot sends the head flying along the bullet's path; otherwise it pops off and rolls away,
        // still nudged a little the way the bullet was going
        float force = knockback * (headshot ? 2f : 0.5f);
        float lift = headshot ? 1.5f : 2f;
        Vector3 headVelocity = velocity + push * force + Vector3.up * lift + InsideUnitSphere(random) * 0.5f;
        headBody.linearVelocity = headVelocity;
        headBody.angularVelocity = InsideUnitSphere(random) * (headshot ? 15f : 8f);

        // A headshot also knocks the cap off: it flies up and on ahead of the head, spinning, and being
        // light it flutters down. Otherwise it stays on the head and rolls away with it.
        // (In Cap Grab the cap pickup flies off instead: see CapPickup.)
        if (headshot)
        {
            if (headCap != null)
            {
                KnockOffCap(headCap.transform, headVelocity, push, knockback, random);
                capTrail = HoverVisuals.CapFlightTrail(headCap.transform, capColor);
            }
            CapshotBurst.Spawn(head.position, push, capColor, replayEffects);
        }

        // Head and body start out touching: ignore each other briefly so they don't shove each other apart
        IgnoreBriefly(head.GetComponentsInChildren<Collider>(), GetComponentsInChildren<Collider>());
        if (cap != null)
        {
            Collider[] capColliders = cap.GetComponentsInChildren<Collider>();
            IgnoreBriefly(capColliders, GetComponentsInChildren<Collider>());
            // The crown hugs the head, so the two start out overlapping: they never collide with each other
            foreach (Collider capCollider in capColliders)
                foreach (Collider headPart in head.GetComponentsInChildren<Collider>())
                    Physics.IgnoreCollision(capCollider, headPart, true);
        }

        headScale = head.localScale;
    }

    private void KnockOffCap(Transform capTransform, Vector3 headVelocity, Vector3 push, float knockback, System.Random random)
    {
        cap = capTransform;
        cap.SetParent(null, true);
        capScale = cap.localScale;

        capBody = cap.GetComponent<Rigidbody>();
        if (capBody == null) capBody = cap.gameObject.AddComponent<Rigidbody>();
        capBody.isKinematic = false;
        capBody.useGravity = true;
        capBody.mass = 0.06f;
        // Little air resistance on the way up, so it shoots high; Update raises it once the cap starts
        // falling, so it floats down instead of dropping like a stone
        capBody.linearDamping = 0.3f;
        capBody.angularDamping = 0.6f;
        capBody.interpolation = RigidbodyInterpolation.Interpolate;
        capBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        // Keep the cosmetic cap clear of the falling shell, even on a downward hit.
        // Collectible caps follow CapFlight instead and never use this rigidbody.
        Vector3 launch = headVelocity * .5f + push * (knockback * .3f) + Vector3.up * 8f + InsideUnitSphere(random) * .6f;
        if (HudFeedback.DecorativeMotion) launch.y = Mathf.Max(launch.y, 8.8f);
        capBody.linearVelocity = launch;
        capBody.maxAngularVelocity = HudFeedback.DecorativeMotion ? 12f : 5f;
        // Spins mostly end over end along the bullet's path, plus some wobble
        capBody.angularVelocity = Vector3.Cross(Vector3.up, push) * 18f + InsideUnitSphere(random) * 8f;
    }

    // Stops two sets of colliders hitting each other for a quarter of a second, while they move apart
    private void IgnoreBriefly(Collider[] a, Collider[] b)
    {
        SetIgnored(a, b, true);
        if (manualPhysics) replayIgnored.Add((a, b));
        else
        {
            liveIgnored.Add((a, b));
            StartCoroutine(Reenable(a, b));
        }
    }

    // A cap snatched from behind: after a moment (as the snatcher's hand closes on it) it shrinks away
    // off the head, now in the snatcher's hand (DroneHands)
    public void LoseCap(float after, float duration)
    {
        if (headHat != null) StartCoroutine(ShrinkCap(headHat, Mathf.Max(0f, after), Mathf.Max(0.01f, duration)));
    }

    private System.Collections.IEnumerator ShrinkCap(Transform hat, float after, float duration)
    {
        yield return new WaitForSeconds(after);
        Vector3 from = hat != null ? hat.localScale : Vector3.zero;
        for (float t = 0f; t < duration && hat != null; t += Time.deltaTime)
        {
            hat.localScale = from * (1f - t / duration);
            yield return null;
        }
        if (hat != null) Destroy(hat.gameObject);
    }

    private System.Collections.IEnumerator Reenable(Collider[] a, Collider[] b)
    {
        yield return new WaitForSeconds(CollisionGrace);
        SetIgnored(a, b, false);
        liveIgnored.Remove((a, b));
    }

    private static void SetIgnored(Collider[] a, Collider[] b, bool ignore)
    {
        foreach (Collider x in a)
            foreach (Collider y in b)
                if (x != null && y != null) Physics.IgnoreCollision(x, y, ignore);
    }

    private void Start()
    {
        bodyScale = transform.localScale;
        // Spawned without Launch (e.g. dragged into a scene): still fall over
        if (body == null) Launch(Vector3.zero, -transform.forward, Vector3.up * 0.3f, 3f, false, PlayerCap.ColorFor(0));
    }

    private void Update()
    {
        if (manualPhysics) return;
        age += Time.deltaTime;
        UpdateCapDamping();

        float left = lifetime - age;
        if (left <= 0f)
        {
            if (reusable && prepared) ReturnToPool();
            else Destroy(gameObject); // OnDestroy removes the head and cap too
            return;
        }

        // Shrink away at the end instead of popping out of existence
        if (left < shrinkTime)
        {
            float scale = left / shrinkTime;
            transform.localScale = bodyScale * scale;
            if (head != null) head.localScale = headScale * scale;
            if (cap != null) cap.localScale = capScale * scale;
        }
    }

    private void UpdateCapDamping()
    {
        // A knocked-off cap that has started falling catches the air and flutters down.
        if (capBody != null && capBody.linearDamping < 2f && capBody.linearVelocity.y < 0f) capBody.linearDamping = 2f;
        if (capTrail != null)
        {
            bool decorative = HudFeedback.DecorativeMotion;
            // A cap can slow at the apex and accelerate again. Do not permanently disable
            // its ribbon there; stop when resting and never emit during a reduced-motion run.
            capTrail.emitting = decorative && capBody != null && capBody.linearVelocity.sqrMagnitude > 0.36f;
            if (!decorative && capTrail.positionCount > 0) capTrail.Clear();
        }
    }

    // Keeps the body from shrinking away for now (called every frame for as long as it should stay)
    public void Hold()
    {
        lifetime = Mathf.Max(lifetime, age + shrinkTime + 1f);
    }

    // Call after Launch: the body, head and cap tumble at speed (a fraction) for seconds, then carry
    // on at full speed. Only this copy slows (velocities and gravity scaled down), so it stays local
    // and never touches Time.timeScale, which the simulation shares.
    public void PlaySlowMotion(float seconds, float speed)
    {
        if (manualPhysics || slowMotionLeft > 0f || speed <= 0f || speed >= 1f) return;
        slowSpeed = speed;
        slowMotionLeft = seconds;
        lifetime += seconds;
        foreach (Rigidbody part in Parts())
        {
            part.linearVelocity *= speed;
            part.angularVelocity *= speed;
            part.useGravity = false;
        }
    }

    private void FixedUpdate()
    {
        if (slowMotionLeft <= 0f) return;
        slowMotionLeft -= Time.fixedDeltaTime;
        bool done = slowMotionLeft <= 0f;
        foreach (Rigidbody part in Parts())
        {
            if (!done)
            {
                part.AddForce(Physics.gravity * (slowSpeed * slowSpeed), ForceMode.Acceleration);
                continue;
            }
            part.useGravity = true;
            part.linearVelocity /= slowSpeed;
            part.angularVelocity /= slowSpeed;
        }
    }

    private System.Collections.Generic.IEnumerable<Rigidbody> Parts()
    {
        if (body != null) yield return body;
        Rigidbody headBody = head != null ? head.GetComponent<Rigidbody>() : null;
        if (headBody != null) yield return headBody;
        if (capBody != null) yield return capBody;
    }

    internal void ShowInReplay()
    {
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>()) renderer.gameObject.layer = 0;
        if (head != null)
            foreach (Renderer renderer in head.GetComponentsInChildren<Renderer>()) renderer.gameObject.layer = 0;
        if (cap != null)
            foreach (Renderer renderer in cap.GetComponentsInChildren<Renderer>()) renderer.gameObject.layer = 0;
    }

    private void OnDestroy()
    {
        if (head != null && !head.IsChildOf(transform)) Destroy(head.gameObject);
        if (cap != null && !cap.IsChildOf(transform)) Destroy(cap.gameObject);
    }
}
