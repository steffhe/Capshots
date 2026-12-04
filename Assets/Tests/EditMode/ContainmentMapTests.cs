using System.IO;
using NUnit.Framework;
using UnityEngine;

// Checks the generated Outbreak map Containment 09 (Assets/Resources/Maps/Containment 09.txt, from
// Tools/ContainmentMap/generate.py): squad spawns in the Hub, infected spawns in every section, the
// scrap and blast doors with the detail that follows them, the Workshop terminal, the boss's landing
// point, and the turned boxes and door lines the format gained for it
public class ContainmentMapTests
{
    private const float Half = 40f;
    private const float Hub = 13f;
    private static OfficeMapData data;

    private static OfficeMapData Data
    {
        get
        {
            if (data == null) data = OfficeMapData.Parse(File.ReadAllText("Assets/Resources/Maps/Containment 09.txt"));
            return data;
        }
    }

    private static void AssertStandsClear(Vector3 feetPosition, string what)
    {
        Vector3 p = feetPosition;
        Assert.Less(Mathf.Abs(p.x), Half - 1f, what + " is outside the map");
        Assert.Less(Mathf.Abs(p.z), Half - 1f, what + " is outside the map");
        Assert.IsTrue(Data.boxes.Exists(b => b.collider && Mathf.Abs(b.Bounds.max.y - p.y) < 0.01f
            && b.Bounds.min.x <= p.x && p.x <= b.Bounds.max.x && b.Bounds.min.z <= p.z && p.z <= b.Bounds.max.z), what + " stands on nothing");
        var player = new Bounds(new Vector3(p.x, p.y + 1.05f, p.z), new Vector3(1f, 1.9f, 1f));
        Assert.IsFalse(Data.boxes.Exists(b => b.collider && b.Bounds.Intersects(player)), what + " is blocked");
        Assert.IsFalse(Data.doors.Exists(d => d.Bounds.Intersects(player)), what + " is in a doorway");
    }

    [Test]
    public void SquadSpawns_AreInTheHub_InTheClear()
    {
        Assert.AreEqual(8, Data.spawns.Count);
        Assert.IsTrue(Data.hasCamera);
        foreach (OfficeMapData.Spawn spawn in Data.spawns)
        {
            Assert.Less(Mathf.Abs(spawn.position.x), Hub, "squad spawn outside the Hub");
            Assert.Less(Mathf.Abs(spawn.position.z), Hub, "squad spawn outside the Hub");
            AssertStandsClear(spawn.position - Vector3.up * 1.2f, "spawn at " + spawn.position);
        }
    }

    [Test]
    public void InfectedSpawns_StandClear_AndEveryDoorOpensSomewhere()
    {
        Assert.Greater(Data.infectedSpawns.FindAll(s => s.door == 0).Count, 8, "the open sections need enough spawns");
        foreach (OfficeMapData.InfectedSpawn spawn in Data.infectedSpawns)
        {
            AssertStandsClear(spawn.position - Vector3.up * 1.2f, "infected spawn at " + spawn.position);
            Assert.IsTrue(spawn.door == 0 || Data.doors.Exists(d => d.id == spawn.door), "infected spawn behind a door that doesn't exist");
            Assert.IsFalse(Mathf.Abs(spawn.position.x) < Hub && Mathf.Abs(spawn.position.z) < Hub, "infected spawn in the Hub");
        }
        foreach (OfficeMapData.Door door in Data.doors)
            Assert.IsTrue(Data.infectedSpawns.Exists(s => s.door == door.id), "door " + door.id + " opens no spawns");
    }

    [Test]
    public void Doors_AreForSaleOrForTheBoss_AndFitTheirIds()
    {
        Assert.IsTrue(Data.doors.Exists(d => d.effect == "route" && d.cost > 0), "a scrap door to more map");
        Assert.IsTrue(Data.doors.Exists(d => d.effect == "power" && d.cost > 0), "the power door");
        Assert.IsTrue(Data.doors.Exists(d => d.effect == "boss" && d.cost == 0), "the arena's blast doors");
        foreach (OfficeMapData.Door door in Data.doors)
        {
            Assert.That(door.id, Is.InRange(1, CoopRules.MaxDoorId));
            Assert.IsTrue(Data.materials.Exists(m => m.name == door.material), "unknown door material " + door.material);
            Assert.IsFalse(string.IsNullOrEmpty(door.name));
            // Boxes sharing an id are one door: same price and effect
            Assert.IsTrue(Data.doors.TrueForAll(d => d.id != door.id || (d.cost == door.cost && d.effect == door.effect)));
            Assert.IsTrue(door.effect == "boss" ? door.cost == 0 : door.cost > 0);
        }
    }

