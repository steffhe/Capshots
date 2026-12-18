using System.Collections.Generic;
using UnityEngine;

// The floating pieces built into the player's gun, of the same metal as the gun, each with a glowing strip in the
// player's (or team's) colour. For each form they make up part of the gun (GunSatelliteLayout):
// the sniper rifle's barrel, the machine gun's rotary barrel, the shotgun's flared muzzle and pump,
// the pistol's side panels. They move all the time (breathing, turning, spinning), react to every
// shot and to aiming, trail the gun a touch as it moves, re-form into the next form's parts while
// the gun transforms, dim as the energy runs down, and come loose and drift while the energy cell
// is swapped, snapping back as the fresh cell clicks in.
// Everyone sees everyone's, so a player's form can be told from a distance. Added by Player at
// runtime; purely cosmetic, driven by state every machine already has, so no network traffic.
// The main menu's player model gets them too (AttachToDisplay), with a pretend shot now and then
// to show them off.
[DefaultExecutionOrder(100)] // After DroneHands, which tips the gun over for the cell swap
public class GunSatellites : MonoBehaviour
{
    private const int Count = GunSatelliteLayout.Count;
    // Standalone displays receive a snapshot. The menu and local hangar follow live previews.
    internal int DisplayFinish;
    internal bool FollowProfile;
    private int skin;
    private Color plateColor;
    private bool worldGun, simpleMesh;
    private MeshFilter[] plateMeshes;
    // While the player has spawn protection the pieces are see-through like the rest of them
    // (Player skips them and leaves it to this): Resources/ProtectionGhost, at Player.protectionAlpha
    private static Material ghostMaterial;
    private float alpha = 1f;
    // The glowing strip along each piece's outer face, as a share of the piece's size
    private static readonly Vector3 StripScale = new Vector3(0.4f, 0.16f, 0.86f);
    private const float Glow = 2.6f;
    // The share of a cell swap at which the fresh cell clicks in (DroneHands' Inserted)
    private const float CellIn = 0.58f;
    // Seconds the pieces take to re-form into a new form's parts, and the stagger between pieces
    private const float ReformTime = 0.45f, ReformStagger = 0.025f;
    // How tightly the pieces follow the gun's own sway and kick (higher: less trailing). They trail
    // in the space of what holds the gun, which moves and turns with the view, so running and
    // looking around never leave them behind; and never by more than MaxTrail of the body's width.
    private const float TrailRate = 40f;
    private const float MaxTrail = 0.3f;
    // The machine gun's rotary barrel: turns this fast at rest (radians a second), faster with
    // every shot up to MaxSpin, and slows back down after
    private const float RestSpin = 1f, MaxSpin = 36f;

    private Player player;
    private Weapon weapon;
    private Transform[] pieces;
    private Renderer[] plates, strips;

    private GameObject shownGun;
    private GunModel shownModel;
    private Transform design;
    private GunSatelliteLayout.Shape shape;
    private GunSatelliteLayout.Form form;
    private bool placed;
    // The model part the pieces stand in for (the sniper's barrel), hidden while they do
    private Renderer replaced;

    // Re-forming: where each piece started, in the current gun model's space, and when
    private Vector3[] fromPositions, fromSizes;
    private Quaternion[] fromRotations;
    private float reformStart = -10f;
    // What each piece showed last frame, in the gun model's space, and where it is in the world
    // Where each piece is, in the space of what holds the gun (trailing it slightly)
    private Vector3[] shownPositions, shownSizes, heldPositions;
    private Transform heldSpace;
    private Quaternion[] shownRotations;

    private float spin, spinSpeed = RestSpin, spinDrive;
    private float seenShotTime = -1f;
    private float aim;
    private float phase;
    private Color color = Color.white;
    private float shownGlow = -1f;
    private readonly float[] shownStripGlow = new float[Count];
    private MaterialPropertyBlock block;

