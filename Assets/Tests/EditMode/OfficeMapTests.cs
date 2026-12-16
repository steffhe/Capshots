using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

// Checks the generated Office map (Assets/Resources/Maps/Office.txt, from Tools/OfficeMap/generate.py)
public class OfficeMapTests
{
    private static OfficeMapData data;

    private static OfficeMapData Data
    {
        get
        {
            if (data == null) data = OfficeMapData.Parse(File.ReadAllText("Assets/Resources/Maps/Office.txt"));
            return data;
        }
    }

    [Test]
    public void Parse_ReadsEveryLineType()
    {
        const string text = "# comment\n" +
            "m wood 0.5 0.4 0.3 1 wood 2 0.4 opaque\n" +
            "m glass 0.8 0.9 1 0.2 none 1 0.9 glass\n" +
            "b wood 1 -0.2 3 10 0.4 8 -\n" +
            "b glass 0 1.5 0 2 3 0.03 gs\n" +
            "b - 0 0.4 0 1 0.8 1 o\n" +
            "b wood 0 1 0 1 1 1 n\n" +
            "b wood 5 0.5 5 1 1 1 btf\n" +
            "p 2 1.54 5 1.4 2.92 0.03 1.35 0.8\n" +
            "s 1.5 1.2 -2 90\n" +
            "s 3 1.2 4 180 1\n" +
            "l 0 2.75 1 180 0.3 0.1 0.1 0.1 H  Bakrommet\n" +
            "c 1 2 3 10 45\n";
        OfficeMapData d = OfficeMapData.Parse(text);

        Assert.AreEqual(2, d.materials.Count);
        Assert.AreEqual(OfficeMapData.MaterialKind.Glass, d.materials[1].kind);
        Assert.AreEqual(5, d.boxes.Count);
        Assert.IsTrue(d.boxes[0].drawBottom && d.boxes[0].drawTop && !d.boxes[0].far);
        Assert.IsTrue(!d.boxes[4].drawBottom && !d.boxes[4].drawTop && d.boxes[4].far && d.boxes[4].collider);
        Assert.AreEqual(new Vector3(10f, 0.4f, 8f), d.boxes[0].size);
        Assert.IsTrue(d.boxes[0].collider && d.boxes[0].castShadows && !d.boxes[0].glass);
        Assert.IsTrue(d.boxes[1].glass && d.boxes[1].collider && !d.boxes[1].castShadows);
        Assert.AreEqual(-1, d.boxes[2].material, "collider-only boxes aren't drawn");
        Assert.IsTrue(d.boxes[2].collider);
        Assert.IsFalse(d.boxes[3].collider);
        Assert.AreEqual(1, d.panes.Count);
        Assert.AreEqual(new Vector3(1.4f, 2.92f, 0.03f), d.panes[0].size);
        Assert.AreEqual(1.35f, d.panes[0].frostY, 1e-5f);
        Assert.AreEqual(0.8f, d.panes[0].frostHeight, 1e-5f);
        Assert.AreEqual(90f, d.spawns[0].yaw);
        Assert.AreEqual(-1, d.spawns[0].team, "a spawn point without a team is anyone's");
        Assert.AreEqual(1, d.spawns[1].team);
        Assert.AreEqual("H Bakrommet", d.signs[0].text);
        Assert.IsTrue(d.hasCamera);
        Assert.AreEqual(45f, d.cameraYaw);
    }

    [Test]
    public void Parse_UnknownMaterial_Throws()
    {
        Assert.Throws<System.FormatException>(() => OfficeMapData.Parse("b nothing 0 0 0 1 1 1 -\n"));
    }

    [Test]
    public void GeneratedMap_HasEnoughOfEverything()
    {
        Assert.Greater(Data.boxes.Count, 1000);
        Assert.Greater(Data.signs.Count, 50);
        Assert.GreaterOrEqual(Data.spawns.Count, 8);
        Assert.IsTrue(Data.hasCamera);
        Assert.IsTrue(Data.boxes.All(b => b.size.x > 0f && b.size.y > 0f && b.size.z > 0f));
        Assert.IsTrue(Data.boxes.Any(b => b.glass), "outside windows have glass colliders");
    }

