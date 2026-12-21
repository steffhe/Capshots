using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Containment only. Gameplay state is host-owned; props and emitters are cosmetic.
public partial class Manager
{
    private sealed class FacilityConsole
    {
        public int door;
        public Vector3 position;
        public GameObject root;
        public Transform rotor;
        public Renderer light;
        public TMPro.TextMeshPro status;
        public string shownStatus;
        // What the status line and the light last showed, so they're only rebuilt when they change
        public int stateKey = -1;
        public string stateText;
        public Color litColor;
        public bool lit;
        public bool wasActive;
        public float activatedAt;
        public LineRenderer field;
        public Transform movingPart;
        public Vector3 movingRest;
        public float lastPulseAt;
        public Vector3 lastDestination;
    }
    [Networked, Capacity(FacilityRules.UtilityCount)] private NetworkArray<int> FacilityActive => default;
    [Networked, Capacity(FacilityRules.UtilityCount)] private NetworkArray<int> FacilityCooldown => default;
    [Networked] private byte FacilityContractsDone { get; set; }
    [Networked] private byte FacilityContractActive { get; set; }
    [Networked] private int FacilityContractProgress { get; set; }
    [Networked] private int FacilityContractTime { get; set; }
    [Networked] private int FacilityContractKills { get; set; }
    [Networked] private int FacilityContractReinforcements { get; set; }
    [Networked] private int FacilityContractSpawnDelay { get; set; }
    private Vector3 RecoveryPickup;
    private const int ContractAction = 16;
    private int promptFacility = -1;
    private readonly List<FacilityConsole> facilityUtilities = new List<FacilityConsole>();
    private readonly List<FacilityConsole> facilityContracts = new List<FacilityConsole>();
    private readonly Dictionary<PlayerRef, byte> facilityRequests = new Dictionary<PlayerRef, byte>();
    private readonly List<InfectedDrone> facilityDamageTargets = new List<InfectedDrone>();
    private MaterialPropertyBlock facilityBlock;
    // Host-only ownership; intentionally reset after migration rather than credit a reused actor ID.
    private readonly PlayerRef[] facilityOwners = new PlayerRef[FacilityRules.UtilityCount];

    // Authoring anchors based on the existing generated facility. No solid geometry is added.
    internal void BuildFacilitySystems(Transform parent, List<OfficeMapData.FacilityAnchor> anchors)
    {
        facilityUtilities.Clear(); facilityContracts.Clear(); facilityRequests.Clear();
        if (!HasQuest) return;
        var utilities = anchors.FindAll(a => a.kind == "utility");
        var contracts = anchors.FindAll(a => a.kind == "contract");
        var pickups = anchors.FindAll(a => a.kind == "pickup");
        if (utilities.Count != FacilityRules.UtilityCount || contracts.Count != FacilityRules.ContractCount || pickups.Count != 1)
        {
            Debug.LogWarning("Outbreak: incomplete optional facility anchors; utilities and contracts disabled.");
            return;
        }
        utilities.Sort((a, b) => a.id.CompareTo(b.id));
        contracts.Sort((a, b) => a.id.CompareTo(b.id));
        foreach (var a in utilities) AddFacility(parent, a.door, a.position, a.id);
        foreach (var a in contracts) AddFacility(parent, a.door, a.position, ContractAction + a.id);
        RecoveryPickup = pickups[0].position;
    }

    // A console, contract, archive or relay can be used once its room's door is open or the squad can
    // walk into that room another way (HudRules.FacilityRoomOpen)
    private bool FacilityAccessible(int door) => HudRules.FacilityRoomOpen(door, OpenDoors);

