using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.AI;

// The Office map's glass walls, pane by pane. A pane cracks the first time it's shot and
// shatters the second time: it falls to the floor in pieces and leaves a gap you can walk and
// shoot through.
//
// The host decides: Weapon calls Shoot for every shot it fires, and the panes the shot passed
// through are counted on the Manager (Manager.Glass.cs), which tells every player. Each player's
// Manager then calls SetState here, so everyone sees the same broken panes, late joiners too.
//
// Panes are drawn merged into one mesh per 24 m square (one for intact glass, one for cracked
// glass and one for the frosted bands); a square is rebuilt when one of its panes changes. Shards
// are capped (MaxShards) and drawn instanced; the crack and shatter sounds are made when the map loads.
public class OfficeGlass : MonoBehaviour
{
    public static OfficeGlass Instance { get; private set; }

    public const int Intact = 0, Cracked = 1, Broken = 2;

    private const float CellSize = 24f;
    // Each one is a see-through blend; a grenade through a glass wall still leaves plenty
    private const int MaxShards = 250;
    private const int IntactDirty = 1, CrackedDirty = 2, FrostDirty = 4;
    private const int AllDirty = IntactDirty | CrackedDirty | FrostDirty;
    private static readonly Unity.Profiling.ProfilerMarker MeshUpdateMarker = new("Capshots.Glass.UpdateMeshes");
    private static readonly Unity.Profiling.ProfilerMarker ShardUpdateMarker = new("Capshots.Glass.UpdateShards");

    private class Pane
    {
        public OfficeMapData.Pane data;
        public int state;
        public Chunk chunk;
        public BoxCollider collider;
        public NavMeshObstacle obstacle;
        public int indexStart, indexCount, frostStart, frostCount;
    }

    private class Chunk
    {
        public readonly List<Pane> panes = new List<Pane>();
        public Mesh intact, cracked, frost;
        public int dirty = AllDirty;
        public int[] paneIndices, frostIndices;
        public readonly List<int> indices = new List<int>();
        public bool initialized;
    }

    private struct Shard
    {
        public Vector3 position, velocity, size, spin;
        public Quaternion rotation;
        public float age, life;
        public bool resting, active;
        public Matrix4x4 restMatrix;
    }

    private readonly List<Pane> panes = new List<Pane>();
    private readonly List<Chunk> chunks = new List<Chunk>();
    private readonly Dictionary<Collider, int> paneOfCollider = new Dictionary<Collider, int>();
    private readonly Shard[] shards = new Shard[MaxShards];
    private int shardCursor, activeShards;
    private int shatteredWithDebris;
    private int dirtyChunks;
    private struct SoundGroup
    {
        public Vector3 center;
        public int count;
        public bool shatter;
    }
    private readonly SoundGroup[] sounds = new SoundGroup[8];
    private int soundCount;
    private Material crackedMaterial;
    private readonly OfficeMap.MeshBuilder builder = new OfficeMap.MeshBuilder();
    private int glassMask;
    // Whether any pane has a frosted band
    private bool frosted;
    private float frostTile;
    private Material shardMaterial;
    private Mesh shardMesh;
    // This frame's shards, drawn together in one instanced call (a draw call each is a lot in a browser)
    private readonly Matrix4x4[] shardMatrices = new Matrix4x4[MaxShards];
    private bool instanceShards;
    private readonly Plane[] frustum = new Plane[6];
    private Material intactMaterial, frostMaterial;