    [Test]
    public void GeneratedMap_GlassPanesFitTheNetworkedState()
    {
        Assert.Greater(Data.panes.Count, 100);
        Assert.LessOrEqual(Data.panes.Count, OfficeMapData.MaxPanes, "the Manager keeps the state of at most MaxPanes panes");
        foreach (OfficeMapData.Pane pane in Data.panes)
        {
            // Thin, upright, and standing on the floor or above a door
            Assert.Less(Mathf.Min(pane.size.x, pane.size.z), 0.1f);
            Assert.Greater(Mathf.Max(pane.size.x, pane.size.z), 0.05f);
            Assert.GreaterOrEqual(pane.Bounds.min.y, 0f);
            Assert.LessOrEqual(pane.Bounds.max.y, 3.2f);
            if (pane.frostHeight > 0f)
            {
                Assert.GreaterOrEqual(pane.frostY - pane.frostHeight / 2f, pane.Bounds.min.y);
                Assert.LessOrEqual(pane.frostY + pane.frostHeight / 2f, pane.Bounds.max.y);
            }
        }
    }

    [Test]
    public void GeneratedMap_SpawnsStandOnTheFloorInOpenSpace()
    {
        foreach (OfficeMapData.Spawn spawn in Data.spawns)
        {
            // Something solid right under the spawn point
            bool floor = Data.boxes.Any(b => b.collider && !b.glass && Contains2D(b.Bounds, spawn.position, 0f)
                && b.Bounds.max.y <= spawn.position.y && b.Bounds.max.y > spawn.position.y - 1.5f);
            Assert.IsTrue(floor, "no floor under the spawn at " + spawn.position);

            // Room for the player (1 m wide, 2 m tall) around it
            var body = new Bounds(new Vector3(spawn.position.x, 1.1f, spawn.position.z), new Vector3(1.1f, 1.9f, 1.1f));
            OfficeMapData.Box[] blocking = Data.boxes.Where(b => b.collider && b.Bounds.Intersects(body)).ToArray();
            Assert.IsEmpty(blocking, "the spawn at " + spawn.position + " is blocked");
            Assert.IsFalse(Data.panes.Any(p => p.Bounds.Intersects(body)), "the spawn at " + spawn.position + " is in a glass pane");
        }
    }

    [Test]
    public void GeneratedMap_FrostedFilmIsTheMountainPattern()
    {
        // The film on the glass walls has see-through parts, drawn with world-position UVs
        OfficeMapData.MaterialDef frost = Data.materials.First(m => m.name == "frost");
        Assert.AreEqual("mountains", frost.texture);
        Assert.Greater(frost.tile, 1f);
        Assert.IsTrue(Data.panes.Any(p => p.frostHeight > 0f), "rooms have the film");
        Assert.IsTrue(Data.panes.Any(p => p.frostHeight == 0f), "print rooms and the glass over doors are clear");
    }

    [Test]
    public void GeneratedMap_CourtyardIsWalledInBreakableGlass()
    {
        // The courtyard is on the floor's level, so its glass walls break like the others: tall
        // panes standing on the floor, far more of them than the rooms' glass over doors
        var tall = Data.panes.Where(p => p.Bounds.min.y < 0.2f && p.Bounds.max.y > 2.9f && p.frostHeight == 0f).ToList();
        Assert.Greater(tall.Count, 40);
    }