    private void AddFacility(Transform parent, int door, Vector3 position, int action)
    {
        var root = new GameObject(FacilityActionLabel(action));
        root.transform.SetParent(parent, false); root.transform.position = position;
        Material metal = GunParts.MaterialOf(GunDesign.Finish.Graphite);
        Material alloy = GunParts.MaterialOf(GunDesign.Finish.Gunmetal);
        GameObject Part(Transform p, string name, Vector3 offset, Vector3 size, Material material, PrimitiveType shape = PrimitiveType.Cube)
        {
            var part = GameObject.CreatePrimitive(shape);
            part.name = name; part.transform.SetParent(p, false); part.transform.localPosition = offset;
            part.transform.localScale = size; part.GetComponent<Collider>().enabled = false;
            var renderer = part.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part;
        }
        // Layered mechanical base, shared finishes and low-cost primitive silhouettes.
        Part(root.transform, "Foot", Vector3.up * 0.065f, new Vector3(1.28f, 0.065f, 1.28f), metal, PrimitiveType.Cylinder);
        Part(root.transform, "Base armour", Vector3.up * 0.17f, new Vector3(1.08f, 0.07f, 1.08f), alloy, PrimitiveType.Cylinder);
        Part(root.transform, "Column", Vector3.up * 0.58f, new Vector3(0.55f, 0.39f, 0.55f), metal, PrimitiveType.Cylinder);
        Part(root.transform, "Neck", Vector3.up * 0.95f, new Vector3(0.76f, 0.06f, 0.76f), alloy, PrimitiveType.Cylinder);
        for (int side = -1; side <= 1; side += 2)
        {
            Part(root.transform, "Armoured support", new Vector3(side * 0.32f, 0.58f, 0f), new Vector3(0.14f, 0.65f, 0.40f), alloy);
            Part(root.transform, "Inset vent", new Vector3(side * 0.28f, 0.45f, 0.26f), new Vector3(0.14f, 0.28f, 0.045f), metal);
        }
        Transform rotor = new GameObject("Emitter").transform;
        rotor.SetParent(root.transform, false); rotor.localPosition = Vector3.up * 1.15f;
        Part(rotor, "Frame", Vector3.zero, new Vector3(0.85f, 0.22f, 0.5f), metal);
        Part(rotor, "Machined collar", Vector3.down * 0.12f, new Vector3(0.72f, 0.045f, 0.72f), alloy, PrimitiveType.Cylinder);
        Renderer light = Part(rotor, "Status", Vector3.up * 0.16f, new Vector3(0.52f, 0.1f, 0.3f), DroneBody.GlowMaterial).GetComponent<Renderer>();
        Transform movingPart = null;
        if (action == (int)FacilityUtility.Turret)
        {
            movingPart = new GameObject("Turret barrel assembly").transform;
            movingPart.SetParent(rotor, false);
            movingPart.localPosition = new Vector3(0f, 0f, 0.55f);
            Part(movingPart, "Breech", new Vector3(0f, 0f, -0.22f), new Vector3(0.58f, 0.26f, 0.34f), metal);
            for (int side = -1; side <= 1; side += 2)
            {
                Part(movingPart, "Barrel jacket", new Vector3(side * 0.17f, 0f, 0.08f), new Vector3(0.19f, 0.22f, 0.68f), alloy);
                Part(movingPart, "Muzzle", new Vector3(side * 0.17f, 0f, 0.43f), new Vector3(0.23f, 0.25f, 0.15f), metal);
            }
            Part(rotor, "Turret sight", new Vector3(0f, 0.18f, 0.5f), new Vector3(0.12f, 0.08f, 0.5f), DroneBody.GlowMaterial);
        }
        else if (action == (int)FacilityUtility.Scanner)
        {
            Part(rotor, "Scanner antenna", new Vector3(0f, 0.35f, 0f), new Vector3(1.1f, 0.1f, 0.15f), metal);
            Part(rotor, "Receiver", new Vector3(0f, 0.22f, 0f), new Vector3(0.14f, 0.5f, 0.14f), metal);
            for (int side = -1; side <= 1; side += 2)
                Part(rotor, "Array panel", new Vector3(side * 0.39f, 0.37f, 0f), new Vector3(0.29f, 0.29f, 0.09f), alloy).transform.localRotation = Quaternion.Euler(0f, side * 18f, 0f);
        }
        else if (action == (int)FacilityUtility.Crusher)
        {
            for (int side = -1; side <= 1; side += 2)
                Part(rotor, "Crusher frame", new Vector3(side * 0.6f, 0.4f, 0f), new Vector3(0.18f, 0.9f, 0.65f), metal);
            movingPart = Part(rotor, "Hydraulic ram", Vector3.up * 0.6f, new Vector3(1.1f, 0.25f, 0.72f), metal).transform;
        }
        else if (action == (int)FacilityUtility.Discharge)
        {
            for (int side = -1; side <= 1; side += 2)
                Part(rotor, "Power arm", new Vector3(side * 0.5f, 0.22f, 0f), new Vector3(0.2f, 0.55f, 0.4f), metal);
        }
        else if (action == (int)FacilityUtility.Repair)
        {
            Part(rotor, "Repair cross horizontal", Vector3.up * 0.38f, new Vector3(0.68f, 0.13f, 0.15f), DroneBody.GlowMaterial);
            Part(rotor, "Repair cross vertical", Vector3.up * 0.38f, new Vector3(0.15f, 0.55f, 0.15f), DroneBody.GlowMaterial);
        }
        else if (action == (int)FacilityUtility.Decoy)
        {
            movingPart = Part(rotor, "Decoy signal", Vector3.up * 0.6f, new Vector3(0.45f, 0.45f, 0.45f), DroneBody.GlowMaterial).transform;
            movingPart.gameObject.SetActive(false);
        }
        else if (action == (int)FacilityUtility.Decontamination || action == (int)FacilityUtility.Cleanse)
        {
            Part(rotor, "Filter chamber", Vector3.up * 0.31f, new Vector3(0.48f, 0.19f, 0.48f), alloy, PrimitiveType.Cylinder);
            for (int i = 0; i < 4; i++)
            {
                float angle = i * Mathf.PI * 0.5f;
                Part(rotor, "Filter vane", new Vector3(Mathf.Cos(angle) * 0.30f, 0.34f, Mathf.Sin(angle) * 0.30f), new Vector3(0.15f, 0.36f, 0.15f), metal);
            }
            Part(rotor, "Filter cap", Vector3.up * 0.53f, new Vector3(0.58f, 0.045f, 0.58f), alloy, PrimitiveType.Cylinder);
        }
        else
        {
            Part(rotor, "Terminal screen frame", new Vector3(0f, 0.30f, 0f), new Vector3(0.72f, 0.35f, 0.28f), alloy);
            Part(rotor, "Terminal control surface", new Vector3(0f, 0.30f, -0.15f), new Vector3(0.53f, 0.21f, 0.035f), metal);
        }
        LineRenderer field = null;
        if (action < FacilityRules.UtilityCount && action != (int)FacilityUtility.Repair && action != (int)FacilityUtility.Turret)
        {
            var ring = new GameObject("Active field boundary");
            ring.transform.SetParent(root.transform, false);
            field = ring.AddComponent<LineRenderer>();
            field.useWorldSpace = false;
            field.sharedMaterial = DroneBody.GlowMaterial;
            field.loop = true; field.positionCount = 48; field.widthMultiplier = 0.045f;
            field.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            field.receiveShadows = false;
            float radius = FacilityRules.Radius((FacilityUtility)action);
            for (int i = 0; i < field.positionCount; i++)
            {
                float angle = 2f * Mathf.PI * i / field.positionCount;
                field.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, 0.08f, Mathf.Sin(angle) * radius));
            }
            field.enabled = false;
        }
        (action >= ContractAction ? facilityContracts : facilityUtilities).Add(new FacilityConsole { door = door, position = position, root = root, rotor = rotor, light = light, field = field, movingPart = movingPart, movingRest = movingPart != null ? movingPart.localPosition : Vector3.zero, lastPulseAt = -100f });
        // Permanent, readable machine identification. Existing interaction prompts remain authoritative.
        for (int side = -1; side <= 1; side += 2)
        {
            var plaque = new GameObject("Utility identification");
            plaque.transform.SetParent(root.transform, false);
            plaque.transform.localPosition = new Vector3(0f, 1.65f, side * 0.4f);
            plaque.transform.localRotation = Quaternion.Euler(0f, side > 0 ? 180f : 0f, 0f);
            var label = plaque.AddComponent<TMPro.TextMeshPro>();
            UITheme.SetWorldFont(label);
            label.text = action >= ContractAction ? FacilityRules.ContractName(action - ContractAction) : FacilityRules.Name((FacilityUtility)action);
            label.alignment = TMPro.TextAlignmentOptions.Center;
            label.color = new Color(0.82f, 0.9f, 0.95f);
            label.rectTransform.sizeDelta = new Vector2(1.8f, 0.45f);
            label.enableAutoSizing = true; label.fontSizeMin = 1.2f; label.fontSizeMax = 2.8f;
        }
        var statusObject = new GameObject("Machine status");
        statusObject.transform.SetParent(root.transform, false);
        statusObject.transform.localPosition = new Vector3(0f, 1.33f, -0.43f);
        var status = statusObject.AddComponent<TMPro.TextMeshPro>();
        UITheme.SetWorldFont(status);
        status.alignment = TMPro.TextAlignmentOptions.Center;
        status.rectTransform.sizeDelta = new Vector2(1.9f, 0.30f);
        status.enableAutoSizing = true; status.fontSizeMin = 1.0f; status.fontSizeMax = 2.0f;
        var list = action >= ContractAction ? facilityContracts : facilityUtilities;
        list[list.Count - 1].status = status;
        root.SetActive(false);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_FacilityInteract(byte action, RpcInfo info = default)
    {
        if (!HasQuest || !CoopPurchasesOpen || CoopMigrationPaused) return;
        PlayerRef actor = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (actor.IsRealPlayer && !IsBotActor(actor.PlayerId)) facilityRequests[actor] = action;
    }

    private void TickFacilitySystems()
    {
        if (!HasStateAuthority || !Runner.IsForward || !HasQuest || !CoopPurchasesOpen || CoopMigrationPaused)
        { facilityRequests.Clear(); return; }
        foreach (var request in facilityRequests)
        {
            int action = request.Value;
            if (action >= ContractAction)
            {
                int i = action - ContractAction;
                if (!PowerRestored || !CoopCombatActive || i >= facilityContracts.Count || !FacilityRules.ContractAvailable(FacilityContractsDone, FacilityContractActive, i)) continue;
                if (i == (int)FacilityContract.Recovery && !FacilityAccessible(4)) continue;
                var console = facilityContracts[i];
                if (!FacilityAccessible(console.door) || !PlayerNearObjective(request.Key, console.position, FacilityRules.Reach + CoopRules.ReachSlack)) continue;
                FacilityContractActive = (byte)(i + 1);
                FacilityContractProgress = 0; FacilityContractKills = 0;
                FacilityContractReinforcements = i == (int)FacilityContract.Lockdown ? 8 : 0;
                FacilityContractSpawnDelay = 0;
                FacilityContractTime = TicksFor(i == (int)FacilityContract.Recovery ? FacilityRules.RecoveryTimeout : FacilityRules.ContractTimeout);
                RPC_FacilityNotice((byte)action, 0); continue;
            }
            if (action >= facilityUtilities.Count || !Stats.TryGet(request.Key, out PlayerStats stats)) continue;
            var utility = facilityUtilities[action]; FacilityUtility kind = (FacilityUtility)action;
            if (!FacilityAccessible(utility.door) || !PlayerNearObjective(request.Key, utility.position, FacilityRules.Reach + CoopRules.ReachSlack)) continue;
            if (!FacilityRules.CanActivate(stats.Scrap, kind, PowerRestored, CoopCombatActive, FacilityActive[action], FacilityCooldown[action])) continue;
            Player caller = Player.FindPlayer(request.Key);
            if (kind == FacilityUtility.Repair && (caller == null || !RepairSquad(utility.position, false))) continue;
            int price = FacilityRules.Cost(kind);
            stats.Scrap -= price; stats.ScrapSpent += price; Stats.Set(request.Key, stats);
            LedgerSpend(request.Key, ScrapSink.Console, price);
            FacilityActive.Set(action, TicksFor(FacilityRules.Duration(kind)));
            facilityOwners[action] = request.Key;
            if (kind == FacilityUtility.Repair) RepairSquad(utility.position, true);
            RPC_FacilityNotice((byte)action, 0);
        }
        facilityRequests.Clear();
        for (int i = 0; i < facilityUtilities.Count; i++)
        {
            int active = FacilityActive[i], cooldown = FacilityCooldown[i];
            if (active > 0)
            {
                // What was paid for only runs down in combat (the repair's one second anywhere)
                if (!CoopCombatActive && i != (int)FacilityUtility.Repair) continue;
                FacilityActive.Set(i, active - 1);
                if (active == 1) FacilityCooldown.Set(i, TicksFor(FacilityRules.Cooldown((FacilityUtility)i)));
                if (CoopCombatActive && active % TicksFor(1f) == 0) FacilityPulse(i);
            }
            else if (cooldown > 0) FacilityCooldown.Set(i, cooldown - 1);
        }
        TickFacilityContract();
    }

    private bool RepairSquad(Vector3 center, bool apply)
    {
        bool useful = false;
        foreach (Player survivor in Player.All)
        {
            if (survivor == null || survivor.Object == null || !survivor.Object.IsValid || survivor.IsDead || survivor.IsDowned
                || survivor.Health >= survivor.MaxHealthNow || !NearObjective(survivor.transform.position, center, FacilityRules.Radius(FacilityUtility.Repair))
                || Physics.Linecast(center + Vector3.up, survivor.transform.position, Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
            useful = true;
            if (apply && HasStateAuthority && Runner.IsForward)
                survivor.Health = FacilityRules.RepairedHealth(survivor.Health, survivor.MaxHealthNow);
        }
        return useful;
    }

    private void FacilityPulse(int index)
    {
        FacilityUtility kind = (FacilityUtility)index;
        int damage = FacilityRules.Damage(kind);
        if (damage <= 0) return;
        Vector3 point = facilityUtilities[index].position;
        PlayerRef owner = facilityOwners[index];
        if (!owner.IsRealPlayer || !Stats.ContainsKey(owner)) owner = PlayerRef.None;
        facilityDamageTargets.Clear();
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead || enemy.QuestBoss || enemy.Kind == InfectedKind.EnergyNode || !NearObjective(enemy.transform.position, point, FacilityRules.Radius(kind))) continue;
            if (Physics.Linecast(point + Vector3.up * 1.2f, enemy.transform.position + Vector3.up, Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
            facilityDamageTargets.Add(enemy);
        }
        if (kind == FacilityUtility.Turret)
        {
            InfectedDrone nearest = null; float best = float.MaxValue;
            foreach (var enemy in facilityDamageTargets)
            { float d = (enemy.transform.position - point).sqrMagnitude; if (d < best) { best = d; nearest = enemy; } }
            if (nearest != null)
            {
                Vector3 destination = nearest.transform.position + Vector3.up;
                nearest.TakeDamage(damage, owner, FacilityRules.Name(kind), false);
                RPC_FacilityPulse((byte)index, destination);
            }
        }
        else
        {
            int hits = 0;
            foreach (var enemy in facilityDamageTargets)
            {
                if (enemy == null || enemy.IsDead || hits >= FacilityRules.PulseTargets(kind)) continue;
                enemy.TakeDamage(damage, owner, FacilityRules.Name(kind), false); hits++;
            }
            if (hits > 0) RPC_FacilityPulse((byte)index, point);
        }
        facilityDamageTargets.Clear();
    }

    private bool InFacilityField(FacilityUtility kind, Vector3 position)
    {
        int i = (int)kind;
        return HasQuest && i < facilityUtilities.Count && FacilityActive[i] > 0 && NearObjective(position, facilityUtilities[i].position, FacilityRules.Radius(kind));
    }
    internal bool FacilitySuppressesShield(Vector3 position) => InFacilityField(FacilityUtility.Decontamination, position);
    internal bool FacilitySlowsInfected(Vector3 position) => InFacilityField(FacilityUtility.Cleanse, position);
    private bool FacilityScannerDetects(Vector3 position) => InFacilityField(FacilityUtility.Scanner, position);
    internal bool TryFacilityDecoy(Vector3 from, out Vector3 destination)
    {
        destination = default;
        if (!InFacilityField(FacilityUtility.Decoy, from)) return false;
        destination = facilityUtilities[(int)FacilityUtility.Decoy].position; return true;
    }

    private string FacilityContractStatus()
    {
        if (FacilityContractActive == 0) return "";
        int i = FacilityContractActive - 1;
        int time = Mathf.CeilToInt(Mathf.Max(0, FacilityContractTime) * Runner.DeltaTime);
        if (i == (int)FacilityContract.Recovery)
            return (FacilityContractProgress == 0 ? "RECOVER LAB EQUIPMENT" : "RETURN TO ENGINEERING") + " / " + time + "s";
        int hold = Mathf.CeilToInt(Mathf.Max(0, FacilityRules.ContractSeconds - FacilityContractProgress * Runner.DeltaTime));
        return FacilityRules.ContractName(i) + " / HOLD " + hold + "s" + (i == (int)FacilityContract.Lockdown ? " / " + FacilityContractKills + "/" + FacilityRules.LockdownKills : "") + " / " + time + "s LEFT";
    }

    private bool TryFacilityContractObjective(out Vector3 position)
    {
        position = default;
        if (FacilityContractActive == 0 || FacilityContractActive > facilityContracts.Count) return false;
        int i = FacilityContractActive - 1;
        position = i == (int)FacilityContract.Recovery && FacilityContractProgress == 0 ? RecoveryPickup : facilityContracts[i].position;
        return true;
    }

    private void FacilityContractKill(InfectedKind kind, Vector3 position)
    {
        if (FacilityContractActive != (int)FacilityContract.Lockdown + 1 || kind == InfectedKind.EnergyNode || kind == InfectedKind.PatientZero) return;
        int i = (int)FacilityContract.Lockdown;
        if (i < facilityContracts.Count && NearObjective(position, facilityContracts[i].position, FacilityRules.ContractRadius))
            FacilityContractKills = Mathf.Min(FacilityRules.LockdownKills, FacilityContractKills + 1);
    }

    private void TickFacilityContract()
    {
        if (FacilityContractActive == 0 || !CoopCombatActive) return;
        int i = FacilityContractActive - 1;
        if (i >= facilityContracts.Count) { FacilityContractActive = 0; return; }
        FacilityContractTime--;
        Vector3 position = facilityContracts[i].position;
        bool defended = false, contested = false;
        foreach (Player body in Player.All)
            if (body != null && !body.IsDead && !body.IsDowned && !body.IsBot && NearObjective(body.transform.position, position, FacilityRules.ContractRadius)) { defended = true; break; }
        foreach (InfectedDrone enemy in InfectedDrone.All)
            if (enemy != null && !enemy.IsDead && NearObjective(enemy.transform.position, position, 4f)) { contested = true; break; }
        if (i == (int)FacilityContract.Lockdown && defended && FacilityContractReinforcements > 0)
        {
            FacilityContractSpawnDelay = Mathf.Max(0, FacilityContractSpawnDelay - 1);
            if (FacilityContractSpawnDelay == 0 && SpawnSlots(1) > 0)
            {
                FacilityContractSpawnDelay = TicksFor(4f);
                if (TryInfectedSpawn(out Vector3 entry, position) && SpawnInfected(InfectedKind.Standard, entry, InfectedRules.Health(InfectedKind.Standard, ScalingWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave)))
                    FacilityContractReinforcements--;
            }
        }
        if (i == (int)FacilityContract.Recovery)
        {
            Vector3 objective = FacilityContractProgress == 0 ? RecoveryPickup : position;
            foreach (Player body in Player.All)
            {
                if (body == null || body.IsDead || body.IsDowned || body.IsBot ||
                    !NearObjective(body.transform.position, objective, FacilityRules.RecoveryReach)) continue;
                if (FacilityContractProgress == 0 && !FacilityAccessible(4)) continue;
                FacilityContractProgress++;
                if (FacilityContractProgress == 1) RPC_FacilityNotice((byte)(ContractAction + i), 3);
                break;
            }
        }
        else FacilityContractProgress = FacilityRules.ContractProgress(FacilityContractProgress, defended, contested, true);
        if (FacilityRules.ContractSucceeded((FacilityContract)i, FacilityContractProgress, TicksFor(FacilityRules.ContractSeconds), FacilityContractKills))
        {
            FacilityContractsDone |= (byte)(1 << i); FacilityContractActive = 0; FacilityContractReinforcements = 0;
            AwardTeamScrap(FacilityRules.ContractReward, ScrapSource.Contract); RPC_FacilityNotice((byte)(ContractAction + i), 1);
        }
        else if (FacilityContractTime <= 0) { FacilityContractActive = 0; FacilityContractReinforcements = 0; RPC_FacilityNotice((byte)(ContractAction + i), 2); }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_FacilityNotice(byte action, byte result)
    {
        if (action >= ContractAction)
        {
            int i = action - ContractAction; if (i >= facilityContracts.Count) return;
            string name = FacilityRules.ContractName(i);
            // Persistent contract credit reconciles from FacilityContractsDone.
            ShowMessage(result == 1 ? name + " COMPLETE / +" + FacilityRules.ContractReward + " SCRAP EACH" :
                result == 2 ? name + " EXPIRED / RETRY LATER" : result == 3 ? "EQUIPMENT RECOVERED / RETURN TO ENGINEERING" :
                i == (int)FacilityContract.Recovery ? name + " / FIND EQUIPMENT IN THE RESEARCH LABS" :
                i == (int)FacilityContract.Lockdown ? name + " / HOLD THE AREA AND ELIMINATE 8 INFECTED" : name + " / HOLD THE AREA AND CLEAR INFECTED", PopupQueue.Kind.Urgent);
            GameSfx.PlayAt(result == 2 ? GameSfx.Alert : GameSfx.StationInstall, facilityContracts[i].position, result == 2 ? 0.06f : 0.6f, 25f); return;
        }
        if (action >= facilityUtilities.Count) return;
        ShowMessage(FacilityRules.Name((FacilityUtility)action) + " ONLINE", PopupQueue.Kind.Info);
        GameSfx.PlayAt(GameSfx.StationInstall, facilityUtilities[action].position, 0.6f, 25f);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_FacilityPulse(byte index, Vector3 destination)
    {
        if (index >= facilityUtilities.Count) return;
        var utility = facilityUtilities[index];
        utility.lastPulseAt = Time.unscaledTime;
        utility.lastDestination = destination;
        GameSfx.PlayAt(GameSfx.ArcZap, utility.position, 0.38f, 26f, index == (int)FacilityUtility.Crusher ? 0.7f : index == (int)FacilityUtility.Turret ? 1.3f : 1f);
        PlasmaBlast.Spawn(destination + Vector3.up * 0.25f, new Color(0.35f, 0.85f, 1f));
    }

    private void UpdateFacilitySystemsVisuals()
    {
        if (!HasQuest || Object == null || !Object.IsValid) return;
        facilityBlock ??= new MaterialPropertyBlock();
        void Visual(FacilityConsole c, bool active, Color color, string status)
        {
            bool visible = FacilityAccessible(c.door);
            if (c.root.activeSelf != visible) c.root.SetActive(visible);
            if (!visible) return;
            if (active && !c.wasActive) c.activatedAt = Time.unscaledTime;
            c.wasActive = active;
            float elapsed = Time.unscaledTime - c.activatedAt;
            float angle = active && HudFeedback.DecorativeMotion && GameSettings.HudAnimations
                ? Mathf.Max(0f, elapsed - 0.4f * (1f - Mathf.Exp(-elapsed / 0.4f))) * 75f : 0f;
            c.rotor.localRotation = Quaternion.Euler(0f, angle, 0f);
            if (c.status != null)
            {
                if (c.shownStatus != status) { c.shownStatus = status; c.status.text = status; }
                if (c.status.color != color) c.status.color = color;
            }
            if (c.field != null && c.field.enabled != active) c.field.enabled = active;
            if (c.lit && c.litColor == color) return;
            c.lit = true; c.litColor = color;
            facilityBlock.SetColor("_BaseColor", color); facilityBlock.SetColor("_Color", color);
            facilityBlock.SetColor("_EmissionColor", color * 2f); c.light.SetPropertyBlock(facilityBlock);
        }
        for (int i = 0; i < facilityUtilities.Count; i++)
        {
            var utility = facilityUtilities[i];
            bool active = FacilityActive[i] > 0;
            int cooldown = FacilityCooldown[i];
            int seconds = Mathf.CeilToInt((active ? FacilityActive[i] : cooldown) * Runner.DeltaTime);
            int key = (!PowerRestored ? 0 : active ? 1 : cooldown > 0 ? 2 : 3) * 4096 + seconds;
            if (utility.stateKey != key)
            {
                utility.stateKey = key;
                utility.stateText = !PowerRestored ? "OFFLINE / POWER" : active ? $"ACTIVE {seconds}s"
                    : cooldown > 0 ? $"COOLDOWN {seconds}s" : "SYSTEM READY";
            }
            Visual(utility, active, !PowerRestored ? UITheme.Danger : active ? UITheme.HudAccent : cooldown > 0 ? UITheme.Warning : OptionalColor, utility.stateText);
            if (!utility.root.activeSelf) continue;
            float pulse = Mathf.Clamp01(1f - (Time.unscaledTime - utility.lastPulseAt) / 0.28f);
            bool motion = HudFeedback.DecorativeMotion;
            if (i == (int)FacilityUtility.Turret && pulse > 0f)
            {
                Vector3 flat = utility.lastDestination - utility.rotor.position; flat.y = 0f;
                if (flat.sqrMagnitude > 0.01f) utility.rotor.rotation = Quaternion.LookRotation(flat);
                utility.movingPart.localPosition = utility.movingRest - Vector3.forward * (motion ? 0.12f * pulse : 0f);
            }
            else if (i == (int)FacilityUtility.Crusher)
                utility.movingPart.localPosition = utility.movingRest - Vector3.up * (motion ? pulse * 0.38f : 0f);
            else if (i == (int)FacilityUtility.Decoy)
            {
                if (utility.movingPart.gameObject.activeSelf != active) utility.movingPart.gameObject.SetActive(active);
                utility.movingPart.localPosition = utility.movingRest + Vector3.up * (motion ? 0.12f * Mathf.Sin(Time.unscaledTime * 3f) : 0f);
            }
            if (i == (int)FacilityUtility.Turret && pulse <= 0f) utility.movingPart.localPosition = utility.movingRest;
        }
        for (int i = 0; i < facilityContracts.Count; i++)
        {
            bool complete = (FacilityContractsDone & (1 << i)) != 0;
            bool active = FacilityContractActive == i + 1;
            Visual(facilityContracts[i], active, complete ? OptionalColor : active ? UITheme.HudAccent : UITheme.Warning,
                complete ? "CONTRACT COMPLETE" : active ? "CONTRACT ACTIVE" : PowerRestored ? "CONTRACT AVAILABLE" : "POWER REQUIRED");
        }
    }

    private string FacilityActionLabel(int action) => action >= ContractAction ? FacilityRules.ContractName(action - ContractAction)
        : FacilityRules.Name((FacilityUtility)action) + " · " + FacilityRules.Cost((FacilityUtility)action) + " SCRAP";

    private string FacilityInteractionPrompt(Player me)
    {
        if (!HasQuest) return null;
        float nearest = float.MaxValue; int action = -1;
        void Check(List<FacilityConsole> consoles, int offset)
        {
            for (int i = 0; i < consoles.Count; i++)
            {
                var c = consoles[i];
                if (!FacilityAccessible(c.door) || !NearObjective(me.transform.position, c.position, FacilityRules.Reach)) continue;
                float d = (me.transform.position - c.position).sqrMagnitude;
                if (d < nearest) { nearest = d; action = offset + i; }
            }
        }
        Check(facilityUtilities, 0); Check(facilityContracts, ContractAction);
        if (action < 0) return null;
        string label = FacilityActionLabel(action);
        if (!PowerRestored) return label + " / RESTORE POWER";
        if (action >= ContractAction)
        {
            int i = action - ContractAction;
            if ((FacilityContractsDone & (1 << i)) != 0) return label + " / COMPLETE";
            if (FacilityContractActive == i + 1) return FacilityContractStatus();
            if (i == (int)FacilityContract.Recovery && !FacilityAccessible(4)) return label + " / OPEN RESEARCH LABS FIRST";
            if (FacilityContractActive != 0) return label + " / ANOTHER CONTRACT ACTIVE";
            if (!CoopCombatActive) return label + " / AVAILABLE IN COMBAT";
        }
        else
        {
            FacilityUtility kind = (FacilityUtility)action;
            if (FacilityActive[action] > 0) return label + " / ACTIVE";
            if (FacilityCooldown[action] > 0) return label + " / RECHARGING " + Mathf.CeilToInt(FacilityCooldown[action] * Runner.DeltaTime) + "s";
            if (kind == FacilityUtility.Repair && !RepairSquad(facilityUtilities[action].position, false)) return label + " / SQUAD HEALTH FULL OR OUT OF RANGE";
            if (!CoopCombatActive && kind != FacilityUtility.Repair) return label + " / AVAILABLE IN COMBAT";
            if (LocalScrap < FacilityRules.Cost(kind)) return label + " REQUIRED";
        }
        promptFacility = action; return InteractKey() + " " + label;
    }

    private void SaveFacilitySystems(MigrationCarry saved)
    {
        saved.facilityActive = new int[FacilityRules.UtilityCount]; saved.facilityCooldown = new int[FacilityRules.UtilityCount];
        for (int i = 0; i < FacilityRules.UtilityCount; i++)
        { saved.facilityActive[i] = FacilityActive[i]; saved.facilityCooldown[i] = FacilityCooldown[i]; }
        saved.facilityContractsDone = FacilityContractsDone; saved.facilityContractActive = FacilityContractActive;
        saved.facilityContractProgress = FacilityContractProgress; saved.facilityContractTime = FacilityContractTime;
        saved.facilityContractKills = FacilityContractKills;
        saved.facilityContractReinforcements = FacilityContractReinforcements; saved.facilityContractSpawnDelay = FacilityContractSpawnDelay;
    }
    private void RestoreFacilitySystems(MigrationCarry saved)
    {
        for (int i = 0; i < FacilityRules.UtilityCount; i++)
        {
            FacilityActive.Set(i, saved.facilityActive != null && i < saved.facilityActive.Length ? saved.facilityActive[i] : 0);
            FacilityCooldown.Set(i, saved.facilityCooldown != null && i < saved.facilityCooldown.Length ? saved.facilityCooldown[i] : 0);
        }
        System.Array.Clear(facilityOwners, 0, facilityOwners.Length);
        FacilityContractsDone = saved.facilityContractsDone; FacilityContractActive = saved.facilityContractActive;
        FacilityContractProgress = saved.facilityContractProgress; FacilityContractTime = saved.facilityContractTime;
        FacilityContractKills = saved.facilityContractKills;
        FacilityContractReinforcements = saved.facilityContractReinforcements; FacilityContractSpawnDelay = saved.facilityContractSpawnDelay;
        facilityRequests.Clear();
    }
}