    private static AudioClip crackClip, shatterClip;
    // Measured like PlayerSounds' levels (A-weighted, against the sniper shot): a shatter -3 dB, a crack -9
    private const float ShatterVolume = 0.24f, CrackVolume = 0.13f;
    private static Texture2D crackTexture;
    private static readonly RaycastHit[] hits = new RaycastHit[16];

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        foreach (Chunk chunk in chunks)
        {
            if (chunk.intact != null) Destroy(chunk.intact);
            if (chunk.cracked != null) Destroy(chunk.cracked);
            if (chunk.frost != null) Destroy(chunk.frost);
        }
        if (shardMesh != null) Destroy(shardMesh);
        if (shardMaterial != null) Destroy(shardMaterial);
        if (crackedMaterial != null) Destroy(crackedMaterial);
    }

    // frostTile: metres one repeat of the frost material's texture covers (the film is drawn with
    // world-position UVs so its pattern runs on across panes), or 0 for a plain frosted band
    public void Build(List<OfficeMapData.Pane> paneData, Material glass, Material frost, int glassLayer, float frostTile = 0f)
    {
        Instance = this;
        office = gameObject.scene.name == "Office";
        this.frostTile = frostTile;
        glassMask = 1 << glassLayer;
        intactMaterial = glass;
        frostMaterial = frost;

        // Cracked glass: the glass colour, with the cracks drawn in its texture
        Material cracked = crackedMaterial = new Material(glass) { name = "Office cracked glass" };
        Color tint = glass.HasProperty("_BaseColor") ? glass.GetColor("_BaseColor") : Color.white;
        if (cracked.HasProperty("_BaseColor")) cracked.SetColor("_BaseColor", new Color(tint.r, tint.g, tint.b, 1f));
        if (cracked.HasProperty("_BaseMap")) cracked.SetTexture("_BaseMap", CrackTexture());
        ToonLook.FollowGlass(cracked);

        shardMaterial = new Material(glass) { name = "Office glass shard" };
        instanceShards = SystemInfo.supportsInstancing;
        shardMaterial.enableInstancing = instanceShards;
        if (shardMaterial.HasProperty("_BaseColor")) shardMaterial.SetColor("_BaseColor", new Color(tint.r, tint.g, tint.b, 0.5f));
        ToonLook.FollowGlass(shardMaterial);
        // Made now, while the map loads, not on the first pane to crack or shatter mid-fight
        CrackClip();
        ShatterClip();
        GameSfx.Rolloff(45f);
        GameSfx.Rolloff(70f);

        shardMesh = ProceduralAssets.Mesh("GlassShard");
        // Own a scene-local mesh even when the source is baked, so cleanup never destroys an asset.
        shardMesh = shardMesh != null ? Instantiate(shardMesh) : GenerateShardMesh();

        Transform meshes = new GameObject("Glass") { layer = gameObject.layer }.transform;
        meshes.SetParent(transform, false);
        Transform colliders = new GameObject("Glass Colliders").transform;
        colliders.SetParent(transform, false);

        var chunkOf = new Dictionary<(int, int), Chunk>();
        for (int i = 0; i < paneData.Count && i < OfficeMapData.MaxPanes; i++)
        {
            OfficeMapData.Pane d = paneData[i];
            if (d.frostHeight > 0f) frosted = true;
            var key = (Mathf.FloorToInt(d.center.x / CellSize), Mathf.FloorToInt(d.center.z / CellSize));
            if (!chunkOf.TryGetValue(key, out Chunk chunk))
            {
                chunk = new Chunk();
                chunk.intact = NewRenderer(meshes, "Glass", glass);
                chunk.cracked = NewRenderer(meshes, "Cracked Glass", cracked);
                chunk.frost = NewRenderer(meshes, "Frosted Glass", frost);
                chunkOf[key] = chunk;
                chunks.Add(chunk);
                dirtyChunks++;
            }

            GameObject holder = new GameObject("Pane") { layer = glassLayer };
            holder.transform.SetParent(colliders, false);
            holder.transform.localPosition = d.center;
            BoxCollider collider = holder.AddComponent<BoxCollider>();
            collider.size = d.size;
            paneOfCollider[collider] = i;

            var pane = new Pane { data = d, chunk = chunk, collider = collider };
            chunk.panes.Add(pane);
            panes.Add(pane);
        }
        if (paneData.Count > OfficeMapData.MaxPanes)
        {
            Debug.LogWarning("OfficeGlass: only the first " + OfficeMapData.MaxPanes + " glass panes can break");
        }
        foreach (Chunk chunk in chunks) InitializeGeometry(chunk);
        RebuildDirty();
    }

    internal static Mesh GenerateShardMesh()
    {
        var mesh = new Mesh { name = "Glass shard" };
        var geometry = new OfficeMap.MeshBuilder();
        OfficeMap.AddBox(geometry, Vector3.zero, Vector3.one, 0f);
        geometry.Fill(mesh);
        return mesh;
    }

    private static Mesh NewRenderer(Transform parent, string name, Material material)
    {
        var go = new GameObject(name) { layer = parent.gameObject.layer };
        go.transform.SetParent(parent, false);
        var mesh = new Mesh { name = "Office " + name };
        mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return mesh;
    }

    #region Breaking

    // On the host, for each pellet: every pane between the gun and what the pellet hit (or
    // 'distance' metres) takes a hit
    public static void Shoot(Vector3 origin, Vector3 direction, float distance)
    {
        if (Instance == null || Manager.Instance == null) return;
        int count = Physics.RaycastNonAlloc(origin, direction, hits, distance, Instance.glassMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (Instance.paneOfCollider.TryGetValue(hits[i].collider, out int pane)) Manager.Instance.HitGlass(pane);
        }
    }

    // On the host, for a plasma grenade going off: every pane within 'radius' shatters
    public static void Blast(Vector3 center, float radius)
    {
        if (Instance == null || Manager.Instance == null) return;
        int count = Physics.OverlapSphereNonAlloc(center, radius, overlaps, Instance.glassMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (!Instance.paneOfCollider.TryGetValue(overlaps[i], out int pane)) continue;
            // Two hits: intact panes crack, then break
            Manager.Instance.HitGlass(pane);
            Manager.Instance.HitGlass(pane);
        }
    }
    private static readonly Collider[] overlaps = new Collider[32];

    public int PaneCount => panes.Count;
    internal int Revision { get; private set; }
    internal int PaneState(int index) => index >= 0 && index < panes.Count ? panes[index].state : Intact;
    private bool office;

    public Collider ColliderOf(int index) => index >= 0 && index < panes.Count ? panes[index].collider : null;

    // The host builds the permanent floor once. Stationary panes carve their own openings
    // in that floor, so shattering one only changes walkability beside the broken window.
    internal void PrepareNavigation()
    {
        foreach (Pane pane in panes)
        {
            if (pane.obstacle == null)
            {
                pane.obstacle = pane.collider.gameObject.AddComponent<NavMeshObstacle>();
                pane.obstacle.shape = NavMeshObstacleShape.Box;
                pane.obstacle.size = pane.collider.size;
                pane.obstacle.center = pane.collider.center;
                pane.obstacle.carving = true;
            }
            pane.obstacle.enabled = pane.state != Broken;
        }
    }

    // Whether the frosted film on an unbroken pane hides 'to' from 'from' (see OfficeMap.MountainTone).
    // Scenery isn't checked. The glass itself, cracked or not, can be seen through.
    internal static bool FrostBetween(Vector3 from, Vector3 to)
    {
        OfficeGlass glass = Instance;
        if (glass == null || !glass.frosted) return false;
        Vector3 line = to - from;
        int count = Physics.RaycastNonAlloc(from, line.normalized, hits, line.magnitude, glass.glassMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (!glass.paneOfCollider.TryGetValue(hits[i].collider, out int index)) continue;
            OfficeMapData.Pane pane = glass.panes[index].data;
            Vector3 at = glass.transform.InverseTransformPoint(hits[i].point);
            if (pane.frostHeight <= 0f || Mathf.Abs(at.y - pane.frostY) > pane.frostHeight * 0.5f) continue;
            // A plain band is frosted all over; the mountains repeat along the wall, as the film's UVs do
            if (glass.frostTile <= 0f) return true;
            float along = pane.size.x < pane.size.z ? at.z : at.x;
            if (OfficeMap.MountainTone(Mathf.Repeat(along / glass.frostTile, 1f), at.y) > 0f) return true;
        }
        return false;
    }

    internal bool IsPane(Collider collider) => paneOfCollider.ContainsKey(collider);

    // Never modify replicated panes, colliders, or navigation to rewind a highlight.
    // Reconstruct panes currently broken but present at an earlier recorded tick.
    internal Renderer ReplayPane(int index, Transform parent)
    {
        if (index < 0 || index >= panes.Count || panes[index].state != Broken) return null;
        Pane pane = panes[index];
        var proxy = GameObject.CreatePrimitive(PrimitiveType.Cube);
        proxy.name = "Historical glass";
        proxy.transform.SetParent(parent, false);
        proxy.transform.SetPositionAndRotation(transform.TransformPoint(pane.data.center), transform.rotation);
        proxy.transform.localScale = pane.data.size;
        Collider collider = proxy.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);
        Renderer renderer = proxy.GetComponent<Renderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.sharedMaterial = intactMaterial;
        return renderer;
    }

    internal void SampleReplayPane(Renderer proxy, int state)
    {
        if (proxy == null) return;
        proxy.enabled = state < Broken;
        if (state < Broken) proxy.sharedMaterial = state == Cracked ? crackedMaterial : intactMaterial;
    }

    // A pane's state from the Manager. With effects, a crack or shatter is seen and heard;
    // without (a player joining a match in progress), the pane just shows as it is.
    public void SetState(int index, int state, bool effects)
    {
        if (index < 0 || index >= panes.Count) return;
        Pane pane = panes[index];
        state = Mathf.Clamp(state, Intact, Broken);
        if (state == pane.state) return;
        int before = pane.state;
        pane.state = state;
        Revision++;
        int flags = StateDirty(before) | StateDirty(state);
        if ((before == Broken) != (state == Broken) && pane.data.frostHeight > 0f) flags |= FrostDirty;
        if (pane.chunk.dirty == 0) dirtyChunks++;
        pane.chunk.dirty |= flags;
        if (state == Broken || before == Broken)
        {
            pane.collider.enabled = state != Broken;
            if (pane.obstacle != null) pane.obstacle.enabled = state != Broken;
        }

        if (!effects) return;
        if (state == Broken)
        {
            // A blast can open dozens of panes in one frame. Spend debris on at most four
            // of them; every pane still opens immediately and contributes its impact sound.
            if (shatteredWithDebris < 4)
            {
                Shatter(pane.data);
                shatteredWithDebris++;
            }
            QueueSound(pane.data.center, true);
        }
        else if (state == Cracked)
        {
            Vector3 normal = pane.data.size.x >= pane.data.size.z ? Vector3.forward : Vector3.right;
            ShotEffects.Sparks(pane.data.center, normal, new Color(0.65f, 0.85f, 1f), 3, ShotEffects.Surface.Glass);
            QueueSound(pane.data.center, false);
        }
    }

    private static int StateDirty(int state) => state == Intact ? IntactDirty : state == Cracked ? CrackedDirty : 0;

    // Merge nearby sounds in a single render frame; preserve separate distant impacts.
    private void QueueSound(Vector3 position, bool shatter)
    {
        for (int i = 0; i < soundCount; i++)
        {
            if (sounds[i].shatter != shatter || (sounds[i].center - position).sqrMagnitude > 64f) continue;
            SoundGroup group = sounds[i];
            group.center = (group.center * group.count + position) / (group.count + 1);
            group.count++;
            sounds[i] = group;
            return;
        }
        if (soundCount < sounds.Length) sounds[soundCount++] = new SoundGroup { center = position, count = 1, shatter = shatter };
    }

    private void PlayQueuedSounds()
    {
        for (int i = 0; i < soundCount; i++)
        {
            SoundGroup group = sounds[i];
            float volume = (group.shatter ? ShatterVolume : CrackVolume) * Mathf.Min(1.5f, 1f + 0.12f * (group.count - 1));
            GameSfx.PlayAt(group.shatter ? ShatterClip() : CrackClip(), group.center, volume,
                group.shatter ? 70f : 45f, Random.Range(0.95f, 1.05f));
        }
        soundCount = 0;
    }

    private int ShardBudget() => GameSettings.CosmeticCount(BaseShardBudget(), 8);

    private int BaseShardBudget()
    {
        // Keep the original high-quality desktop appearance, bound browser/mobile cost.
        int budget = Application.isMobilePlatform ? 100 : Application.platform == RuntimePlatform.WebGLPlayer ? 150 : MaxShards;
        if (QualitySettings.GetQualityLevel() == 0) budget = Mathf.Min(budget, 60);
        if (!instanceShards) budget = Mathf.Min(budget, 16);
        return budget;
    }

    private void Shatter(OfficeMapData.Pane pane)
    {
        Vector3 size = pane.size;
        bool alongX = size.x >= size.z;
        float width = alongX ? size.x : size.z;
        Vector3 across = alongX ? Vector3.right : Vector3.forward;
        Vector3 normal = alongX ? Vector3.forward : Vector3.right;
        int budget = ShardBudget();
        int originalBudget = BaseShardBudget();
        float density = originalBudget >= 250 ? 1f : originalBudget >= 150 ? 0.8f : 0.65f;
        int count = Mathf.Clamp(Mathf.RoundToInt(width * size.y * 3f * density), originalBudget >= 250 ? 6 : 4, 16);
        count = GameSettings.CosmeticCount(count, 3);
        for (int i = 0; i < count; i++)
        {
            // Fixed ring slots: overwrite oldest slot without shifting or allocating.
            int slot = shardCursor++ % budget;
            if (shardCursor >= budget) shardCursor = 0;
            if (!shards[slot].active) activeShards++;
            Vector3 position = pane.center
                + across * Random.Range(-0.5f, 0.5f) * width
                + Vector3.up * Random.Range(-0.5f, 0.5f) * size.y;
            float side = Random.value < 0.5f ? -1f : 1f;
            float s = Random.Range(0.07f, 0.28f);
            Vector3 velocity = normal * side * Random.Range(0.3f, 2.2f) + across * Random.Range(-0.6f, 0.6f) + Vector3.up * Random.Range(-0.2f, 1.2f);
            if (office)
            {
                // Clear the opening from the centre out within the existing shard budget.
                float lateral = Vector3.Dot(position - pane.center, across);
                velocity += across * Mathf.Clamp(lateral * 1.5f, -1.2f, 1.2f);
                if (GameSettings.ReducedMotion) velocity *= .4f;
            }
            shards[slot] = new Shard
            {
                active = true,
                position = position,
                velocity = velocity,
                size = new Vector3(s, s * Random.Range(0.5f, 1.4f), 0.008f),
                rotation = Random.rotation,
                spin = Random.insideUnitSphere * (office && GameSettings.ReducedMotion ? 180f : 720f),
                life = Random.Range(5f, 8f),
            };
        }
    }

    #endregion

    #region Drawing

    private void LateUpdate()
    {
        RebuildDirty();
        UpdateShards(Time.deltaTime);
        PlayQueuedSounds();
        shatteredWithDebris = 0;
    }

    // Vertex positions, normals and UVs never change when a pane breaks. Both glass
    // meshes share the same immutable geometry; only their triangle membership changes.
    private void InitializeGeometry(Chunk chunk)
    {
        builder.Clear();
        foreach (Pane pane in chunk.panes)
        {
            pane.indexStart = builder.triangles.Count;
            int first = builder.uvs.Count;
            OfficeMap.AddBox(builder, pane.data.center, pane.data.size, 0f);
            if (office)
            {
                // Project the same fracture through both faces. Adjacent panels
                // vary deterministically, with no new textures or draw calls.
                var d = pane.data;
                bool alongX = d.size.x >= d.size.z;
                int variant = Mathf.RoundToInt(d.center.x * 17f + d.center.z * 31f);
                for (int i = first; i < builder.uvs.Count; i++)
                {
                    Vector3 delta = builder.vertices[i] - d.center;
                    float u = alongX ? delta.x / d.size.x : delta.z / d.size.z;
                    float v = delta.y / d.size.y;
                    builder.uvs[i] = new Vector2(.5f + ((variant & 1) == 0 ? u : -u),
                        .5f + ((variant & 2) == 0 ? v : -v));
                }
            }
            pane.indexCount = builder.triangles.Count - pane.indexStart;
        }
        chunk.paneIndices = builder.triangles.ToArray();
        builder.Fill(chunk.intact);
        builder.Fill(chunk.cracked);
        builder.Clear();
        foreach (Pane pane in chunk.panes)
        {
            pane.frostStart = builder.triangles.Count;
            OfficeMapData.Pane d = pane.data;
            if (d.frostHeight > 0f)
            {
                Vector3 size = d.size;
                if (size.x < size.z) size.x += 0.01f; else size.z += 0.01f;
                size.y = d.frostHeight;
                OfficeMap.AddBox(builder, new Vector3(d.center.x, d.frostY, d.center.z), size, frostTile);
            }
            pane.frostCount = builder.triangles.Count - pane.frostStart;
        }
        chunk.frostIndices = builder.triangles.ToArray();
        builder.Fill(chunk.frost);
        chunk.indices.Capacity = Mathf.Max(chunk.paneIndices.Length, chunk.frostIndices.Length);
        chunk.initialized = true;
    }

    private void RebuildDirty()
    {
        if (dirtyChunks == 0) return;
        using var marker = MeshUpdateMarker.Auto();
        foreach (Chunk chunk in chunks)
        {
            if (chunk.dirty == 0 || !chunk.initialized) continue;
            int flags = chunk.dirty;
            chunk.dirty = 0;
            if ((flags & IntactDirty) != 0) FillIndices(chunk, chunk.intact, Intact, false);
            if ((flags & CrackedDirty) != 0) FillIndices(chunk, chunk.cracked, Cracked, false);
            if ((flags & FrostDirty) != 0) FillIndices(chunk, chunk.frost, -1, true);
        }
        dirtyChunks = 0;
    }

    private static void FillIndices(Chunk chunk, Mesh mesh, int state, bool frost)
    {
        List<int> indices = chunk.indices;
        indices.Clear();
        int[] source = frost ? chunk.frostIndices : chunk.paneIndices;
        foreach (Pane pane in chunk.panes)
        {
            if (frost ? pane.state == Broken : pane.state != state) continue;
            int first = frost ? pane.frostStart : pane.indexStart;
            int count = frost ? pane.frostCount : pane.indexCount;
            for (int i = first; i < first + count; i++) indices.Add(source[i]);
        }
        // Full static bounds are retained for conservative frustum culling.
        mesh.SetTriangles(indices, 0, false);
    }

    private void UpdateShards(float dt)
    {
        if (activeShards == 0) return;
        using var marker = ShardUpdateMarker.Auto();
        const float floor = 0.01f;
        int drawn = 0;
        int budget = ShardBudget();
        // Only cull against a single known camera. During replay, death transitions or other
        // multi-camera views Unity must still receive every shard for its own camera culling.
        Camera camera = Camera.allCamerasCount == 1 ? Camera.main : null;
        bool cull = camera != null && camera.isActiveAndEnabled;
        if (cull) GeometryUtility.CalculateFrustumPlanes(camera, frustum);
        // When quality changes, retire excess slots immediately.
        Vector3 gravityStep = Physics.gravity * dt;
        for (int i = 0; i < MaxShards; i++)
        {
            Shard s = shards[i];
            if (!s.active) continue;
            s.age += dt;
            if (s.age >= s.life || i >= budget)
            {
                shards[i].active = false;
                activeShards--;
                continue;
            }
            if (!s.resting)
            {
                s.velocity += gravityStep;
                s.position += s.velocity * dt;
                s.rotation = Quaternion.Euler(s.spin * dt) * s.rotation;
                if (s.position.y <= floor + s.size.z)
                {
                    // Lands flat and slides to a stop after a small bounce or two
                    s.position.y = floor + s.size.z;
                    s.velocity = new Vector3(s.velocity.x * 0.4f, -s.velocity.y * 0.25f, s.velocity.z * 0.4f);
                    s.spin *= 0.3f;
                    if (s.velocity.sqrMagnitude < 0.05f)
                    {
                        s.resting = true;
                        Vector3 forward = Vector3.ProjectOnPlane(s.rotation * Vector3.forward, Vector3.up);
                        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
                        s.rotation = Quaternion.LookRotation(Vector3.up, forward);
                        s.restMatrix = Matrix4x4.TRS(s.position, s.rotation, s.size);
                    }
                }
            }
            shards[i] = s;

            // Cull only rendering; offscreen debris still ages and moves. Use a sphere large
            // enough to enclose a spinning shard, represented by conservative AABB bounds.
            if (cull)
            {
                float diameter = s.size.magnitude;
                if (!GeometryUtility.TestPlanesAABB(frustum, new Bounds(s.position, Vector3.one * diameter))) continue;
                if (budget < MaxShards && (camera.transform.position - s.position).sqrMagnitude > 70f * 70f) continue;
            }
            // Shrinks away over its last second
            float scale = Mathf.Clamp01(s.life - s.age);
            Matrix4x4 matrix = s.resting && scale >= 1f ? s.restMatrix : Matrix4x4.TRS(s.position, s.rotation, s.size * scale);
            if (instanceShards) shardMatrices[drawn++] = matrix;
            else Graphics.DrawMesh(shardMesh, matrix, shardMaterial, gameObject.layer, null, 0, null, ShadowCastingMode.Off, false);
        }

        // MaxShards stays under the 1023 instances one call can draw
        if (drawn > 0) Graphics.DrawMeshInstanced(shardMesh, 0, shardMaterial, shardMatrices, drawn, null, ShadowCastingMode.Off, false, gameObject.layer);
    }

    // Exercise actual glass materials and the instanced shard path on a tiny hidden render target.
    // This is a best-effort first-draw warmup; real target/API PSO captures remain more complete.
    internal static System.Collections.IEnumerator PrewarmRendering()
    {
        OfficeGlass glass = Instance;
        if (glass == null || glass.shardMesh == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            yield break;
        GameObject go = new GameObject("Glass warmup camera");
        go.transform.position = new Vector3(0f, 10000f, 0f);
        Camera camera = go.AddComponent<Camera>();
        camera.enabled = false;
        camera.cullingMask = 1 << 31;
        camera.orthographic = true;
        camera.orthographicSize = 2f;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 20f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.allowMSAA = false;
        RenderTexture target = null;
        try
        {
            target = RenderTexture.GetTemporary(128, 128, 24);
            camera.targetTexture = target;
            camera.enabled = true;
            var materials = new[] { glass.intactMaterial, glass.crackedMaterial, glass.frostMaterial };
            for (int i = 0; i < materials.Length; i++)
            {
                if (glass == null) yield break;
                if (materials[i] == null) continue;
                Matrix4x4 matrix = Matrix4x4.TRS(camera.transform.position + new Vector3(i - 1, 0f, 5f),
                    Quaternion.identity, new Vector3(0.8f, 0.8f, 0.02f));
                Graphics.DrawMesh(glass.shardMesh, matrix, materials[i], 31, camera, 0, null, ShadowCastingMode.Off, false);
            }
            if (glass.instanceShards)
            {
                var matrices = new[] { Matrix4x4.TRS(camera.transform.position + new Vector3(0f, -1f, 5f),
                    Quaternion.identity, new Vector3(0.2f, 0.2f, 0.008f)) };
                Graphics.DrawMeshInstanced(glass.shardMesh, 0, glass.shardMaterial, matrices, 1, null,
                    ShadowCastingMode.Off, false, 31, camera);
            }
            else Graphics.DrawMesh(glass.shardMesh, Matrix4x4.TRS(camera.transform.position + new Vector3(0f, -1f, 5f),
                Quaternion.identity, Vector3.one * 0.2f), glass.shardMaterial, 31, camera, 0, null, ShadowCastingMode.Off, false);
            yield return null;
        }
        finally
        {
            if (camera != null) { camera.enabled = false; camera.targetTexture = null; }
            if (target != null) RenderTexture.ReleaseTemporary(target);
            if (go != null) Destroy(go);
        }
    }

    #endregion

    #region Generated texture and sounds

    // White cracks spreading from a point near the middle, on a faint see-through tint
    private static Texture2D CrackTexture()
    {
        if (crackTexture == null) crackTexture = ProceduralAssets.Texture("GlassCracks");
        if (crackTexture == null) crackTexture = GenerateCrackTexture(false);
        return crackTexture;
    }

    internal static Texture2D GenerateCrackTexture(bool readable)
    {
        const int size = 256;
        var random = new System.Random(1234);
        var alpha = new float[size * size];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = 0.14f;

        Vector2 center = new Vector2(size * 0.55f, size * 0.45f);
        int rays = 13;
        var ends = new List<Vector2>[3];
        for (int ring = 0; ring < 3; ring++) ends[ring] = new List<Vector2>();
        for (int r = 0; r < rays; r++)
        {
            float angle = (r + (float)random.NextDouble() * 0.6f) / rays * Mathf.PI * 2f;
            Vector2 p = center;
            float length = size * (0.35f + 0.5f * (float)random.NextDouble());
            int steps = 7;
            for (int s = 1; s <= steps; s++)
            {
                angle += ((float)random.NextDouble() - 0.5f) * 0.35f;
                Vector2 next = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * length * s / steps;
                Line(alpha, size, p, next, s < 3 ? 0.95f : 0.8f);
                p = next;
                if (s == 1) ends[0].Add(p);
                if (s == 3) ends[1].Add(p);
                if (s == 5) ends[2].Add(p);
            }
        }
        // Rings joining the rays
        for (int ring = 0; ring < 3; ring++)
        {
            List<Vector2> points = ends[ring];
            for (int i = 0; i < points.Count; i++)
            {
                if (random.NextDouble() < 0.3) continue;
                Line(alpha, size, points[i], points[(i + 1) % points.Count], 0.7f);
            }
        }

        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha[i]) * 255f));
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Glass cracks" };
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Trilinear;
        texture.SetPixels32(pixels);
        texture.Apply(true, !readable);
        return texture;
    }

    private static void Line(float[] alpha, int size, Vector2 a, Vector2 b, float strength)
    {
        int steps = Mathf.CeilToInt(Vector2.Distance(a, b) * 2f) + 1;
        for (int i = 0; i <= steps; i++)
        {
            Vector2 p = Vector2.Lerp(a, b, i / (float)steps);
            int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int px = x + dx, py = y + dy;
                    if (px < 0 || py < 0 || px >= size || py >= size) continue;
                    float s = dx == 0 && dy == 0 ? strength : strength * 0.35f;
                    int k = py * size + px;
                    alpha[k] = Mathf.Max(alpha[k], s);
                }
            }
        }
    }

    // A sharp tick with a short ring
    internal static AudioClip CrackClip()
    {
        if (crackClip == null) crackClip = GlassSound("Glass Crack", 0.25f, 0.04f, 3, 11);
        return crackClip;
    }

    // A crash, then pieces tinkling as they land
    internal static AudioClip ShatterClip()
    {
        if (shatterClip == null) shatterClip = GlassSound("Glass Shatter", 1.4f, 0.25f, 45, 23);
        return shatterClip;
    }

    private static AudioClip GlassSound(string name, float seconds, float burst, int tinkles, int seed)
    {
        AudioClip baked = ProceduralAssets.Audio(name);
        if (baked != null) return baked;
        const int rate = 44100;
        int samples = Mathf.CeilToInt(seconds * rate);
        var data = new float[samples];
        var random = new System.Random(seed);

        // A burst of bright noise (differenced to take the low end out)
        float previous = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = i / (float)rate;
            float noise = (float)random.NextDouble() * 2f - 1f;
            float bright = noise - previous;
            previous = noise;
            data[i] += bright * 0.5f * Mathf.Exp(-t / burst * 4f);
        }

        // Tinkles: short high pings, most of them early
        for (int k = 0; k < tinkles; k++)
        {
            float u = (float)random.NextDouble();
            float start = u * u * (seconds - 0.15f);
            float frequency = 2400f + 5200f * (float)random.NextDouble();
            float amplitude = (0.15f + 0.35f * (float)random.NextDouble()) * (1f - 0.5f * start / seconds);
            float decay = 30f + 50f * (float)random.NextDouble();
            int first = Mathf.FloorToInt(start * rate);
            for (int i = first; i < samples; i++)
            {
                float t = (i - first) / (float)rate;
                float env = Mathf.Exp(-t * decay);
                if (env < 0.001f) break;
                data[i] += Mathf.Sin(2f * Mathf.PI * frequency * t) * amplitude * env;
            }
        }

        float peak = 0f;
        for (int i = 0; i < samples; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        float scale = peak > 0f ? 0.85f / peak : 1f;
        for (int i = 0; i < samples; i++) data[i] *= scale;

        AudioClip clip = AudioClip.Create(name, samples, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    #endregion
}