    [Test]
    public void GeneratedMap_LeavesOutOnlyFacesThatCantBeSeen()
    {
        // Every face left out lies against a floor or ceiling that reaches past it all round
        foreach (OfficeMapData.Box box in Data.boxes)
        {
            if (box.drawBottom && box.drawTop) continue;
            Bounds b = box.Bounds;
            bool Covers(OfficeMapData.Box s, float y, bool below) =>
                s.material >= 0 && s.Bounds.min.x < b.min.x && s.Bounds.max.x > b.max.x && s.Bounds.min.z < b.min.z && s.Bounds.max.z > b.max.z
                && (below ? Mathf.Abs(s.Bounds.max.y - y) <= 0.021f : Mathf.Abs(s.Bounds.min.y - y) <= 0.021f);
            if (!box.drawBottom) Assert.IsTrue(Data.boxes.Any(s => Covers(s, b.min.y, true)), "nothing under the box at " + box.center);
            if (!box.drawTop) Assert.IsTrue(Data.boxes.Any(s => Covers(s, b.max.y, false)), "nothing over the box at " + box.center);
        }
    }


    [Test]
    public void Office_DistantWindowsAreIndividualFacadeStrips()
    {
        int dark = Data.materials.FindIndex(m => m.name == "dark_glass");
        Assert.GreaterOrEqual(dark, 0);
        var strips = Data.boxes.Where(b => b.material == dark && b.far).ToArray();
        Assert.Greater(strips.Length, 100);
        Assert.IsTrue(strips.All(b => Mathf.Min(b.size.x, b.size.z) <= 0.1f),
            "Distant windows must not be intersecting full-building slabs");
    }

    [Test]
    public void Downtown_CustomLayoutPreservesSpawnsAndUsesSharedBreakablePanes()
    {
        var map = OfficeMapData.Parse(File.ReadAllText("Assets/Resources/Maps/Downtown.txt"));
        Assert.Greater(map.boxes.Count, 500);
        Assert.AreEqual(12, map.signs.Count);
        Assert.AreEqual(90, map.panes.Count);
        Assert.LessOrEqual(map.panes.Count, OfficeMapData.MaxPanes);
        Assert.IsTrue(map.panes.All(p => Mathf.Min(p.size.x, p.size.z) < 0.1f));
        var positions = new Vector2[] {
            new Vector2(-1, 1), new Vector2(27, 67), new Vector2(-29, 59),
            new Vector2(3, 39), new Vector2(-29, -17), new Vector2(27, -11),
            new Vector2(-21, 23), new Vector2(-1, 67), new Vector2(19, 19),
            new Vector2(21, 47), new Vector2(-9, -17), new Vector2(-1, 21),
            new Vector2(9, -15), new Vector2(13, 61), new Vector2(-15, 63),
            new Vector2(-21, 37)
        };
        foreach (Vector2 p in positions)
        {
            var body = new Bounds(new Vector3(p.x, 1.1f, p.y), new Vector3(1.1f, 1.9f, 1.1f));
            Assert.IsFalse(map.boxes.Any(b => b.collider && b.Bounds.Intersects(body)), "Blocked spawn: " + p);
            Assert.IsFalse(map.panes.Any(b => b.Bounds.Intersects(body)), "Glass at spawn: " + p);
        }
        StringAssert.DoesNotContain("sptp_", File.ReadAllText("Assets/Scenes/Downtown.unity"));
    }

    [Test]
    public void Downtown_SignsFaceAwayFromTheirBacking()
    {
        var map = OfficeMapData.Parse(File.ReadAllText("Assets/Resources/Maps/Downtown.txt"));
        var tower = map.signs.Single(s => s.text == "ORBIT OBSERVATION");
        var deck = map.signs.Single(s => s.text == "VIEWING DECK");
        var sky = map.signs.Single(s => s.text == "SKY WALK");
        var research = map.signs.Single(s => s.text == "MOONLINK / RESEARCH");
        Assert.AreEqual(0f, tower.yaw);
        Assert.AreEqual(180f, deck.yaw);
        Assert.AreEqual(0f, sky.yaw);
        Assert.AreEqual(90f, research.yaw);
        Assert.Less(tower.position.z, 13.02f);
        Assert.Greater(deck.position.z, 21.98f);
        Assert.Less(research.position.x, 11.01f);
    }

