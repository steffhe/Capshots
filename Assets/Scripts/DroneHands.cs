using System.Collections.Generic;
using UnityEngine;

// Two little floating robotic hands that hold the player's gun: one on the grip, the other under the barrel
// (or beside the grip on a pistol). The drones have no arms, so the hands simply hover there, riding
// the gun wherever it moves and bobbing gently on it. This file moves each hand's tracked point; the fingers
// are posed in DroneHands.Fingers.cs (HandMoves) and drawn by DroneHand; DroneHands.Variants.cs picks between variations. While the gun changes form they ride the grip and
// support parts as those slide into the new shape. They wear the drone's skin and team tint (RefreshShells).
// Also animates reloading, in time with the reload sounds (PlayerSounds): the gun tips over, the free
// hand yanks the spent energy cell out of the bottom of the handle and flicks it away, fetches a fresh
// glowing cell and pushes it in (the gun jolts), then taps the top of the gun as it comes back up ready.
// And the grab (Weapon.Snatch, Grab): the free hand lunges out and back, punches forward for a shove,
// or pulls the snatched cap back to the left of the gun and flips it. On Gun Game's unarmed step both
// hands float either side of the middle of the view.
// Drawn on the gun's layer, so other players see them with the gun, and you see your own in first person.
// Added by Player at runtime; purely cosmetic, so it needs no network traffic. The main menu's
// player model gets them too (AttachToDisplay), holding the gun it shows.
// Runs after Look, which turns the gun to this frame's view in LateUpdate, so the orbs sit on the gun as drawn.
[DefaultExecutionOrder(50)]
public partial class DroneHands : MonoBehaviour
{
    private const float Size = HandRig.Size;
    private const float RingGlow = 2.4f;
    private const float CellGlow = 3f;
    private const float SightGlow = 2f;
    // The glowing dots of a gun's iron sights use this material; they're tinted per player
    private const string SightMaterialName = "Sight Glow";
    // A capsule the size of the gun's energy core (GunDesign), which it is: 0.15 long
    private static readonly Vector3 CellSize = new Vector3(GunDesign.CoreDiameter, GunDesign.CoreLength * 0.5f, GunDesign.CoreDiameter);

    private Player player;
    private Weapon weapon;
    private DroneHand[] drawn;
    private Transform[] hands; // their tracked points
    private Renderer[] shells, rings;
    private Transform cell;
    private Renderer cellRenderer;
    // The plasma grenade held up in the free hand while it's cooked; hidden the rest of the time
    private Transform heldGrenade;
    private Renderer heldGrenadeRenderer;
    private Vector3[] localGrips = new Vector3[2]; // in the gun model's space: where the hands are now
    private Vector3[] gunGrips = new Vector3[2];   // holding the gun
    private Vector3[] fistGrips = new Vector3[2];  // empty (Gun Game's unarmed step): in the gun mount's space
    private Vector3 slot, top;                     // the cell slot under the handle, and the top of the gun
    private Vector3[] positions = new Vector3[2];  // smoothed, in the gun model's space
    private GameObject shownGun;
    private Transform gunDesign;
    // While the gun changes form (GunMorph) the hands ride the parts they hold as those slide into place:
    // each hand's part, and where it sits in the finished shape (gun model's space)
    private GunMorph morph;
    private Transform[] heldParts = new Transform[2];
    private Vector3[] heldPartRest = new Vector3[2];
    private bool placed;
    private float phase;
    private Color color = Color.white;
    private MaterialPropertyBlock block;
    // The orbs' look: the skin and colour they wear now (-1: none yet), and where it comes from: the
    // player, the drone of a display model, or a skin given for a model with neither (Wear)
    private int shownSkin = -1, givenSkin = -1;
    private Color shownShell;
    private bool teamTinted;
    private DroneBody drone;
    // The gun whose sights were last tinted, and the teams version they were tinted for
    private GameObject tintedGun;
    private int tintedTeamsVersion = -1;
    private Color tintedColor;

    // On a display model (the main menu) there's no Player or Weapon: the gun model is given
    private Transform owner;
    private GameObject displayGun;

    // For a model that isn't a player in a match: owner is the model, gun the gun model it holds
    public static DroneHands AttachToDisplay(Transform owner, GameObject gun, Color color)
    {
        GameObject holder = new GameObject("Drone Hands");
        holder.transform.SetParent(owner, false);
        DroneHands hands = holder.AddComponent<DroneHands>();
        hands.owner = owner;
        hands.displayGun = gun;
        hands.phase = Random.value * 10f;
        hands.Build();
        hands.SetColor(color);
        return hands;
    }

    internal bool TryDisplayBounds(Transform space,out Bounds bounds)
    {
        bounds=default;
        if(weapon!=null||displayGun==null||owner==null) return false;
        if(shownGun!=displayGun) FitTo(displayGun);
        if(gunDesign==null) return false;
        float radius=Mathf.Max(Mathf.Abs(owner.lossyScale.x),Mathf.Abs(owner.lossyScale.y),Mathf.Abs(owner.lossyScale.z))*(RestReach+.008f);
        Vector3 scale=space.lossyScale;
        Vector3 ext=new Vector3(radius/Mathf.Max(.0001f,Mathf.Abs(scale.x)),radius/Mathf.Max(.0001f,Mathf.Abs(scale.y)),radius/Mathf.Max(.0001f,Mathf.Abs(scale.z)));
        for(int i=0;i<gunGrips.Length;i++)
        {
            Bounds b=new Bounds(space.InverseTransformPoint(gunDesign.TransformPoint(gunGrips[i]+readyPoses[i].offset)),ext*2f);
            if(i==0) bounds=b;else bounds.Encapsulate(b);
        }
        return gunGrips.Length>0;
    }

