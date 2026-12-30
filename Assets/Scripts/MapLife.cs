using UnityEngine;
using UnityEngine.SceneManagement;

// Small movement in the outdoor maps, built by MapLook when one loads:
//  - wind in the trees, shrubs and grass (MapSurface.Foliage, bent in the shader)
//  - drifting dust: specks in the air round the camera, and on Test Site 07 low wisps over open ground
//  - a few cars on the roads round Downtown, outside the play area
// All slow, faint or far away, so none of it passes for a drone. Off with Reduced Motion and at Low
// quality; the dust also on touch devices and with fewer particles. Cosmetic, no colliders, local on every peer.
public sealed class MapLife : MonoBehaviour
{
    private float wind;
    private Vector3 breeze;
    private bool lively;
    private float nextCheck;

    // wind: how far the top of a tree leans, in metres; wisps: dust blowing over the ground
    public static void Build(Scene scene, float wind, bool dust, bool wisps, bool traffic)
    {
        var life = new GameObject("Map Life").AddComponent<MapLife>();
        SceneManager.MoveGameObjectToScene(life.gameObject, scene);
        life.wind = wind;
        life.breeze = new Vector3(0.8f, 0f, 0.6f);
        if (dust) life.BuildDust(wisps);
        if (traffic) life.BuildTraffic();
        life.Check();
    }