    [Test]
    public void Downtown_ParkAndVerticalRoutesExist()
    {
        var map = OfficeMapData.Parse(File.ReadAllText("Assets/Resources/Maps/Downtown.txt"));
        Assert.IsTrue(map.materials.Any(m => m.name == "parkgrass" && m.texture == "grass"));
        Assert.IsTrue(map.signs.Any(s => s.text == "ORBIT OBSERVATION"));
        Assert.IsTrue(map.boxes.Any(b => b.collider && Mathf.Abs(b.center.y + b.size.y * .5f - 3.12f) < .01f && b.size.x > 5f && b.size.z > 8f));
        Assert.IsTrue(map.boxes.Any(b => b.collider && Mathf.Abs(b.center.y + b.size.y * .5f - 6.12f) < .01f && b.size.x > 5f && b.size.z > 8f));
        foreach (float x in new[] { -27.7f, -11.25f })
        {
            var stairs = map.boxes.Where(b => !b.collider && Mathf.Abs(b.center.x - x) < .01f && Mathf.Abs(b.size.z - .705f) < .01f).OrderBy(b => b.center.y).ToArray();
            Assert.AreEqual(1, map.boxes.Count(b => b.collider && b.material == -1 && Mathf.Abs(b.pitch) > 1f && Mathf.Abs(b.center.x - x) < .01f));
            Assert.AreEqual(16, stairs.Length);
            for (int k = 1; k < stairs.Length; k++) Assert.LessOrEqual(stairs[k].center.y - stairs[k - 1].center.y, .3f);
        }
    }

    [Test]
    public void Downtown_StreetCoverKeepsPromenadeAndParkEntranceOpen()
    {
        var map = OfficeMapData.Parse(File.ReadAllText("Assets/Resources/Maps/Downtown.txt"));
        foreach (float z in new[] { -3.5f, 11.7f, 35.05f, 40.5f, 54f })
        {
            var lane = new Bounds(new Vector3(-1f, 1.1f, z), new Vector3(2.2f, 1.8f, 0.9f));
            Assert.IsFalse(map.boxes.Any(b => b.collider && b.Bounds.Intersects(lane)), "Promenade blocked at " + z);
            Assert.IsFalse(map.panes.Any(p => p.Bounds.Intersects(lane)), "Glass blocks promenade at " + z);
        }
        foreach (float z in new[] { -3.5f, 11.7f, 40.5f, 54f })
        {
            Assert.IsTrue(map.boxes.Any(b => b.collider && Mathf.Abs(b.center.z - z) < .01f &&
                Mathf.Abs(b.size.x - 2.6f) < .01f && b.size.y >= 1.3f), "Street cover missing at " + z);
        }
    }

    [Test]
    public void Downtown_ConnectedUpperRoutesHaveClearDoorways()
    {
        var map = OfficeMapData.Parse(File.ReadAllText("Assets/Resources/Maps/Downtown.txt"));
        foreach (var doorway in new[] { new Vector3(-19.5f,4.8f,7.65f), new Vector3(-19.5f,4.2f,13.08f) })
        {
            var body=new Bounds(doorway,new Vector3(.9f,1.8f,.4f));
            Assert.IsFalse(map.boxes.Any(b=>b.collider && b.Bounds.Intersects(body)));
            Assert.IsFalse(map.panes.Any(b=>b.Bounds.Intersects(body)));
        }
        Assert.IsTrue(map.signs.Any(s=>s.text=="TRANSIT TERRACE"));
        Assert.IsTrue(map.signs.Any(s=>s.text=="SKY WALK"));
    }