    // On a display model (the main menu) there's no Player or Weapon: the gun and its form are
    // given, and it fires pretend shots now and then
    private Transform owner;
    private GameObject displayGun;
    private Gun displayForm;
    private float displayShotTime = -1f, nextDemoAt;
    private int demoShotsLeft;
    private GunSatelliteLayout.PreviewBurst manualBurst;
    internal bool ExplicitPreviewActive => weapon == null && manualBurst.IsActive(Time.time);
    private float previewFxUntil = -1f;
    private GunFlash previewFlash;
    private Transform previewMuzzle;
    // Off when something else says when the display gun fires (the menu's background bots, MenuBattle)
    public bool demoShots = true;
    internal ReplayGunClock ReplayClock;
    internal Transform ReplayViewer;
    private float Now => ReplayClock != null ? ReplayClock.Time : Time.time;

    // What drives the pieces: the player's gun in a match, or the display gun
    private GameObject CurrentGunModel => weapon != null ? weapon.GunModel : displayGun;
    private Gun CurrentForm => weapon != null ? weapon.ShownGun : displayForm;
    private bool Dead => player != null && player.IsDead;
    private float LastShotTime => weapon != null ? weapon.LastShotTime : ReplayClock != null ? ReplayClock.LastShot : displayShotTime;
    private bool Aiming => weapon != null ? weapon.isAiming : ReplayClock != null && ReplayClock.Aiming;
    private float ReloadProgress => weapon != null ? weapon.ReloadProgress : ReplayClock != null ? ReplayClock.Reload : -1f;
    private float EnergyFraction => weapon != null ? weapon.EnergyFraction : ReplayClock != null ? ReplayClock.Energy : 1f;

    // For a model that isn't a player in a match: owner is the model, gun the gun model it holds
    public static GunSatellites AttachToDisplay(Transform owner, GameObject gun, Gun form, Color color)
    {
        GameObject holder = new GameObject("Gun Satellites");
        holder.transform.SetParent(owner, false);
        GunSatellites satellites = holder.AddComponent<GunSatellites>();
        satellites.owner = owner;
        satellites.displayGun = gun;
        satellites.displayForm = form;
        satellites.phase = Random.value * 10f;
        satellites.nextDemoAt = Time.time + 2f;
        satellites.Build();
        satellites.SetColor(color);
        return satellites;
    }

    internal Gun DisplayForm => weapon==null?displayForm:null;
    internal LineRenderer DisplayMuzzle
    {
        get
        {
            if(weapon!=null||displayGun==null) return null;
            if(shownGun!=displayGun) FitTo(displayGun);
            return previewMuzzle!=null?previewMuzzle.GetComponent<LineRenderer>():null;
        }
    }

    internal bool TryDisplayBounds(Transform space,out Bounds bounds)
    {
        bounds=default;
        if(weapon!=null||displayGun==null) return false;
        if(shownGun!=displayGun) FitTo(displayGun);
        if(design==null) return false;
        GunSatelliteLayout.DisplayEnvelope(form,shape,Vector3.zero,out Bounds envelope);
        envelope.Expand(2f*shape.body.size.x*MaxTrail);
        Matrix4x4 matrix=space.worldToLocalMatrix*design.localToWorldMatrix;
        for(int i=0;i<8;i++)
        {
            Vector3 p=matrix.MultiplyPoint3x4(envelope.center+Vector3.Scale(envelope.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));
            if(i==0) bounds=new Bounds(p,Vector3.zero);else bounds.Encapsulate(p);
        }
        return true;
    }