    private void Check()
    {
        nextCheck = Time.unscaledTime + 1f;
        lively = !GameSettings.ReducedMotion && QualitySettings.GetQualityLevel() > 0;
        MapSurface.SetWind(lively ? breeze * wind : Vector3.zero);
        dusty = lively && dustMesh != null && !Browser.IsTouchDevice && GameSettings.CosmeticDensity >= 1f;
        if (dustRenderer != null) dustRenderer.enabled = dusty;
        if (cars != null && !lively) foreach (Transform car in cars) car.gameObject.SetActive(false);
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime >= nextCheck) Check();
        if (!lively) return;
        if (dusty) DrawDust();
        if (cars != null) Drive();
    }

    private void OnDestroy()
    {
        MapSurface.SetWind(Vector3.zero);
        if (dustMesh != null) Destroy(dustMesh);
        if (carMeshes != null) foreach (Mesh mesh in carMeshes) Destroy(mesh);
        if (carPaint != null) Destroy(carPaint);
    }

    #region Dust

    private const int Specks = 60, MaxWisps = 12;
    private const float WispLife = 7f, WispOpacity = 0.045f;
    // The box of air round the camera the specks wrap inside
    private static readonly Vector3 Air = new Vector3(18f, 7f, 18f);

    private bool dusty;
    private Mesh dustMesh;
    private MeshRenderer dustRenderer;
    private Vector3[] specks, dustVertices, dustUvs;
    private Color[] dustColors;
    private Vector3[] wispAt;
    private float[] wispAge;
    private float nextWisp;

    private void BuildDust(bool withWisps)
    {
        Material material = SoftSprites.SharedMaterial();
        if (material == null) return;
        int count = Specks + (withWisps ? MaxWisps : 0);
        specks = new Vector3[Specks];
        var random = new System.Random(31);
        for (int i = 0; i < Specks; i++)
            specks[i] = Vector3.Scale(Air, new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble()));
        if (withWisps)
        {
            wispAt = new Vector3[MaxWisps];
            wispAge = new float[MaxWisps];
            for (int i = 0; i < MaxWisps; i++) wispAge[i] = WispLife;
        }
        dustVertices = new Vector3[count * 4];
        dustUvs = new Vector3[count * 4];
        dustColors = new Color[count * 4];
        var triangles = new int[count * 6];
        for (int i = 0; i < count; i++)
        {
            int v = i * 4, n = i * 6;
            triangles[n] = v; triangles[n + 1] = v + 1; triangles[n + 2] = v + 2;
            triangles[n + 3] = v; triangles[n + 4] = v + 2; triangles[n + 5] = v + 3;
        }
        dustMesh = new Mesh { name = "Drifting Dust" };
        dustMesh.MarkDynamic();
        dustMesh.vertices = dustVertices;
        dustMesh.triangles = triangles;
        var go = new GameObject("Drifting Dust", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = dustMesh;
        dustRenderer = go.GetComponent<MeshRenderer>();
        dustRenderer.sharedMaterial = material;
        dustRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static float Wrap(float value, float size) => value - Mathf.Floor(value / size) * size - size * 0.5f;

    private void DrawDust()
    {
        // The player's own camera isn't tagged as the main one
        Player me = Player.Local;
        Camera view = me != null && me.normalCam != null && me.normalCam.isActiveAndEnabled ? me.normalCam : Camera.main;
        if (view == null) return;
        Vector3 eye = view.transform.position;
        float time = Time.time;
        for (int i = 0; i < Specks; i++)
        {
            Vector3 p = specks[i] + breeze * (time * 0.35f)
                + new Vector3(Mathf.Sin(time * 0.4f + i), Mathf.Sin(time * 0.3f + i * 2f) - time * 0.04f, Mathf.Cos(time * 0.35f + i)) * 0.5f - eye;
            p = new Vector3(Wrap(p.x, Air.x), Wrap(p.y, Air.y), Wrap(p.z, Air.z));
            // Gone by the walls of the box, where they wrap round
            float edge = Mathf.Max(Mathf.Abs(p.x) / Air.x, Mathf.Abs(p.y) / Air.y, Mathf.Abs(p.z) / Air.z) * 2f;
            float strength = 0.5f * Mathf.Clamp01((1f - edge) * 4f);
            Sprite(i, eye + p, 0.018f + (i % 4) * 0.005f, new Color(0.92f, 0.88f, 0.78f), strength);
        }
        if (wispAt != null) DrawWisps(eye);
        dustMesh.vertices = dustVertices;
        dustMesh.SetUVs(0, dustUvs);
        dustMesh.colors = dustColors;
        dustMesh.bounds = new Bounds(eye, Vector3.one * 90f);
    }

    // Below a drone's body, so they never veil one
    private void DrawWisps(Vector3 eye)
    {
        for (int i = 0; i < MaxWisps; i++)
        {
            wispAge[i] += Time.deltaTime;
            if (wispAge[i] >= WispLife && Time.time >= nextWisp)
            {
                nextWisp = Time.time + 0.5f;
                // Over open ground 6 to 28 m away, found from above so never under a roof
                Vector2 way = Random.insideUnitCircle.normalized * Random.Range(6f, 28f);
                if (Physics.Raycast(new Vector3(eye.x + way.x, 40f, eye.z + way.y), Vector3.down, out RaycastHit ground, 60f,
                    ~0, QueryTriggerInteraction.Ignore) && ground.point.y < 0.6f)
                {
                    wispAt[i] = ground.point + Vector3.up * 0.12f;
                    wispAge[i] = 0f;
                }
            }
            float t = Mathf.Clamp01(wispAge[i] / WispLife);
            Sprite(Specks + i, wispAt[i] + breeze * (wispAge[i] * 1.3f), Mathf.Lerp(0.45f, 0.85f, t),
                new Color(0.80f, 0.70f, 0.55f), t >= 1f ? 0f : WispOpacity * Mathf.Sin(t * Mathf.PI));
        }
    }

    private void Sprite(int slot, Vector3 at, float size, Color color, float strength)
    {
        Color c = color.linear * strength;
        c.a = strength;
        for (int corner = 0; corner < 4; corner++)
        {
            int v = slot * 4 + corner;
            dustVertices[v] = at;
            dustUvs[v] = new Vector3(corner == 0 || corner == 3 ? -1f : 1f, corner < 2 ? -1f : 1f, strength > 0f ? size : 0f);
            dustColors[v] = c;
        }
    }

    #endregion

    #region Traffic

    // Routes along TownOutskirts' roads (the ring road and the north, south and west roads into the fog),
    // driven on the right. Everyone repeats the same loop; its offsets keep every two cars 9 m apart.
    private const float Loop = 80f, Speed = 11f, Lane = 2.2f, Reach = 330f, Wheelbase = 2.6f, RoadTop = -0.06f;
    private static readonly Vector2Int[] Departures =
    {
        new Vector2Int(0, 30), new Vector2Int(1, 47), new Vector2Int(2, 50), new Vector2Int(0, 40), new Vector2Int(1, 42), new Vector2Int(2, 45),
    };

    private Transform[] cars;
    private Mesh[] carMeshes;
    private Material carPaint;
    private Vector2[][] lanes;

    private void BuildTraffic()
    {
        if (!MapSurface.Supported) return;
        Vector2 town = TownOutskirts.Centre;
        Rect ring = TownOutskirts.RingRoad;
        Vector2 north = town + Vector2.up * Reach, south = town + Vector2.down * Reach, west = town + Vector2.left * Reach;
        Vector2 n = new Vector2(town.x, ring.yMax), s = new Vector2(town.x, ring.yMin), w = new Vector2(ring.xMin, town.y);
        Vector2 nw = new Vector2(ring.xMin, ring.yMax), sw = new Vector2(ring.xMin, ring.yMin);
        Vector2 ne = new Vector2(ring.xMax, ring.yMax), se = new Vector2(ring.xMax, ring.yMin);
        lanes = new[]
        {
            InLane(north, n, nw, w, west),
            InLane(west, w, sw, s, south),
            InLane(south, s, se, ne, n, north),
        };

        carPaint = MapSurface.Tinted("metal", 0.4f);
        Color32[] paints =
        {
            new Color32(0xB8, 0x72, 0x6B, 0), new Color32(0xE3, 0xE8, 0xEE, 0), new Color32(0x3E, 0x5A, 0x80, 0),
            new Color32(0xCD, 0xAE, 0x6E, 0), new Color32(0x6F, 0xA6, 0xA4, 0), new Color32(0x98, 0xA5, 0xB4, 0),
        };
        cars = new Transform[Departures.Length];
        carMeshes = new Mesh[cars.Length];
        for (int i = 0; i < cars.Length; i++)
        {
            carMeshes[i] = CarMesh(paints[i], van: i % 3 == 1);
            var go = new GameObject("Distant Car", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = carMeshes[i];
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = carPaint;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            cars[i] = go.transform;
            go.SetActive(false);
        }
    }

    // A route moved to the right-hand lane
    private static Vector2[] InLane(params Vector2[] route)
    {
        var lane = new Vector2[route.Length];
        for (int i = 0; i < route.Length; i++)
        {
            Vector2 before = i > 0 ? Right(route[i] - route[i - 1]) : Vector2.zero;
            Vector2 after = i < route.Length - 1 ? Right(route[i + 1] - route[i]) : Vector2.zero;
            lane[i] = route[i] + (before == after ? before : before + after) * Lane;
        }
        return lane;
    }

    private static Vector2 Right(Vector2 way)
    {
        way.Normalize();
        return new Vector2(Mathf.Round(way.y), Mathf.Round(-way.x));
    }

    private static bool Along(Vector2[] lane, float distance, out Vector3 point)
    {
        point = default;
        if (distance < 0f) return false;
        for (int i = 1; i < lane.Length; i++)
        {
            float length = Vector2.Distance(lane[i - 1], lane[i]);
            if (distance <= length)
            {
                Vector2 p = Vector2.Lerp(lane[i - 1], lane[i], distance / length);
                point = new Vector3(p.x, RoadTop, p.y);
                return true;
            }
            distance -= length;
        }
        return false;
    }

    private void Drive()
    {
        for (int i = 0; i < cars.Length; i++)
        {
            float distance = Mathf.Repeat(Time.time + Departures[i].y, Loop) * Speed;
            Vector2[] lane = lanes[Departures[i].x];
            // Each axle follows the lane, so it turns through the corners
            bool driving = Along(lane, distance, out Vector3 front) & Along(lane, distance - Wheelbase, out Vector3 rear);
            if (cars[i].gameObject.activeSelf != driving) cars[i].gameObject.SetActive(driving);
            if (driving) cars[i].SetPositionAndRotation((front + rear) * 0.5f, Quaternion.LookRotation(front - rear));
        }
    }

    // A low-poly car or van in one mesh, its colours in the vertices, standing on y 0 facing +z
    private static Mesh CarMesh(Color32 paint, bool van)
    {
        var glass = new Color32(0x2C, 0x42, 0x58, 0);
        var dark = new Color32(0x1E, 0x28, 0x35, 0);
        var vertices = new System.Collections.Generic.List<Vector3>();
        var colors = new System.Collections.Generic.List<Color32>();
        var triangles = new System.Collections.Generic.List<int>();
        // A box from low to high whose top is drawn in by 'taper' at the front and back
        void Block(Vector3 low, Vector3 high, float taper, float narrow, Color32 color)
        {
            Vector3 P(int x, int y, int z) => new Vector3(
                (x == 0 ? low.x : high.x) * (y == 1 ? 1f - narrow : 1f), y == 0 ? low.y : high.y,
                z == 0 ? low.z + (y == 1 ? taper : 0f) : high.z - (y == 1 ? taper : 0f));
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int first = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                for (int i = 0; i < 4; i++) colors.Add(color);
                triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
                triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
            }
            Face(P(0, 1, 0), P(0, 1, 1), P(1, 1, 1), P(1, 1, 0));
            Face(P(0, 0, 0), P(0, 1, 0), P(1, 1, 0), P(1, 0, 0));
            Face(P(1, 0, 1), P(1, 1, 1), P(0, 1, 1), P(0, 0, 1));
            Face(P(0, 0, 1), P(0, 1, 1), P(0, 1, 0), P(0, 0, 0));
            Face(P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), P(1, 0, 1));
        }
        if (van)
        {
            Block(new Vector3(-0.95f, 0.35f, -2.4f), new Vector3(0.95f, 1.15f, 2.4f), 0.05f, 0f, paint);
            Block(new Vector3(-0.95f, 1.15f, -2.35f), new Vector3(0.95f, 2.15f, 1.7f), 0.15f, 0.06f, paint);
            Block(new Vector3(-0.90f, 1.20f, 0.5f), new Vector3(0.90f, 1.85f, 2.0f), 0.38f, 0.05f, glass);
        }
        else
        {
            Block(new Vector3(-0.9f, 0.32f, -2.1f), new Vector3(0.9f, 0.88f, 2.1f), 0.08f, 0.03f, paint);
            Block(new Vector3(-0.80f, 0.88f, -1.45f), new Vector3(0.80f, 1.36f, 1.0f), 0.50f, 0.12f, glass);
            Block(new Vector3(-0.70f, 1.36f, -0.93f), new Vector3(0.70f, 1.42f, 0.48f), 0.04f, 0.04f, paint);
        }
        float end = van ? 2.4f : 2.1f, axle = van ? 1.5f : 1.3f;
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 0.62f;
            Block(new Vector3(x - 0.17f, 0.58f, end - 0.06f), new Vector3(x + 0.17f, 0.74f, end + 0.03f), 0f, 0f, new Color32(0xFF, 0xF4, 0xDC, 0));
            Block(new Vector3(x - 0.17f, 0.60f, -end - 0.03f), new Vector3(x + 0.17f, 0.74f, -end + 0.06f), 0f, 0f, new Color32(0xC0, 0x3A, 0x32, 0));
            for (int half = -1; half <= 1; half += 2)
            {
                // Two crossed blocks read as a round wheel from this far
                float wx = side * 0.82f, wz = half * axle;
                Block(new Vector3(wx - 0.13f, 0f, wz - 0.19f), new Vector3(wx + 0.13f, 0.64f, wz + 0.19f), 0f, 0f, dark);
                Block(new Vector3(wx - 0.125f, 0.13f, wz - 0.32f), new Vector3(wx + 0.125f, 0.51f, wz + 0.32f), 0f, 0f, dark);
            }
        }
        var mesh = new Mesh { name = "Distant Car" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    #endregion
}