    [Test]
    public void Downtown_StairApproachesAndUpperTurnsAreClear()
    {
        var map = OfficeMapData.Parse(File.ReadAllText("Assets/Resources/Maps/Downtown.txt"));
        // Body clearance, not the floor or the continuous ramp supporting it.
        foreach (var point in new[]
        {
            new Vector3(-27.7f, 1.15f, -7.8f), new Vector3(-11.25f, 1.15f, 7.8f),
            new Vector3(9.25f, 1.15f, 63.5f), new Vector3(25.75f, 1.15f, 63.5f),
            new Vector3(-25.65f, 4.8f, 5.85f), new Vector3(-13.35f, 4.8f, -5.85f),
            new Vector3(11.1f, 4.8f, 51f), new Vector3(23.9f, 4.8f, 51f),
            new Vector3(-22f, 4.2f, 21.4f), new Vector3(-16f, 7.2f, 13.85f),
            new Vector3(9.4f, 1.15f, 23.8f), new Vector3(25.6f, 1.15f, 42.8f),
            new Vector3(11f, 4.8f, 35.8f), new Vector3(24f, 4.8f, 30.8f),
            new Vector3(11.14f, 1.2f, 33.5f), new Vector3(23.86f, 1.2f, 33.5f),
            new Vector3(20.3f, 4.8f, 39.9f), new Vector3(14.7f, 4.8f, 50.1f),
            new Vector3(22.4f, 4.8f, 36.3f), new Vector3(12.6f, 4.8f, 53.7f)
        })
        {
            var body = new Bounds(point, new Vector3(.85f, 1.75f, .85f));
            Assert.IsFalse(map.boxes.Any(b => b.collider && b.Bounds.Intersects(body)), "Blocked stair approach/turn: " + point);
            Assert.IsFalse(map.panes.Any(b => b.Bounds.Intersects(body)), "Glass blocks stair approach/turn: " + point);
        }
        // Each exterior stair's top landing runs on past the stair, so a drone can carry its speed
        // off the stair and turn in without stopping at an edge or a rail
        foreach (var point in new[]
        {
            new Vector3(-27.75f, 4.8f, 8.3f), new Vector3(-11.25f, 4.8f, -8.3f),
            new Vector3(9.5f, 4.8f, 48.3f), new Vector3(25.5f, 4.8f, 48.3f),
            new Vector3(9.6f, 4.8f, 38.7f), new Vector3(25.4f, 4.8f, 27.7f),
            // Moonlink west: the run-on opens onto the lab roof (no edge rail beside it)
            new Vector3(11.05f, 4.8f, 38.5f)
        })
        {
            var body = new Bounds(point, new Vector3(.85f, 1.75f, .85f));
            Assert.IsFalse(map.boxes.Any(b => b.collider && b.Bounds.Intersects(body)), "Blocked stair landing: " + point);
            Assert.IsTrue(map.boxes.Any(b => b.collider && Mathf.Abs(b.Bounds.max.y - 3.72f) < .02f &&
                b.Bounds.min.x <= point.x && b.Bounds.max.x >= point.x &&
                b.Bounds.min.z <= point.z && b.Bounds.max.z >= point.z), "No landing floor at " + point);
        }
    }

    [Test]
    public void KillReplay_CameraInheritsRecordedPoseInsteadOfOverviewPose()
    {
        var template = new GameObject("Map overview");
        var root = new GameObject("Replay root");
        try
        {
            template.transform.SetPositionAndRotation(new Vector3(40f, 60f, 80f), Quaternion.Euler(45f, 15f, 0f));
            Camera source = template.AddComponent<Camera>();
            var type = System.Type.GetType("KillReplayView, Assembly-CSharp", true);
            Component view = root.AddComponent(type);
            type.GetMethod("BuildCamera", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Invoke(view, new object[] { source });
            Camera replay = root.GetComponentInChildren<Camera>();
            root.transform.SetPositionAndRotation(new Vector3(2f, 1.7f, 3f), Quaternion.Euler(5f, 90f, 0f));
            Assert.Less(Vector3.Distance(root.transform.position, replay.transform.position), 0.001f);
            Assert.Less(Quaternion.Angle(root.transform.rotation, replay.transform.rotation), 0.01f);
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(template);
        }
    }

    private static bool Contains2D(Bounds b, Vector3 p, float pad)
    {
        return p.x >= b.min.x - pad && p.x <= b.max.x + pad && p.z >= b.min.z - pad && p.z <= b.max.z + pad;
    }
}