    internal float DisplayReach(Vector3 worldPivot)
    {
        if(weapon!=null || displayGun==null) return 0f;
        if(shownGun!=displayGun) FitTo(displayGun);
        if(design==null) return 0f;
        Vector3 scale=design.lossyScale;
        float largest=Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z));
        return largest*(GunSatelliteLayout.DisplayReach(form,shape,design.InverseTransformPoint(worldPivot))+shape.body.size.x*MaxTrail);
    }

    // The display model's pretend shots: a burst from the machine gun, a double tap from the
    // pistol, a single shot otherwise, every few seconds
    private void UpdateDemo(float now)
    {
        if (displayForm == null) return;
        if (manualBurst.TryFire(now))
        {
            displayShotTime = now;
            previewFxUntil = now + .25f;
            nextDemoAt = now + 3.5f;
            return;
        }
        if (manualBurst.IsActive(now) || !demoShots || now < nextDemoAt) return;
        if (demoShotsLeft == 0)
        {
            GunSatelliteLayout.Form f = GunSatelliteLayout.FormOf(displayForm);
            demoShotsLeft = GunSatelliteLayout.PreviewBurstSize(f);
        }
        displayShotTime = now;
        demoShotsLeft--;
        nextDemoAt = demoShotsLeft > 0 ? now + Mathf.Max(displayForm.fireRate, 0.07f) : now + Random.Range(3.5f, 5.5f);
    }

    internal void PlayPreviewBurst()
    {
        if (displayForm == null || weapon != null) return;
        demoShotsLeft = 0;
        manualBurst.Start(GunSatelliteLayout.FormOf(displayForm), displayForm.fireRate, Time.time);
    }

    // A display gun fired: the pieces react as to a real shot
    public void PretendShot()
    {
        displayShotTime = Time.time;
    }

    internal void ResetDisplayShot()
    {
        if (weapon != null) return;
        manualBurst.Reset();
        demoShotsLeft = 0;
        nextDemoAt = Time.time + 2f;
        displayShotTime = previewFxUntil = seenShotTime = -1f;
        spinDrive = 0f;
        previewFlash?.Sample(Time.time, null, Vector3.zero);
    }

    internal void FireDisplayShot()
    {
        if (weapon != null || displayForm == null) return;
        PretendShot();
        previewFxUntil = Time.time + .25f;
    }

    public static GunSatellites Attach(Player owner, Color color)
    {
        GameObject holder = new GameObject("Gun Satellites");
        holder.transform.SetParent(owner.transform, false);
        GunSatellites satellites = holder.AddComponent<GunSatellites>();
        satellites.player = owner;
        satellites.weapon = owner.GetComponent<Weapon>();
        satellites.phase = Random.value * 10f;
        satellites.Build();
        satellites.SetColor(color);
        return satellites;
    }

    public void SetColor(Color accent)
    {
        color = accent;
        shownGlow = -1f; // repaint on the next frame
        Paint(1f);
    }

    private void Build()
    {
        block = new MaterialPropertyBlock();
        pieces = new Transform[Count];
        plates = new Renderer[Count];
        plateMeshes = new MeshFilter[Count];
        strips = new Renderer[Count];
        fromPositions = new Vector3[Count];
        fromSizes = new Vector3[Count];
        fromRotations = new Quaternion[Count];
        shownPositions = new Vector3[Count];
        shownSizes = new Vector3[Count];
        shownRotations = new Quaternion[Count];
        heldPositions = new Vector3[Count];
        for (int i = 0; i < Count; i++)
        {
            // A unit block scaled to the piece's size, with a glowing strip along its outer face
            Transform piece = new GameObject("Piece " + i).transform;
            piece.SetParent(transform, false);
            // The gun's material is set when fitted to a gun (FitTo)
            plates[i] = Part(piece, "Plate", DroneBody.ShellMaterial, Vector3.zero, Vector3.one);
            plateMeshes[i] = plates[i].GetComponent<MeshFilter>();
            plateMeshes[i].sharedMesh = GunParts.WeaponMesh(GunDesign.Shape.Chamfer);
            strips[i] = Part(piece, "Strip", DroneBody.GlowMaterial, new Vector3(0f, 0.5f + StripScale.y * 0.5f, 0f), StripScale);
            pieces[i] = piece;
            shownRotations[i] = fromRotations[i] = Quaternion.identity;
        }
    }

    private static Renderer Part(Transform parent, string name, Material material, Vector3 position, Vector3 scale)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        // No collider: right away, so it never trips the player's movement or blocks shots
        DestroyImmediate(part.GetComponent<Collider>());
        part.name = name;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        Renderer renderer = part.GetComponent<Renderer>();
        if (material != null) renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return renderer;
    }

    // glow: 0 dark to 1 full, from the energy left
    private void Paint(float glow, float shotAge = 100f, float loose = 0f)
    {
        if (block == null || plates == null) return;
        bool repaint = shownGlow < 0f;
        shownGlow = glow;
        for (int i = 0; i < Count; i++)
        {
            if (repaint && plates[i].sharedMaterial == ghostMaterial) Set(plates[i], plateColor, Color.black);
            float pulse = form == GunSatelliteLayout.Form.Rail
                ? GunSatelliteLayout.Kick(shotAge - i * 0.028f) * (1f - loose) : 0f;
            float emission = glow + 1.4f * pulse;
            if (!repaint && Mathf.Abs(emission - shownStripGlow[i]) < 0.015f) continue;
            shownStripGlow[i] = emission;
            Set(strips[i], Color.Lerp(color * 0.35f, color, Mathf.Clamp01(emission)), color * (Glow * emission));
        }
    }

    // The gun's metal for the pieces and the glow for their strips, or the see-through material
    // for both while protected
    private void ApplyMaterials()
    {
        bool ghost = player != null && player.IsProtected;
        if (ghost && ghostMaterial == null) ghostMaterial = Resources.Load<Material>("ProtectionGhost");
        if (ghostMaterial == null) ghost = false;
        Material plate = ghost ? ghostMaterial : GunParts.FinishMaterial(GunDesign.Finish.Gunmetal, skin, worldGun);
        Material strip = ghost ? ghostMaterial : DroneBody.GlowMaterial;
        if (plate == null || (plates[0].sharedMaterial == plate && strips[0].sharedMaterial == strip)) return;

        alpha = ghost ? player.protectionAlpha : 1f;
        for (int i = 0; i < Count; i++)
        {
            plates[i].sharedMaterial = plate;
            plates[i].SetPropertyBlock(null);
            strips[i].sharedMaterial = strip;
        }
        shownGlow = -1f; // repaint, with the new see-through-ness
    }

    private void Set(Renderer r, Color c, Color emission)
    {
        r.GetPropertyBlock(block);
        c.a = alpha;
        block.SetColor("_BaseColor", c);
        block.SetColor("_Color", c);
        block.SetColor("_EmissionColor", emission);
        r.SetPropertyBlock(block);
    }


    #region Fitting to the gun

    // Measures a newly shown gun model's parts, and carries the pieces over into its space where
    // they are, so they re-form from wherever they were into the new form's parts
    private void FitTo(GameObject gun)
    {
        if (replaced != null) replaced.enabled = true;
        replaced = null;
        shownGun = gun;
        shownModel = gun != null ? gun.GetComponent<GunModel>() : null;

        Transform newDesign = gun != null ? gun.transform.Find("Anchor/Design") : null;
        if (newDesign == null && gun != null) newDesign = gun.transform;
        if (newDesign == null) { design = null; return; }

        // Measured on the finished shape, even while the gun is still transforming into it
        GunMorph morph = gun.GetComponent<GunMorph>();
        if (morph != null) morph.ShowFinalShape(true);

        GunSatelliteLayout.Shape newShape = new GunSatelliteLayout.Shape();
        bool hasBody = PartBounds(newDesign, "Body", out newShape.body);
        newShape.hasBarrel = PartBounds(newDesign, "Barrel", out newShape.barrel);
        newShape.hasUnder = PartBounds(newDesign, "Under", out newShape.under);
        if (!hasBody)
        {
            // No part called Body: the whole gun stands in for it
            bool any = false;
            foreach (MeshFilter filter in newDesign.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds b = LocalBounds(newDesign, filter);
                if (any) newShape.body.Encapsulate(b); else { newShape.body = b; any = true; }
            }
            hasBody = any;
        }
        if (morph != null) morph.ShowFinalShape(false);
        if (!hasBody) { design = null; return; }

        // Carry the pieces over, as they are shown now, into the new model's space
        if (placed && design != null)
        {
            for (int i = 0; i < Count; i++)
            {
                fromPositions[i] = newDesign.InverseTransformPoint(design.TransformPoint(shownPositions[i]));
                fromRotations[i] = Quaternion.Inverse(newDesign.rotation) * design.rotation * shownRotations[i];
                fromSizes[i] = shownSizes[i];
            }
            reformStart = Now;
        }

        design = newDesign;
        shape = newShape;
        form = GunSatelliteLayout.FormOf(CurrentForm);
        shownGlow = -1f;
        spinSpeed = RestSpin;
        spinDrive = 0f;
        previewMuzzle = weapon == null && gun != null ? gun.GetComponentInChildren<LineRenderer>(true)?.transform : null;

        // The part the pieces stand in for is hidden (its copy retracting into the next form is too)
        string part = GunSatelliteLayout.ReplacedPart(form);
        Transform hidden = part != null ? design.Find(part) : null;
        replaced = hidden != null ? hidden.GetComponent<Renderer>() : null;
        if (replaced != null) replaced.enabled = false;

        // The gun's layer: other players' guns are drawn by the main camera, your own by the viewmodel camera
        int layer = design.gameObject.layer;
        foreach (Transform t in GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
    }

    private static bool PartBounds(Transform design, string name, out Bounds bounds)
    {
        bounds = new Bounds();
        Transform part = design.Find(name);
        MeshFilter filter = part != null ? part.GetComponent<MeshFilter>() : null;
        if (filter == null || filter.sharedMesh == null) return false;
        bounds = LocalBounds(design, filter);
        return true;
    }

    private static Bounds LocalBounds(Transform space, MeshFilter filter)
    {
        Bounds mesh = filter.sharedMesh.bounds;
        Bounds result = new Bounds(space.InverseTransformPoint(filter.transform.TransformPoint(mesh.center)), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            result.Encapsulate(space.InverseTransformPoint(filter.transform.TransformPoint(corner)));
        }
        return result;
    }

    #endregion

    private static float Ease(float from, float to, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

    // Offscreen thumbnails are submitted synchronously, before the normal LateUpdate.
    internal void PoseForThumbnail(int finish)
    {
        demoShots = false;
        DisplayFinish = finish;
        PoseGun(0f, 0f);
    }

    private void LateUpdate() => PoseGun(Now, ReplayClock != null ? ReplayClock.Delta : Time.deltaTime);

    private void PoseGun(float now, float dt)
    {
        if ((player == null || weapon == null) && displayGun == null) return;
        if (weapon == null && (demoShots || manualBurst.IsActive(Time.time))) UpdateDemo(Time.time);
        GameObject gun = CurrentGunModel;
        if (gun != shownGun) FitTo(gun);

        // Hidden without a gun or once dead; placed afresh when they come back
        bool show = design != null && !Dead;
        for (int i = 0; i < Count; i++) if (pieces[i].gameObject.activeSelf != show) pieces[i].gameObject.SetActive(show);
        if (!show)
        {
            placed = false;
            return;
        }


        // Each shot spins the machine gun's barrel up; it slows back down after
        float lastShot = LastShotTime;
        if (lastShot > seenShotTime)
        {
            seenShotTime = lastShot;
            if (form == GunSatelliteLayout.Form.Orbit) spinDrive = Mathf.Min(1f, spinDrive + 0.18f);
            // Explicit inspection uses the very same muzzle effect as live play and replay, but
            // without a realtime light or a tracer across the menu.
            if (weapon == null && ReplayClock == null && displayForm != null &&
                previewMuzzle != null && now <= previewFxUntil)
            {
                if (previewFlash == null) previewFlash = new GunFlash();
                previewFlash.Fire(transform, displayForm, Weapon.TracerColor(color), design.gameObject.layer, false, now, visualOnly: true);
            }
        }
        spinDrive = Mathf.MoveTowards(spinDrive, 0f, dt * 0.85f);
        if (previewFlash != null) previewFlash.Sample(now, design, previewMuzzle != null ? previewMuzzle.position : design.position);
        float shotAge = lastShot >= 0f ? Mathf.Max(0f, now - lastShot) : 100f;
        float targetSpin = form == GunSatelliteLayout.Form.Orbit && CurrentForm != null
            ? GunSatelliteLayout.RotorTarget(shotAge, CurrentForm.fireRate, spinDrive) : RestSpin;
        spinSpeed = Mathf.Lerp(spinSpeed, targetSpin, 1f - Mathf.Exp(-dt * (targetSpin > spinSpeed ? 8f : 3.8f)));
        spin = Mathf.Repeat(spin + spinSpeed * dt, Mathf.PI * 2f);
        aim = Mathf.MoveTowards(aim, Aiming ? 1f : 0f, dt * 5f);

        GunSatelliteLayout.Motion motion = new GunSatelliteLayout.Motion
        {
            time = now + phase,
            spin = spin,
            shotAge = lastShot >= 0f ? now - lastShot : 100f,
            aim = aim,
        };

        // The cell swap: loose from when the spent cell comes out until the fresh one clicks in
        float reload = ReloadProgress;
        float loose = reload >= 0f ? Ease(0f, 0.15f, reload) * (1f - Ease(CellIn - 0.02f, CellIn + 0.03f, reload)) : 0f;
        float drift = shape.body.size.x * 0.5f;

        // World guns switch at 12 m on the way out and 10 m on the way in, relative to their own viewer.
        Player local = Player.Local;
        worldGun = player != null ? player != local : ReplayClock != null && design.gameObject.layer != Layers.ReplayGun;
        Transform viewer = ReplayClock != null ? ReplayViewer : local != null ? local.transform : null;
        Transform subject = player != null ? player.transform : owner;
        bool distant = worldGun && viewer != null && subject != null &&
            (subject.position - viewer.position).sqrMagnitude > (simpleMesh ? 100f : 144f);
        if (distant != simpleMesh)
        {
            simpleMesh = distant;
            Mesh plateMesh = distant ? GunParts.MeshOf(GunDesign.Shape.Box) : GunParts.WeaponMesh(GunDesign.Shape.Chamfer);
            foreach (MeshFilter mesh in plateMeshes) mesh.sharedMesh = plateMesh;
        }
        int selected = player != null && Manager.Instance != null
            ? Manager.Instance.GetGunFinish(player.ActorId)
            : FollowProfile ? CustomizeMenu.DisplayFinish : DisplayFinish;
        if (selected != skin || plateColor.a == 0f)
        {
            skin = selected;
            plateColor = GunParts.FinishColor(GunDesign.Finish.Gunmetal, skin);
            shownGlow = -1f;
        }
        ApplyMaterials();
        // Dimmer as the energy runs down, and almost dark while the cell is out.
        float power = 0.3f + 0.7f * EnergyFraction;
        if (form == GunSatelliteLayout.Form.Orbit) power *= Mathf.Lerp(0.75f, 1.25f, Mathf.InverseLerp(RestSpin, MaxSpin, spinSpeed));
        else if (form == GunSatelliteLayout.Form.Fan && CurrentForm != null)
            power *= Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(motion.shotAge / Mathf.Max(0.025f, CurrentForm.fireRate)));
        Paint(Mathf.Lerp(power, 0.15f, loose), motion.shotAge, loose);

        float trail = 1f - Mathf.Exp(-dt * TrailRate);
        // Sizes are in the gun model's units; the pieces hang off this holder, which may be scaled differently
        float holderScale = transform.lossyScale.x;
        float scale = holderScale > 0f ? design.lossyScale.x / holderScale : 1f;
        // What holds the gun (it moves and turns with the view), and the furthest a piece may trail, in its units
        Transform space = shownGun != null && shownGun.transform.parent != null ? shownGun.transform.parent : design;
        float spaceScale = space.lossyScale.x;
        float maxLag = shape.body.size.x * MaxTrail * (spaceScale > 0f ? design.lossyScale.x / spaceScale : 1f);
        for (int i = 0; i < Count; i++)
        {
            GunSatelliteLayout.Pose pose = GunSatelliteLayout.Arrange(form, i, shape, motion);
            Vector3 position = pose.position;
            Quaternion rotation = pose.rotation;
            Vector3 size = pose.size;

            if (loose > 0f)
            {
                // Drift away from the gun and tumble: outwards from its centre line (with a little
                // wander round it and along it), never back into it
                float t = now + phase;
                Vector3 outward = Outward(position, i);
                Vector3 round = new Vector3(-outward.y, outward.x, 0f);
                Vector3 away = outward * (1f + 0.35f * Mathf.Sin(t * 1.7f + i * 2f))
                    + round * (0.5f * Mathf.Sin(t * 1.3f + i * 3.1f))
                    + Vector3.forward * (0.5f * Mathf.Sin(t * 1.1f + i));
                position += away * (drift * loose);
                rotation *= Quaternion.Euler(Mathf.Sin(t * 2.3f + i) * 50f * loose, Mathf.Sin(t * 1.9f + i * 2f) * 50f * loose, 0f);
                // However it's turned, the whole piece stays out of the gun's body
                position = Vector3.Lerp(position, ClearOfBody(position, size, i), loose);
            }

            // Re-forming after a change of form: each piece slides from where it was, a little after the last
            if (placed)
            {
                float k = Ease(0f, 1f, (now - reformStart - i * ReformStagger) / ReformTime);
                if (k < 1f)
                {
                    position = Vector3.Lerp(fromPositions[i], position, k);
                    rotation = Quaternion.Slerp(fromRotations[i], rotation, k);
                    size = Vector3.Lerp(fromSizes[i], size, k);
                }
            }
            shownPositions[i] = position;
            shownRotations[i] = rotation;
            shownSizes[i] = size;

            // Follow the gun's sway a touch behind, so the pieces feel like they float, but only
            // relative to what holds the gun, and never far
            Vector3 held = space.InverseTransformPoint(design.TransformPoint(position));
            if (!placed || space != heldSpace) heldPositions[i] = held;
            else
            {
                Vector3 lag = Vector3.Lerp(heldPositions[i], held, trail) - held;
                heldPositions[i] = held + Vector3.ClampMagnitude(lag, maxLag);
            }

            Transform piece = pieces[i];
            piece.position = space.TransformPoint(heldPositions[i]);
            piece.rotation = design.rotation * rotation;
            piece.localScale = size * scale;
        }
        placed = true;
        heldSpace = space;

        // The gun's machined parts: their floating, glow and the core's part in the cell swap
        // Cached per gun (GetComponent each frame per body added up); fetched again until the parts are built
        if (shownModel == null && shownGun != null) shownModel = shownGun.GetComponent<GunModel>();
        GunModel model = shownGun != null ? shownModel : null;
        if (model != null)
        {
            model.Drive(new GunModel.State
            {
                skin = this.skin,
                world = worldGun,
                simple = simpleMesh,
                lastShotTime = lastShot,
                aim = aim,
                reload = reload,
                loose = loose,
                energy = EnergyFraction,
                color = color,
                ghost = player != null && player.IsProtected,
                ghostAlpha = player != null ? player.protectionAlpha : 1f,
                // Other players' guns leave out the small parts
                detail = !worldGun,
            }, now, dt);
        }
    }

    // Away from the gun's centre line (in its cross-section), for piece i at 'position' in the gun's space
    private Vector3 Outward(Vector3 position, int i)
    {
        Vector2 radial = new Vector2(position.x - shape.body.center.x, position.y - shape.body.center.y);
        if (radial.sqrMagnitude < 1e-6f)
        {
            // On the centre line (a muzzle cap): spread out round it by piece
            float angle = i * Mathf.PI * 2f / Count;
            radial = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        radial.Normalize();
        return new Vector3(radial.x, radial.y, 0f);
    }

    // Moves a piece out of the gun's body if any part of it could be inside, whichever way it's
    // tumbling: its reach is half its longest side. Out along its own direction from the centre line.
    private Vector3 ClearOfBody(Vector3 position, Vector3 size, int i)
    {
        Bounds body = shape.body;
        float reach = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) * 0.5f;
        const float margin = 0.01f;
        if (position.z < body.min.z - reach || position.z > body.max.z + reach) return position;
        float ex = body.extents.x + reach + margin, ey = body.extents.y + reach + margin;
        Vector2 offset = new Vector2(position.x - body.center.x, position.y - body.center.y);
        if (Mathf.Abs(offset.x) >= ex || Mathf.Abs(offset.y) >= ey) return position;
        if (offset.sqrMagnitude < 1e-6f)
        {
            Vector3 o = Outward(position, i);
            offset = new Vector2(o.x, o.y) * 0.001f;
        }
        // The smallest push along the offset that takes it past the box's side or top or bottom
        float scale = Mathf.Min(Mathf.Abs(offset.x) > 1e-6f ? ex / Mathf.Abs(offset.x) : float.MaxValue,
                                Mathf.Abs(offset.y) > 1e-6f ? ey / Mathf.Abs(offset.y) : float.MaxValue);
        Vector2 pushed = offset * scale;
        return new Vector3(body.center.x + pushed.x, body.center.y + pushed.y, position.z);
    }

    private void OnDestroy()
    {
        if (replaced != null) replaced.enabled = true;
    }
}