    [Test]
    public void WorkshopAndArena_StandClear()
    {
        Assert.AreEqual(1, Data.workshops.Count);
        AssertStandsClear(Data.workshops[0], "the Workshop terminal");
        Assert.IsTrue(Data.hasArena);
        AssertStandsClear(Data.arena, "the boss's landing point");
        // The arena is behind the blast doors
        Assert.Greater(Data.arena.z, Hub);
    }

    [Test]
    public void DoorDetail_FollowsRealDoors_WithStatusLights()
    {
        foreach (OfficeMapData.DoorVisual visual in Data.doorVisuals)
        {
            Assert.IsTrue(Data.doors.Exists(d => d.id == visual.door), "detail for a door that doesn't exist");
            Assert.IsTrue(visual.state == "open" || visual.state == "closed" || visual.state == "leaf", "unknown door state " + visual.state);
            Assert.That(visual.material, Is.InRange(0, Data.materials.Count - 1));
        }
        foreach (OfficeMapData.Door door in Data.doors)
        {
            Assert.IsTrue(Data.doorVisuals.Exists(v => v.door == door.id && v.state == "closed"), "door " + door.id + " shows nothing while locked");
            Assert.IsTrue(Data.doorVisuals.Exists(v => v.door == door.id && v.state == "open"), "door " + door.id + " shows nothing once open");
            // Every block has a leaf moving with it
            Bounds near = door.Bounds;
            near.Expand(0.5f);
            Assert.IsTrue(Data.doorVisuals.Exists(v => v.door == door.id && v.state == "leaf" && near.Contains(v.center)), "door block " + door.center + " has no leaf");
        }
    }

    [Test]
    public void Geometry_StaysInsideTheMap()
    {
        foreach (OfficeMapData.Box box in Data.boxes)
        {
            Bounds b = box.Bounds;
            Assert.LessOrEqual(Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x), Mathf.Abs(b.min.z), Mathf.Abs(b.max.z)), Half + 1.6f, "box at " + box.center + " sticks out");
            Assert.That(b.min.y, Is.GreaterThanOrEqualTo(-1.01f));
        }
    }

    [Test]
    public void Format_ReadsTurnedBoxes_PulsingGlows_AndDoorDetail()
    {
        OfficeMapData map = OfficeMapData.Parse("m a 1 1 1 1 none 1 0 opaque\nm p 1 1 1 1 none 1 0 pulse\n" +
                                                "b a 0 0.5 0 2 1 1 -\nb a 0 0.5 0 2 1 1 - 90\n" +
                                                "d 1 250 route a 0 2 0 4 4 1 REACTOR\nv 1 closed p 0 1 0 1 1 1\nv 1 leaf a 0 1 0.6 1 1 0.1 45\n");
        Assert.AreEqual(0f, map.boxes[0].yaw);
        Assert.AreEqual(90f, map.boxes[1].yaw);
        // A box turned a quarter has its bounds turned with it
        Assert.AreEqual(1f, map.boxes[1].Bounds.size.x, 1e-4f);
        Assert.AreEqual(2f, map.boxes[1].Bounds.size.z, 1e-4f);
        Assert.IsTrue(map.materials[1].pulse);
        Assert.AreEqual(OfficeMapData.MaterialKind.Glow, map.materials[1].kind);
        Assert.AreEqual(2, map.doorVisuals.Count);
        Assert.AreEqual("closed", map.doorVisuals[0].state);
        Assert.AreEqual(1, map.doorVisuals[0].material);
        Assert.AreEqual(45f, map.doorVisuals[1].yaw);
    }
}