    internal float DisplayReach(Vector3 worldPivot)
    {
        if(weapon!=null || displayGun==null || owner==null) return 0f;
        if(shownGun!=displayGun) FitTo(displayGun);
        if(gunDesign==null) return 0f;
        Vector3 scale=owner.lossyScale;
        float largest=Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z));
        float reach=0f;
        for(int i=0;i<gunGrips.Length;i++)
            reach=Mathf.Max(reach,Vector3.Distance(gunDesign.TransformPoint(gunGrips[i]+readyPoses[i].offset),worldPivot));
        // The hand round the gun and the bob in owner's local coordinates.
        return reach+largest*(RestReach+.008f);
    }

    public static DroneHands Attach(Player owner, Color color, bool teamMode)
    {
        GameObject holder = new GameObject("Drone Hands");
        holder.transform.SetParent(owner.transform, false);
        DroneHands hands = holder.AddComponent<DroneHands>();
        hands.player = owner;
        hands.weapon = owner.GetComponent<Weapon>();
        hands.phase = Random.value * 10f;
        hands.Build();
        hands.SetColor(color, teamMode);
        return hands;
    }

    // teamMode: tint the orbs like a team's drones (a display model's follow its drone instead)
    public void SetColor(Color accent, bool teamMode = false)
    {
        color = accent;
        teamTinted = teamMode;
        if (block == null) block = new MaterialPropertyBlock();
        foreach (Renderer ring in rings) Paint(ring, accent, accent * RingGlow);
        Paint(cellRenderer, accent, accent * CellGlow);
        RefreshShells();
    }

    // For hands whose drone isn't theirs to find (a kill replay's guns)
    internal void Wear(int skin, bool teamMode)
    {
        givenSkin = skin;
        teamTinted = teamMode;
        RefreshShells();
    }

    // Gives the hands the shell material and colour of the drone they belong to, whenever those change
    internal void RefreshShells()
    {
        int skin;
        Color shell;
        if (player == null && givenSkin < 0)
        {
            if (drone == null && owner != null) drone = owner.GetComponentInChildren<DroneBody>(true);
            skin = drone != null ? drone.Skin : 0;
            shell = drone != null ? drone.ShellColor : DroneBody.ShellPaint(0, color, false);
        }
        else
        {
            skin = player != null ? player.WornSkin() : givenSkin;
            shell = DroneBody.ShellPaint(skin, color, teamTinted);
        }
        if (skin == shownSkin && shell == shownShell) return;

        bool seeThrough = false;
        foreach (Renderer orb in shells)
        {
            // See-through for spawn protection, which puts the old material back when it ends: only
            // the colour for now, and the rest then
            if (orb.sharedMaterial != null && orb.sharedMaterial.renderQueue >= 3000)
            {
                seeThrough = true;
                Color faded = shell;
                orb.GetPropertyBlock(block);
                if (block.HasColor(DroneBody.BaseColorId)) faded.a = block.GetColor(DroneBody.BaseColorId).a;
                Paint(orb, faded, Color.black);
                continue;
            }
            orb.sharedMaterial = DroneBody.Steady(DroneBody.SkinShellMaterial(skin), shell);
            orb.SetPropertyBlock(null);
        }
        if (seeThrough) return;
        shownSkin = skin;
        shownShell = shell;
    }

    // The colour the sights glow in: the player's colour, which in team modes is their team's. A
    // display model's sights take its hands' colour.
    private Color SightColor() => player != null && player.ActorId >= 0 ? PlayerCap.ColorFor(player.ActorId) : color;

    // The sight dots and the scope's reticle glow in the player's colour, the same in every mode
    private void TintSights(GameObject gun)
    {
        tintedGun = gun;
        tintedTeamsVersion = Manager.TeamsVersion;
        Color c = SightColor();
        tintedColor = c;

        foreach (Renderer r in gun.GetComponentsInChildren<Renderer>(true))
        {
            Material material = r.sharedMaterial;
            if (material != null && material.name == SightMaterialName) Paint(r, c, c * SightGlow);
        }

        // The sniper scope's reticle glows like a red-dot sight: its fine lines and a dot where they
        // cross, in the same colour; the thick posts round it stay dark
        foreach (Renderer r in ReticleGlow(gun)) Paint(r, c, c * ReticleGlowStrength);
    }

    private const float ReticleGlowStrength = 3f;
    public const string ReticleGlowName = "Reticle Glow";

    // The glowing parts of a scope's reticle, made the first time: a glowing copy of each fine line
    // (the line itself is hidden) and a dot in the middle. Copies rather than a change of material,
    // so the see-through spawn protection, which swaps materials and puts them back, can't undo it.
    private List<Renderer> ReticleGlow(GameObject gun)
    {
        List<Renderer> glow = new List<Renderer>();
        Transform reticle = FindPart(gun.transform, "Reticle");
        if (reticle == null) return glow;

        foreach (Renderer r in reticle.GetComponentsInChildren<Renderer>(true))
        {
            if (r.name == ReticleGlowName) glow.Add(r);
        }
        if (glow.Count > 0)
        {
            reticleSpin = reticle.Find(ReticleSpinName);
            return glow;
        }

        List<Transform> lines = new List<Transform>();
        foreach (Transform part in reticle) if (part.name.StartsWith("Line")) lines.Add(part);
        float thickness = 0.002f;
        foreach (Transform line in lines)
        {
            Renderer original = line.GetComponent<Renderer>();
            if (original == null) continue;
            Renderer copy = GlowPart(reticle, PrimitiveType.Cube, line.localPosition, line.localRotation, line.localScale);
            original.enabled = false;
            glow.Add(copy);
            thickness = Mathf.Min(line.localScale.x, line.localScale.y);
        }
        // In front of the lines: a thin circle round the aim point, a small chevron whose tip is
        // the aim point, and four ticks on the diagonals (between the dark posts) that sway gently
        // and kick outwards with each shot (AnimateReticle)
        float stroke = Mathf.Max(thickness, 0.0008f);
        Vector3 front = new Vector3(0f, 0f, -0.002f);
        glow.Add(GlowPart(reticle, ThinRing(), front, Quaternion.identity, Vector3.one * ReticleCircle));
        for (int side = -1; side <= 1; side += 2)
        {
            // Each arm from the tip down and out at 40 degrees
            Quaternion tilt = Quaternion.Euler(0f, 0f, side * 40f);
            Vector3 arm = tilt * new Vector3(0f, -ChevronArm * 0.5f, 0f);
            glow.Add(GlowPart(reticle, PrimitiveType.Cube, front + arm, tilt, new Vector3(stroke * 1.3f, ChevronArm, stroke)));
        }
        reticleSpin = new GameObject(ReticleSpinName).transform;
        reticleSpin.SetParent(reticle, false);
        reticleSpin.localPosition = front;
        reticleSpin.gameObject.layer = reticle.gameObject.layer;
        for (int i = 0; i < 4; i++)
        {
            Transform tick = new GameObject("Tick " + i).transform;
            tick.SetParent(reticleSpin, false);
            tick.localRotation = Quaternion.Euler(0f, 0f, 45f + i * 90f);
            tick.gameObject.layer = reticle.gameObject.layer;
            glow.Add(GlowPart(tick, PrimitiveType.Cube, new Vector3(0f, TickRadius, 0f), Quaternion.identity, new Vector3(stroke * 1.2f, TickLength, stroke)));
        }
        return glow;
    }

    // The reticle's sizes, in the scope's units (its fine lines are 0.001 thick, its posts end
    // about 0.013 from the middle)
    private const float ReticleCircle = 0.021f, ChevronArm = 0.0045f, TickRadius = 0.0115f, TickLength = 0.0035f;
    private const string ReticleSpinName = "Reticle Ticks";
    private Transform reticleSpin;
    internal ReplayGunClock ReplayClock;
    // A kill replay of a Gun Game unarmed kill: the fists, not the gun grips
    internal bool ReplayUnarmed;

    // The ticks sway a few degrees either way at rest, and on each shot jump outwards and turn a
    // quarter, settling back over half a second
    private void AnimateReticle()
    {
        if (reticleSpin == null) return;
        float now = ReplayClock != null ? ReplayClock.Time : Time.time;
        float lastShot = weapon != null ? weapon.LastShotTime : ReplayClock != null ? ReplayClock.LastShot : -1f;
        float shot = lastShot >= 0f ? now - lastShot : 100f;
        float kick = shot < 0.5f ? Mathf.Exp(-shot * 9f) : 0f;
        reticleSpin.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(now * 0.9f) * 12f + kick * 45f);
        float spread = 1f + 0.6f * kick;
        foreach (Transform tick in reticleSpin)
        {
            if (tick.childCount == 0) continue;
            tick.GetChild(0).localPosition = new Vector3(0f, TickRadius * spread, 0f);
        }
    }

    // A thin ring of unit diameter facing -z (towards the eye in the scope) and +z, made once
    private static Mesh thinRing;

    private static Mesh ThinRing()
    {
        if (thinRing != null) return thinRing;
        const int segments = 48;
        const float outer = 0.5f, inner = 0.47f;
        var vertices = new Vector3[segments * 2];
        var normals = new Vector3[segments * 2];
        var triangles = new int[segments * 12];
        for (int i = 0; i < segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            Vector3 dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            vertices[i * 2] = dir * inner;
            vertices[i * 2 + 1] = dir * outer;
            normals[i * 2] = normals[i * 2 + 1] = Vector3.back;
            int a0 = i * 2, a1 = i * 2 + 1, b0 = (i + 1) % segments * 2, b1 = b0 + 1;
            int t = i * 12;
            // Both sides: one facing each way
            triangles[t] = a0; triangles[t + 1] = b0; triangles[t + 2] = a1;
            triangles[t + 3] = a1; triangles[t + 4] = b0; triangles[t + 5] = b1;
            triangles[t + 6] = a0; triangles[t + 7] = a1; triangles[t + 8] = b0;
            triangles[t + 9] = a1; triangles[t + 10] = b1; triangles[t + 11] = b0;
        }
        thinRing = new Mesh { name = "Reticle Ring", hideFlags = HideFlags.DontSave, vertices = vertices, normals = normals, triangles = triangles };
        thinRing.RecalculateBounds();
        return thinRing;
    }

    // A glowing part of the reticle made from a mesh (the ring)
    private Renderer GlowPart(Transform parent, Mesh mesh, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        GameObject part = new GameObject(ReticleGlowName, typeof(MeshFilter), typeof(MeshRenderer));
        part.layer = parent.gameObject.layer;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localRotation = rotation;
        part.transform.localScale = scale;
        part.GetComponent<MeshFilter>().sharedMesh = mesh;
        Renderer renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = DroneBody.GlowMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return renderer;
    }

    private Renderer GlowPart(Transform parent, PrimitiveType type, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        GameObject part = SetDressing.Primitive(ReticleGlowName, type);
        part.layer = parent.gameObject.layer;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localRotation = rotation;
        part.transform.localScale = scale;
        Renderer renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = DroneBody.GlowMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return renderer;
    }

    private static Transform FindPart(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    private void Paint(Renderer r, Color c, Color emission)
    {
        r.GetPropertyBlock(block);
        block.SetColor("_BaseColor", c);
        block.SetColor("_Color", c);
        block.SetColor("_EmissionColor", emission);
        r.SetPropertyBlock(block);
    }

    private void Build()
    {
        block = new MaterialPropertyBlock();
        drawn = new DroneHand[2];
        hands = new Transform[2];
        // Near and distant shells, so a change of skin or colour reaches both
        shells = new Renderer[4];
        rings = new Renderer[2];
        for (int i = 0; i < 2; i++)
        {
            drawn[i] = new DroneHand(transform, i == 0 ? "Grip Hand" : "Support Hand", i == 1);
            hands[i] = drawn[i].Root;
            shells[i] = drawn[i].Shell;
            shells[i + 2] = drawn[i].StillShell;
            // The old orb's glowing band, now a strip over the knuckles
            rings[i] = drawn[i].Strip;
        }

        // The energy cell that gets swapped while reloading; hidden the rest of the time
        cell = new GameObject("Energy Cell").transform;
        cell.SetParent(transform, false);
        cellRenderer = Part(cell, "Cell", PrimitiveType.Capsule, DroneBody.GlowMaterial, CellSize, false);
        cell.gameObject.SetActive(false);

        // Held just above and in front of the free hand, which cradles it (HandMoves.Cook)
        heldGrenade = new GameObject("Held Grenade").transform;
        heldGrenade.SetParent(hands[1], false);
        heldGrenade.localPosition = HandMoves.GrenadeAt;
        heldGrenadeRenderer = Part(heldGrenade, "Plasma", PrimitiveType.Sphere, DroneBody.GlowMaterial, Vector3.one * PlasmaGrenadeRules.Radius * 1.6f, false);
        heldGrenade.gameObject.SetActive(false);
    }

    private static Renderer Part(Transform parent, string name, PrimitiveType type, Material material, Vector3 scale, bool shadows)
    {
        // No collider, so it never trips the player's movement or blocks shots
        GameObject part = SetDressing.Primitive(name, type);
        part.transform.SetParent(parent, false);
        part.transform.localScale = scale;
        Renderer renderer = part.GetComponent<Renderer>();
        if (material != null) renderer.sharedMaterial = material;
        if (!shadows) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return renderer;
    }

    // Works out where the hands go on a newly equipped gun, from the shape of its model
    private void FitTo(GameObject gun)
    {
        // Put the previous gun back straight, in case it was swapped mid-reload
        if (gunDesign != null) { gunDesign.localRotation = Quaternion.identity; gunDesign.localPosition = Vector3.zero; }

        shownGun = gun;
        placed = false;
        gunDesign = gun != null ? gun.transform.Find("Anchor/Design") : null;
        if (gunDesign == null && gun != null) gunDesign = gun.transform;
        if (gunDesign == null) return;

        // Measured on the finished shape, even while the gun is still transforming into it
        morph = gun.GetComponent<GunMorph>();
        if (morph != null) morph.ShowFinalShape(true);

        // The part named Body (else the biggest part) is the gun's body, and Grip its handle
        Bounds body = new Bounds();
        float biggest = -1f;
        Transform handle = gunDesign.Find("Grip");
        Transform bodyPart = gunDesign.Find("Body");
        MeshFilter bodyMesh = bodyPart != null ? bodyPart.GetComponent<MeshFilter>() : null;
        if (bodyMesh != null && bodyMesh.sharedMesh != null)
        {
            body = LocalBounds(bodyMesh);
            biggest = 1f;
        }
        else
        {
            foreach (MeshFilter filter in gunDesign.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds b = LocalBounds(filter);
                float volume = b.size.x * b.size.y * b.size.z;
                if (volume > biggest) { biggest = volume; body = b; }
            }
        }
        heldParts[0] = handle != null ? handle : bodyPart;
        heldParts[1] = bodyPart;
        if (biggest < 0f)
        {
            if (morph != null) morph.ShowFinalShape(false);
            gunDesign = null;
            return;
        }

        Vector3 grip;
        float handleBottom;
        MeshFilter handleMesh = handle != null ? handle.GetComponent<MeshFilter>() : null;
        if (handleMesh != null && handleMesh.sharedMesh != null)
        {
            Bounds h = LocalBounds(handleMesh);
            grip = h.center;
            handleBottom = h.min.y;
        }
        else
        {
            grip = new Vector3(body.center.x, body.min.y, body.min.z + body.size.z * 0.2f);
            handleBottom = body.min.y - 0.1f;
        }

        // Grip hand: wrapped round the side of the handle
        gunGrips[0] = grip + new Vector3(0.04f, -0.06f, 0f);
        if (gunDesign.Find("Muzzle Origin") != null && gunDesign.Find("Under") is Transform compactSupport)
        {
            // Compact rotary form: the support orb grips the shortened foregrip.
            Vector3 support = compactSupport.localPosition;
            gunGrips[1] = support + new Vector3(-0.025f, -0.035f, 0f);
            heldParts[1] = compactSupport;
        }
        else if (body.size.z > 0.9f)
        {
            // A long gun: the other hand holds it underneath, partway along
            float z = Mathf.Min(grip.z + 0.45f, body.max.z - 0.15f);
            gunGrips[1] = new Vector3(body.center.x - 0.02f, body.min.y - 0.04f, z);
        }
        else
        {
            // A pistol: two-handed, the other hand cupped beside the grip
            gunGrips[1] = grip + new Vector3(-0.09f, -0.09f, 0.03f);
            heldParts[1] = heldParts[0];
        }
        for (int i = 0; i < 2; i++)
            heldPartRest[i] = heldParts[i] != null ? gunDesign.InverseTransformPoint(heldParts[i].position) : Vector3.zero;
        // Unarmed: no gun to hold, so both fists float apart in the lower middle of the view, ready to
        // grab: placed from the eye (the camera, as seen from the gun's mount), not from the gun
        Vector3 eye = EyeFromMount();
        fistGrips[0] = eye + new Vector3(FistSpread, -FistDrop, FistDepth);
        fistGrips[1] = eye + new Vector3(-FistSpread, -FistDrop, FistDepth);
        slot = new Vector3(grip.x, handleBottom, grip.z);
        // The gun's energy core is the cell: it comes out of, and goes back into, the bottom of the core's window
        Transform coreSlot = gunDesign.Find(GunModel.GroupName + "/" + GunModel.CoreSlotName);
        if (coreSlot != null) slot = gunDesign.InverseTransformPoint(coreSlot.position);
        top = new Vector3(body.center.x, body.max.y + Size * 0.5f, grip.z + 0.1f);
        if (morph != null) morph.ShowFinalShape(false);
        FitFingers(gun);

        // The gun's layer: other players' guns are drawn by the main camera, your own by the viewmodel camera
        int layer = gunDesign.gameObject.layer;
        foreach (Transform t in GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
    }

    // A mesh's bounds in the gun model's space
    private Bounds LocalBounds(MeshFilter filter)
    {
        Bounds mesh = filter.sharedMesh.bounds;
        Bounds result = new Bounds(gunDesign.InverseTransformPoint(filter.transform.TransformPoint(mesh.center)), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            result.Encapsulate(gunDesign.InverseTransformPoint(filter.transform.TransformPoint(corner)));
        }
        return result;
    }

    // After the gun has moved this frame (aiming, sway, the player's gun drift)
    private void LateUpdate()
    {
        if ((player == null || weapon == null) && displayGun == null) return;
        RefreshShells();
        GameObject gun = weapon != null ? weapon.GunModel : displayGun;
        if (gun != shownGun) FitTo(gun);
        // Again whenever the colour changes too: right after spawning the player's colour may not be
        // known yet, and in a mode without teams nothing else would ever paint the sights again
        if (gun != null && (gun != tintedGun || tintedTeamsVersion != Manager.TeamsVersion || tintedColor != SightColor())) TintSights(gun);
        if (reticleSpin != null && gun != null && reticleSpin.IsChildOf(gun.transform)) AnimateReticle();

        // A replay drone on Gun Game's unarmed step: the gun stays hidden, parts made later too (the scope reticle's
        // glow), but not the hands
        if (ReplayUnarmed && gun != null) HideReplayGun(gun);

        bool show = gunDesign != null && (player == null || !player.IsDead);
        for (int i = 0; i < 2; i++) if (hands[i].gameObject.activeSelf != show) hands[i].gameObject.SetActive(show);
        if (!show)
        {
            if (cell.gameObject.activeSelf) cell.gameObject.SetActive(false);
            return;
        }

        // Gun Game's unarmed step: the gun is hidden (Weapon.ShowUnarmed), so the hands let go of it
        // and float in the lower middle of the view (fistGrips are in the mount's space)
        Transform mount = gun.transform.parent != null ? gun.transform.parent : gun.transform;
        unarmed = (weapon != null && weapon.Unarmed) || ReplayUnarmed;
        if (unarmed)
        {
            for (int i = 0; i < 2; i++) localGrips[i] = gunDesign.InverseTransformPoint(mount.TransformPoint(fistGrips[i]));
            // The snatch is placed from the eye too: the gun's offsets would carry the cap off screen
            Vector3 eye = EyeFromMount();
            unarmedReach = gunDesign.InverseTransformPoint(mount.TransformPoint(eye + UnarmedReach));
            unarmedShow = gunDesign.InverseTransformPoint(mount.TransformPoint(eye + UnarmedShow));
        }
        else
        {
            System.Array.Copy(gunGrips, localGrips, 2);
            // Mid-change of form: follow the held parts from the old shape into the new one
            if (morph != null)
                for (int i = 0; i < 2; i++)
                    if (heldParts[i] != null) localGrips[i] += gunDesign.InverseTransformPoint(heldParts[i].position) - heldPartRest[i];
        }
        float reload = weapon != null ? weapon.ReloadProgress : ReplayClock != null ? ReplayClock.Reload : -1f;
        PoseGun(reload);
        float throwing = weapon != null ? weapon.ThrowProgress : ReplayClock != null ? ReplayClock.Throw : -1f;
        float cooking = weapon != null ? weapon.CookProgress : ReplayClock != null ? ReplayClock.Cook : -1f;
        UpdateHeldGrenade(cooking);

        float time = ReplayClock != null ? ReplayClock.Time : Time.time;
        float dt = ReplayClock != null ? ReplayClock.Delta : Time.deltaTime;
        Transform root = player != null ? player.transform : owner;
        float grab = GrabProgress();
        UpdateHeldCap();
        PickVariants(reload, cooking);
        RunGesture();

        // Keep the grip on the socket during extraction and insertion, even in a replay.
        float contact = reload < 0f ? 0f : Ease(0f, ReachSlot, reload) * (1f - Ease(Tap, 1f, reload));
        float follow = 1f - (1f - contact) * Mathf.Exp(-dt * 30f);
        float lastShot = weapon != null ? weapon.LastShotTime : ReplayClock != null ? ReplayClock.LastShot : -1f;
        RefreshDetail(grab >= 0f || reload >= 0f || cooking >= 0f || throwing >= 0f);
        float idling = IdleProgress(grab >= 0f || reload >= 0f || cooking >= 0f || throwing >= 0f, time, dt, lastShot);
        for (int i = 0; i < 2; i++)
        {
            // In the gun's space, so the hands tip over with it
            Vector3 local = localGrips[i];
            Act act = Act.Rest;
            float p = 0f;
            if (i == 1 && grab >= 0f) { act = Act.Grab; p = grab; local = GrabHand(grab); }
            else if (i == 1 && reload >= 0f) { act = Act.Reload; p = reload; local = ReloadHand(reload); }
            else if (i == 1 && cooking >= 0f) { act = Act.Cook; p = cooking; local = CookHand(cooking); }
            else if (i == 1 && throwing >= 0f) { act = Act.Throw; p = throwing; local = ThrowHand(throwing); }
            else if (CelebrateProgress >= 0f && !unarmed && (i == 1 || HandMoves.TwoHanded(ShownGesture)))
            {
                act = Act.Celebrate;
                p = CelebrateProgress;
                local = GesturePlace(i, p);
            }
            else if (i == 1 && idling >= 0f) { act = Act.Idle; p = idling; local = HandMoves.IdlePlace(idle, p, local, CoreSide); }
            // Empty fists keep their guard moving, one forward as the other draws back
            else if (unarmed && !GameSettings.ReducedMotion) local += new Vector3(0f, 0.008f, 0.03f) * Mathf.Sin(time * 1.9f + phase + i * Mathf.PI);
            // Eased in the gun's own space, so the orbs ride every movement of the gun (flying, strafing,
            // landing, kick) exactly and only their own moves on it (reload, grab, throw) float a little
            // (a grab or a throw is quick, and is followed closely)
            float keep = act == Act.Grab || act == Act.Throw || act == Act.Celebrate ? Mathf.Max(follow, 1f - Mathf.Exp(-dt * 75f)) : follow;
            positions[i] = placed ? Vector3.Lerp(positions[i], local, keep) : local;
            // A gentle bob, each hand slightly out of step
            float bob = Mathf.Sin(time * 2.4f + phase + i * 1.3f) * .008f * (1f - contact);
            hands[i].position = gunDesign.TransformPoint(positions[i]) + root.up * bob;
            hands[i].rotation = gunDesign.rotation;
            // A shove lands with the palm: the hand swells a touch as it hits
            float swell = i == 1 && grab >= 0f && grabKind == GrabKind.Shove ? Mathf.Sin(Mathf.PI * Mathf.Clamp01((grab - 0.09f) / 0.25f)) * 0.1f : 0f;
            hands[i].localScale = Vector3.one * (1f + swell);
            PoseFingers(i, act, p, time, dt, lastShot);
        }
        placed = posed = true;

        UpdateCell(reload);
    }

    #region Reload animation

    // The reload's moments (HandMoves), as fractions of the reload time.
    // (Internal: the gun's core is the cell, and GunModel takes it out and puts it back in time with these)
    internal const float ReachSlot = HandMoves.ReachSlot, PulledOut = HandMoves.PulledOut, Flick = HandMoves.Flick, Fetched = HandMoves.Fetched,
        Inserted = HandMoves.Inserted, Back = HandMoves.Back, Tap = HandMoves.Tap;

    private static float Ease(float from, float to, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

    // Tips the gun over to the side and nose-up for the cell swap, with jolts when the cell goes in and
    // when the hand taps it ready. Turns round the handle, so the gun stays where it is held.
    private void PoseGun(float p)
    {
        if (p < 0f)
        {
            gunDesign.localRotation = Quaternion.identity;
            gunDesign.localPosition = Vector3.zero;
            return;
        }

        // Present the socket, pull the receiver back to unlock it, then seat it on the
        // insertion cue. Keep the supporting hand on the grip throughout the roll.
        bool reduced = GameSettings.ReducedMotion;
        float tip = Ease(0f, ReachSlot, p) * (1f - Ease(Back, 1f, p));
        float open = Ease(ReachSlot, PulledOut, p) * (1f - Ease(Fetched, Inserted, p));
        float click = reduced ? 0f : HandMoves.SeatForce(reloadVariant, shownForm) * Mathf.Sin(Mathf.PI * Mathf.InverseLerp(Inserted, Inserted + .09f, p));
        float tap = reduced ? 0f : Mathf.Sin(Mathf.PI * Mathf.InverseLerp(Tap, .98f, p));
        float travel = reduced ? .35f : 1f;
        Quaternion rotation = Quaternion.Euler((-12f * tip + 3f * open) * travel - 4f * click + 2f * tap,
            -5f * open * travel, (26f * tip + 5f * open) * travel);
        Vector3 pivot = localGrips[0];
        Vector3 offset = new Vector3(0f, -.04f * tip - .012f * open, -.035f * open) * travel + Vector3.up * (.014f * Mathf.Max(0f, click - 1f));
        gunDesign.localRotation = rotation;
        gunDesign.localPosition = pivot - rotation * pivot + offset;
    }

    private static readonly Vector3 WindUp = new Vector3(-0.1f, 0.12f, -0.24f);

    // Where the free hand is while cooking a plasma grenade, in the gun's space: drawn back and up off
    // the gun, ready to throw, shaking a little more as the fuse runs down
    private Vector3 CookHand(float p)
    {
        Vector3 rest = localGrips[1];
        Vector3 windUp = rest + WindUp;
        Vector3 shake = Random.insideUnitSphere * (0.004f * p);
        return Vector3.Lerp(rest, windUp, Ease(0f, 0.06f, p)) + shake;
    }

    // The cooking grenade in the free hand: glowing in the player's colour, pulsing faster and
    // brighter as its fuse runs down, like a thrown one
    private void UpdateHeldGrenade(float cooking)
    {
        bool show = cooking >= 0f;
        if (heldGrenade.gameObject.activeSelf != show) heldGrenade.gameObject.SetActive(show);
        if (!show) return;

        float frequency = Mathf.Lerp(4f, 16f, cooking * cooking);
        float pulse = 0.5f + 0.5f * Mathf.Sin((ReplayClock != null ? ReplayClock.Time : Time.time) * frequency * Mathf.PI * 2f);
        Color glow = Color.Lerp(color, Color.white, 0.25f + 0.35f * cooking);
        Paint(heldGrenadeRenderer, glow, glow * (3f * (0.75f + 0.5f * pulse) * (1f + cooking)));
        heldGrenade.localScale = Vector3.one * (1f + 0.25f * cooking * cooking + 0.08f * pulse);
    }

    // Where the free hand is while throwing a plasma grenade, in the gun's space: a lunge forward
    // and up, which the grenade leaves from (PlasmaGrenade.LeaveHand), then back to the gun
    private Vector3 ThrowHand(float p)
    {
        Vector3 rest = localGrips[1];
        Vector3 reach = rest + new Vector3(-0.12f, 0.12f, 0.45f);
        // Straight on from where it was held back, fastest as the grenade goes
        if (p < 0.35f) return Vector3.Lerp(rest + WindUp, reach, Ease(0f, 0.22f, p));
        return Vector3.Lerp(reach, rest, Ease(0.35f, 1f, p));
    }

    // Where the held grenade is, for the thrown one to leave from
    internal Vector3 GrenadePoint => hands[1].TransformPoint(HandMoves.GrenadeAt);

    #region Grab animation

    public enum GrabKind { Miss = 0, Shove = 1, Snatch = 2 }
    // A swing that finds nothing, or a shove
    public const float GrabTime = 0.4f;
    // A snatch: out, back to the left of the gun with the cap, a throw that flips it, the catch, then back to the gun
    public const float SnatchTime = 1f;
    // The snatched cap's "head" size in the hand (a player's head is 1)
    private const float HeldCapScale = 0.55f;
    private float grabStart = -10f;
    private GrabKind grabKind;
    private Transform heldCap;
    // Gun Game's unarmed step: the snatch reaches and shows the cap from the eye (in the mount's space,
    // metres in the camera's frame), low left of the crosshair with room above for the toss; smaller cap
    private bool unarmed;
    private Vector3 unarmedReach, unarmedShow;
    private static readonly Vector3 UnarmedReach = new Vector3(-0.04f, -0.06f, 0.8f), UnarmedShow = new Vector3(-0.16f, -0.17f, 0.55f);
    private const float UnarmedCapScale = 0.35f, UnarmedToss = 0.3f, CapToss = 0.55f;
    // How much of the throw's own movement the hand does (HandMoves.SnatchLift): less where it is near the eye
    private float ThrowLift => GameSettings.ReducedMotion ? 0f : unarmed ? 0.5f : 1f;

    // A kill replay's hands follow the replay's clock (KillReplayView plays a grab kill with them)
    private float GrabClock => ReplayClock != null ? ReplayClock.Time : Time.time;
    private float GrabDuration => grabKind == GrabKind.Snatch ? SnatchTime : GrabTime;

    // How far through the grab under way the hand is (0 to 1), or -1
    private float GrabProgress()
    {
        float t = GrabClock - grabStart;
        return t < GrabDuration ? t / GrabDuration : -1f;
    }

    // A grab (Weapon.Snatch). restart starts the swing again; otherwise a swing already under way (the
    // grabber's own, predicted) just takes on the outcome the host decided. A snatch puts the taken
    // cap (hat, in its owner's colour) in the hand.
    // tick: the one it was made on, which picks the variation.
    public void Grab(GrabKind kind, bool restart, int hat, Color capColor, int tick)
    {
        bool begins = restart || kind != grabKind || GrabProgress() < 0f;
        if (begins) PickGrab(kind, hat, tick);
        if (restart || GrabProgress() < 0f) grabStart = GrabClock;
        // A new swing, or the host's verdict on one under way: blend from where the fingers are
        if (restart || kind != grabKind) acts[1] = Act.Rest;
        grabKind = kind;
        if (kind != GrabKind.Snatch || hands == null) return;

        if (heldCap != null) Destroy(heldCap.gameObject);
        heldCap = new GameObject("Snatched Cap").transform;
        heldCap.SetParent(hands[1], false);
        // Built at its held size: Attach sizes the hat to its head and cancels the head's scale (by
        // dividing by it), so it must not be built at 0. It pops in from 0 afterwards (UpdateHeldCap).
        heldCap.localScale = Vector3.one * HeldCapScale;
        PlayerCap.Attach(heldCap, capColor, false, hat);
        MeasureCapHold();
        if (snatchVariant == HandVariants.Snatch.Golden) LightSparks();
        heldCap.localScale = Vector3.zero;
        int layer = shells[1].gameObject.layer;
        foreach (Transform t in heldCap.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = layer;
            Collider c = t.GetComponent<Collider>();
            if (c != null) Destroy(c);
            Renderer r = t.GetComponent<Renderer>();
            if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    // Snatch timeline, as fractions of SnatchTime
    // When the reaching hand gets to the snatched cap (seconds after the grab starts)
    public const float SnatchReach = SnatchOut * SnatchTime;
    private const float SnatchOut = HandMoves.SnatchOut, SnatchHold = HandMoves.SnatchHold, SnatchBack = HandMoves.SnatchBack;

    // The snatched cap: pops in at the fingertips that pinch its edge, is pulled in over the hand, thrown up and
    // caught after one flip, then shrinks away as the hand goes back to the gun
    private void UpdateHeldCap()
    {
        if (heldCap == null) return;
        float p = GrabClock - grabStart;
        p = grabKind == GrabKind.Snatch ? p / SnatchTime : 1f;
        if (p >= 1f || (player != null && player.IsDead))
        {
            Destroy(heldCap.gameObject);
            heldCap = null;
            return;
        }
        // In the hand once it gets to the cap, not on the way out
        float grow = Mathf.SmoothStep(0f, 1f, (p - SnatchOut * 0.8f) / 0.08f);
        float shrink = 1f - HandMoves.CapGone(p, snatchVariant);
        float size = HeldScale * grow * shrink;
        heldCap.localScale = Vector3.one * size;
        // Until the flip its held edge stays between the fingers, however big it has grown and wherever they are
        float toss = GameSettings.ReducedMotion ? 0.15f : unarmed ? UnarmedToss : CapToss;
        heldCap.localPosition = HandMoves.CapAt(p, CapRest, capHold * HeldScale, size / HeldScale, toss, ThrowLift, snatchVariant, capTop * HeldScale);
        heldCap.localRotation = HandMoves.CapTurn(p, snatchVariant, capHoldAngle);
        UpdateSparks(p);
    }

    // Put away (a replay's shelved gun, a borrowed menu model): nothing left in the hand, and no pose to blend from
    private void OnDisable()
    {
        placed = posed = false;
        CelebrateProgress = gestureStart = -1f;
        lastReload = lastCook = lastSwitch = -1f;
        still = 0f;
        grabStart = -10f;
        if (heldCap != null) Destroy(heldCap.gameObject);
        heldCap = null;
        if (heldGrenade != null) heldGrenade.gameObject.SetActive(false);
        if (cell != null) cell.gameObject.SetActive(false);
    }

    // Where the free hand is during a grab, in the gun's space. A shove punches straight ahead and snaps
    // back; a miss reaches out and closes on air; a snatch reaches out, pulls the cap back to the left of
    // the gun (well clear of it, low on the left of the screen), holds it there for the flip, then returns.
    private Vector3 GrabHand(float p)
    {
        Vector3 rest = localGrips[1];
        if (grabKind == GrabKind.Shove)
        {
            Vector3 punch = rest + new Vector3(-0.06f, 0.02f, 0.7f);
            // Speeds up all the way into the blow, stops dead for a moment, and snaps back
            float thrust = Mathf.Clamp01(p / HandMoves.ShoveOut);
            if (p < HandMoves.ShoveHold) return Vector3.Lerp(rest, punch, thrust * thrust) + HandMoves.ShoveShift(p, shoveVariant);
            return Vector3.Lerp(punch, rest, Ease(HandMoves.ShoveHold, HandMoves.ShoveBack, p));
        }
        Vector3 reach = unarmed ? unarmedReach : rest + new Vector3(-0.14f, 0.2f, 0.65f);
        if (grabKind != GrabKind.Snatch)
        {
            if (p < HandMoves.MissOut) return Vector3.Lerp(rest, reach, Ease(0f, HandMoves.MissOut, p));
            return Vector3.Lerp(reach, rest, Ease(HandMoves.MissOut + 0.12f, 1f, p));
        }
        // Well down and left of the crosshair, about 28% across the screen and 75% down (1 m to the
        // side at the hand's depth is about a quarter of the screen's width)
        // (unarmed: from the eye instead, low left of the crosshair)
        Vector3 show = unarmed ? unarmedShow : rest + new Vector3(-1.28f, -0.26f, 0f);
        if (p < SnatchOut) return Vector3.Lerp(rest, reach, Ease(0f, SnatchOut, p));
        if (p < SnatchHold)
        {
            float pull = Ease(SnatchOut, SnatchHold, p);
            Vector3 arc = Vector3.up * ((unarmed ? 0.04f : 0.12f) * Mathf.Sin(Mathf.PI * pull));
            return Vector3.Lerp(reach, show, pull) + arc;
        }
        // Winds up, throws the cap, and dips as it catches it
        show += Vector3.up * (ThrowLift * HandMoves.SnatchLift(p, snatchVariant));
        if (p < SnatchBack) return show + Vector3.up * (Mathf.Sin((p - SnatchHold) * 9f) * 0.008f);
        return Vector3.Lerp(show, rest, Ease(SnatchBack, 1f, p));
    }

    // The empty fists, from the eye: apart, down and ahead (metres, in the camera's frame)
    private const float FistSpread = 0.14f, FistDrop = 0.2f, FistDepth = 0.5f;
    private static bool eyeKnown;
    private static Vector3 eyeFromMount;

    // Where the camera is, in the gun mount's space (Weapon.weaponParent; the replay mounts its guns the same way)
    private static Vector3 EyeFromMount()
    {
        if (eyeKnown) return eyeFromMount;
        eyeKnown = true;
        GameObject prefab = Resources.Load<GameObject>("Player");
        Player template = prefab != null ? prefab.GetComponent<Player>() : null;
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        if (template != null && template.normalCam != null && weapon != null && weapon.weaponParent != null)
            eyeFromMount = weapon.weaponParent.InverseTransformPoint(template.normalCam.transform.position);
        return eyeFromMount;
    }

    // A replay drone on the unarmed step: everything of the gun's but the hands (and the cap they hold) stops drawing
    private readonly List<Renderer> replayGunRenderers = new List<Renderer>();
    private void HideReplayGun(GameObject gun)
    {
        gun.GetComponentsInChildren(true, replayGunRenderers);
        foreach (Renderer r in replayGunRenderers) if (!r.transform.IsChildOf(transform)) r.forceRenderingOff = true;
        replayGunRenderers.Clear();
    }

    #endregion

    // How far out the free hand swings on its way to the tap
    private const float TapArc = 0.2f;

    // Where the free hand is during a reload, in the gun's space
    private Vector3 ReloadHand(float p) => SwapHand(HandMoves.SwapTime(p, reloadVariant)) + HandMoves.ReloadShift(p, reloadVariant);

    private Vector3 SwapHand(float p)
    {
        Vector3 rest = localGrips[1];
        Vector3 atSlot = slot + Vector3.down * (Size * 0.5f + 0.02f);
        Vector3 pulled = atSlot + new Vector3(0f, -0.2f, -0.04f);
        Vector3 fetch = atSlot + new Vector3(-0.1f, -0.28f, 0.02f);
        Vector3 tapTop = top + Vector3.up * 0.02f;

        if (p < ReachSlot) return Vector3.Lerp(rest, atSlot, Ease(0f, ReachSlot, p));
        if (p < PulledOut) return Vector3.Lerp(atSlot, pulled, Ease(ReachSlot, PulledOut, p));
        if (p < Fetched) return Vector3.Lerp(pulled, fetch, Ease(PulledOut, Fetched, p));
        // Align below the socket before the final straight push.
        const float aligned = Inserted - .045f;
        Vector3 guide = atSlot + Vector3.down * .12f;
        if (p < aligned) return Vector3.Lerp(fetch, guide, Ease(Fetched, aligned, p));
        if (p < Inserted) return Vector3.Lerp(guide, atSlot, Ease(aligned, Inserted, p));
        if (p < Back) return Vector3.Lerp(atSlot, rest, Ease(Inserted + 0.04f, Back, p));
        // Round the gun's left side to its top and back, not through it
        float over = p < Tap ? Ease(Back, Tap, p) : 1f - Ease(Tap, 1f, p);
        return Vector3.Lerp(rest, tapTop, over) + Vector3.left * (TapArc * Mathf.Sin(Mathf.PI * over));
    }

    // The energy cell: dim and spent coming out, then flicked away; bright and fresh going in
    private void UpdateCell(float p)
    {
        bool visible = p >= ReachSlot && p < Inserted;
        float actual = p;
        p = HandMoves.SwapTime(p, reloadVariant);
        if (cell.gameObject.activeSelf != visible) cell.gameObject.SetActive(visible);
        if (!visible) return;

        Transform hand = hands[1];
        // Held upright in the hand, poking up out of it towards the slot
        Vector3 held = hand.position + hand.up * (Size * 0.5f + 0.03f);
        float scale = 1f;
        bool spent = p < Fetched;

        cell.rotation = hand.rotation;
        if (p < Flick) cell.position = held;
        else if (spent)
        {
            // Derive release from the authored pose. There may be no preceding sample,
            // e.g. on a slow frame or when a killcam starts during ejection.
            float seconds = weapon != null ? weapon.CellSwapTime : ReplayClock != null ? ReplayClock.CellSwapTime : 1.5f;
            float t = (p - Flick) * seconds;
            Vector3 origin = gunDesign.TransformPoint(SwapHand(Flick)) + hand.up * (Size * .5f + .03f);
            bool flicked = reloadVariant == HandVariants.Reload.Flick;
            Vector3 velocity = flicked ? -hand.right * 3.2f + hand.up * .7f : -hand.right * 1.2f + Vector3.down * .4f + hand.forward * .3f;
            bool reduced = GameSettings.ReducedMotion;
            cell.position = origin + (velocity * t + Vector3.down * (4.9f * t * t)) * (reduced ? .35f : 1f);
            if (!reduced) cell.rotation *= Quaternion.Euler(flicked ? 0f : t * 900f, 0f, t * (flicked ? 2400f : 400f));
            scale = 1f - Ease(Flick, Fetched, p);
        }
        else
        {
            // Hand off to GunModel's core on exactly the frame it becomes visible.
            scale = Ease(Fetched, Fetched + .025f, p);
            float push = Ease(Inserted - .04f, Inserted, p);
            Vector3 inSlot = gunDesign.TransformPoint(slot + Vector3.up * (GunDesign.CoreDiameter * .5f + .03f));
            HandMoves.CellTrick(actual, reloadVariant, out Vector3 trick, out Quaternion turned);
            cell.position = Vector3.Lerp(held + hand.rotation * trick, inSlot, push);
            cell.rotation *= turned;
        }

        cell.localScale = Vector3.one * Mathf.Max(0.001f, scale);
        Color c = spent ? Color.Lerp(color, Color.black, 0.6f) : color;
        Paint(cellRenderer, c, spent ? c * 0.4f : c * CellGlow);
    }

    #endregion
}
