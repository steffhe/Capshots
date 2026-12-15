using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

// Checks the generated Outbreak map Containment 09 (Assets/Resources/Maps/Containment 09.txt, from
// Tools/ContainmentMap/generate.py): squad spawns in the Landing Bay, infected spawns in every section, the
// scrap and blast doors with the detail that follows them, the Workshop and Reactor terminals, the
// Weapon Overcharger station (the modifications are sold at the Workshops), the periodic and Scrap-activated arc traps,
// the boss's landing point in the sunken Vault, the main quest's locations, the Hub's balconies and the powered tunnels below
// the ground floor, the visual identity (atmosphere zones, moving machinery, the infection's growths),
// and the turned boxes, door, zone and kinetic lines the format gained for it
public class ContainmentMapTests
{
    private const float HalfX = 70f;
    private const float HalfZ = 60f;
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
        Assert.Less(Mathf.Abs(p.x), HalfX - 1f, what + " is outside the map");
        Assert.Less(Mathf.Abs(p.z), HalfZ - 1f, what + " is outside the map");
        Assert.IsTrue(Data.boxes.Exists(b => b.collider && Mathf.Abs(b.Bounds.max.y - p.y) < 0.01f
            && b.Bounds.min.x <= p.x && p.x <= b.Bounds.max.x && b.Bounds.min.z <= p.z && p.z <= b.Bounds.max.z), what + " stands on nothing");
        var player = new Bounds(new Vector3(p.x, p.y + 1.05f, p.z), new Vector3(1f, 1.9f, 1f));
        Assert.IsFalse(Data.boxes.Exists(b => b.collider && b.Bounds.Intersects(player)), what + " is blocked");
        Assert.IsFalse(Data.doors.Exists(d => d.Bounds.Intersects(player)), what + " is in a doorway");
    }

    [Test]
    public void SquadSpawns_AreInTheLandingBay_InTheClear()
    {
        Assert.AreEqual(4, Data.spawns.Count);
        Assert.IsTrue(Data.hasCamera);
        foreach (OfficeMapData.Spawn spawn in Data.spawns)
        {
            Assert.Less(Mathf.Abs(spawn.position.x), 29f, "squad spawn outside the Landing Bay");
            Assert.That(spawn.position.z, Is.InRange(-59f, -31f), "squad spawn outside the Landing Bay");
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
            Assert.IsFalse(Mathf.Abs(spawn.position.x) < 29f && spawn.position.z > -29f && spawn.position.z < -1f,
                "infected spawn in the Hub");
        }
        foreach (OfficeMapData.Door door in Data.doors)
            Assert.IsTrue(Data.infectedSpawns.Exists(s => s.door == door.id), "door " + door.id + " opens no spawns");
    }

    [Test]
    public void Doors_AreForSaleOrForTheBoss_AndFitTheirIds()
    {
        Assert.IsTrue(Data.doors.Exists(d => d.effect == "route" && d.cost > 0), "a scrap door to more map");
        Assert.IsTrue(Data.doors.Exists(d => d.name == "RESEARCH LAB" && d.effect == "route" && d.cost > 0), "the Research route door");
        Assert.IsTrue(Data.doors.Where(d => d.id == 6 || d.id == 7 || d.id == 10 || d.id == 11 || d.id == 12)
            .All(d => d.effect == "powered"), "late areas and shortcuts require reactor power");
        Assert.IsTrue(Data.doors.Exists(d => d.id == 8) && Data.doors.Exists(d => d.id == 13),
            "Observatory entrances have separate door IDs");
        Assert.IsTrue(Data.doors.Exists(d => d.id == 9 && d.effect == "vault" && d.cost > 0 && d.material == "blast"),
            "the Vault's blast doors, sealed until the main quest");
        Assert.AreEqual(13, Data.doors.ConvertAll(d => d.id).Distinct().Count(), "all thirteen route IDs are present");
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
        Assert.AreEqual(5, Data.workshops.Count);
        foreach (Vector3 workshop in Data.workshops)
            AssertStandsClear(workshop, "a Workshop terminal");
        Assert.IsTrue(Data.hasAmmoStation);
        AssertStandsClear(Data.ammoStation, "the ammunition station");
        Assert.IsTrue(Data.hasArena);
        AssertStandsClear(Data.arena, "the boss's landing point");
        // The arena is behind the blast doors
        Assert.Greater(Data.arena.z, 30f);
    }

    [Test]
    public void ReactorPowerObjective_HasThreeReachableCoolingTerminalsAndPowerLinkedVisuals()
    {
        Assert.AreEqual(3, Data.coolingTerminals.Count);
        Assert.IsTrue(Data.hasPowerConsole);
        foreach (Vector3 terminal in Data.coolingTerminals)
        {
            AssertStandsClear(terminal, "a Reactor cooling terminal");
        }
        Assert.IsTrue(Data.doorVisuals.Exists(v => v.door == -1 && v.state == "open"), "restored-power visuals");
        AssertStandsClear(Data.powerConsole, "the Reactor power console");
        for (int id = -2; id >= -4; id--)
        {
            Assert.IsTrue(Data.doorVisuals.Exists(v => v.door == id && v.state == "open"), "cooling terminal visual " + id);
        }
    }

    [Test]
    public void HubTraversal_HasJumpPadsOneWayDrops_AndPoweredTunnels()
    {
        Assert.AreEqual(2, Data.launchPads.Count);
        foreach (OfficeMapData.LaunchPad launchPad in Data.launchPads)
        {
            AssertStandsClear(launchPad.position, "a Hub launch pad");
            AssertStandsClear(launchPad.landing, "a Hub launch-pad landing");
            Assert.Greater(launchPad.velocity.y, 0f, "launch pads must propel players upward");
            Assert.Greater(Vector3.Distance(launchPad.position, launchPad.landing), 10f,
                "launch pads must bridge the gap between the balconies");
        }

        // Powered, a pad aims its launch at its landing from anywhere a body can touch its 3 m trigger
        // (MovementRules.PadLaunch). With the air drag and any gun's sprinting speed as the drag's floor,
        // the flight clears the railings, the ceilings over the balconies and the Hub's lantern.
        const float dt = 1f / 40f, gravity = -20f, airDrag = 8f;
        var air = new MovementRules.Tuning { airAccel = 25f, airDrag = airDrag };
        foreach (OfficeMapData.LaunchPad launchPad in Data.launchPads)
        {
            Vector3 forward = launchPad.landing - launchPad.position;
            forward.y = 0f;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            foreach (float along in new[] { -2f, 0f, 2f })
            foreach (float side in new[] { -1.5f, 0f, 1.5f })
            foreach (float cap in new[] { 10.5f, 15f, 18.75f })
            {
                Vector3 feet = launchPad.position + forward * along + right * side;
                Vector3 v = MovementRules.PadLaunch(feet, launchPad.landing, launchPad.velocity.y, gravity, airDrag, cap, dt);
                air.airSoftCap = cap;
                Vector2 horizontal = new Vector2(v.x, v.z);
                float vertical = v.y;
                string what = $"a launch from {feet} with a {cap} m/s air cap";
                for (int tick = 0; tick < 200; tick++)
                {
                    horizontal = MovementRules.AirStep(horizontal, Vector2.zero, 0f, air, dt);
                    vertical += gravity * dt;
                    feet += new Vector3(horizontal.x, vertical, horizontal.y) * dt;
                    if (vertical < 0f && feet.y <= launchPad.landing.y)
                    {
                        feet -= new Vector3(horizontal.x, vertical, horizontal.y) * ((feet.y - launchPad.landing.y) / vertical);
                        break;
                    }
                    var body = new Bounds(feet + Vector3.up * 0.975f, new Vector3(0.9f, 1.85f, 0.9f));
                    Assert.IsFalse(Data.boxes.Exists(b => b.collider && b.Bounds.Intersects(body)), what + " hits something at " + feet);
                }
                Assert.Less(Vector2.Distance(new Vector2(feet.x, feet.z), new Vector2(launchPad.landing.x, launchPad.landing.z)), 0.5f,
                    what + " lands at " + feet);
            }
        }

        AssertStandsClear(new Vector3(-2.5f, 5f, -9f), "the balcony drop");
        AssertStandsClear(new Vector3(-2.5f, 0f, -11f), "the balcony drop landing");

        // Tunnels 10 and 11 run under the ground floor, each behind its own powered doors
        foreach (float x in new[] { -43f, 43f })
        {
            Assert.IsTrue(Data.boxes.Exists(b => b.collider && Mathf.Abs(b.Bounds.max.y + 4f) < 0.01f
                && b.Bounds.min.x <= x && b.Bounds.max.x >= x
                && b.Bounds.min.z <= -30f && b.Bounds.max.z >= -30f), "the tunnel floor at x " + x);
        }
        foreach (int id in new[] { 10, 11 })
            Assert.IsTrue(Data.doors.Exists(d => d.id == id && d.effect == "powered"), "tunnel door " + id);
        Assert.IsTrue(Data.infectedSpawns.Exists(s => s.door == 10 && s.position.y < 0f), "tunnel 10 spawns underground");
        Assert.IsTrue(Data.infectedSpawns.Exists(s => s.door == 11 && s.position.y < 0f), "tunnel 11 spawns underground");
    }

    // The Cargo Yard is open to the sky: its walls and fences stay solid (invisibly) up to 10 m, above a
    // jump and air dash from its 5.4 m container stacks, so nobody gets out onto the roofs or the regolith
    [Test]
    public void CargoYard_IsWalledAboveAJumpFromItsContainers()
    {
        float highest = Data.boxes.Where(b => b.collider && b.Bounds.min.x > 30.5f && b.Bounds.max.x < 69f
            && b.Bounds.min.z > 18.5f && b.Bounds.max.z < 59f && b.Bounds.max.y < 9f).Max(b => b.Bounds.max.y);
        Assert.AreEqual(5.4f, highest, 0.01f, "the container stacks' height changed: check the walls still clear a jump from them");
        const float height = 9.5f;
        for (float u = 19f; u <= 58f; u += 1f)
        {
            foreach (Vector3 p in new[] { new Vector3(30f, height, u), new Vector3(69.5f, height, u),
                         new Vector3(u + 12f, height, 18f), new Vector3(u + 12f, height, 59.5f) })
                Assert.IsTrue(Data.boxes.Exists(b => b.collider && b.Bounds.Contains(p)), "the Cargo Yard's edge is open at " + p);
        }
    }

    [Test]
    public void CargoYardArcTraps_AreClearAndBehindPoweredAccess()
    {
        Assert.AreEqual(3, Data.traps.Count(t => !t.paidOnly));
        Assert.IsTrue(Data.doors.Exists(d => d.id == 7 && d.effect == "powered"),
            "the Cargo Yard and its traps require restored power");
        CollectionAssert.AreEquivalent(new[] { 0, 106, 213 }, Data.traps.Where(t => !t.paidOnly).Select(t => t.phaseOffsetTicks));
        foreach (OfficeMapData.Trap trap in Data.traps)
        {
            AssertStandsClear(new Vector3(trap.center.x, 0f, trap.center.z), "an arc trap");
            if (!trap.paidOnly) Assert.AreEqual(new Vector3(4f, 1.8f, 4f), trap.size);
        }
    }

    [Test]
    public void ScrapArcTraps_GuardTheWorkshopAndCrewCorridors()
    {
        var paid = Data.traps.Where(t => t.paidOnly).ToList();
        Assert.AreEqual(2, paid.Count);
        foreach (float x in new[] { -27f, 27f })
            Assert.IsTrue(paid.Exists(t => Mathf.Abs(t.center.x - x) < 0.01f && t.center.z > -40f && t.center.z < -19f), "the corridor trap at x " + x);
    }

    [Test]
    public void OnlyTheOvercharger_HasAStation_TheModificationsAreSoldAtWorkshops()
    {
        CollectionAssert.AreEquivalent(new[] { (int)CoopMod.Overcharger }, Data.stations.Select(s => s.kind));
        Assert.GreaterOrEqual(Data.workshops.Count, 5, "the drone modifications are sold at every Workshop");
        foreach (OfficeMapData.Station station in Data.stations)
        {
            string what = StationRules.Definition((CoopMod)station.kind).Name + " station";
            AssertStandsClear(station.position, what);
            Assert.Greater(station.emblem.y, station.position.y + 2f, what + "'s emblem");
            Assert.Less(Vector3.Distance(new Vector3(station.position.x, 0f, station.position.z), new Vector3(station.emblem.x, 0f, station.emblem.z)),
                StationRules.StationReach + 0.5f, what + "'s emblem is far from where it's used");
            Assert.IsTrue(Data.materials.Exists(m => m.name == "station_" + station.kind), what + " has no colour");
        }
        // The Overcharger replaces the Observatory's Workshop terminal
        Assert.IsTrue(Data.stations.Exists(s => s.kind == (int)CoopMod.Overcharger && s.position.x > 0f && s.position.z > 0f));
    }

    [Test]
    public void DoorDetail_FollowsRealDoors_WithStatusLights()
    {
        foreach (OfficeMapData.DoorVisual visual in Data.doorVisuals)
        {
            bool objectiveVisual = visual.door >= -4 && visual.door <= -1
                || visual.door <= -10 && visual.door >= -9 - AtmosphereRules.MaxInfectionStage;
            Assert.IsTrue(objectiveVisual || Data.doors.Exists(d => d.id == visual.door), "detail for a door or objective that doesn't exist");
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
    public void VisualIdentity_EveryAreaHasAMood_MachineryMoves_AndTheInfectionGrows()
    {
        foreach (string area in new[] { "landing", "workshop", "crew", "hub", "labs", "reactor", "biodome",
                                         "observatory", "cargo", "vault", "tunnels" })
            Assert.IsTrue(Data.zones.Exists(z => z.name == area && z.density > 0f && !string.IsNullOrEmpty(z.sound)), "no mood for " + area);
        var bounds = Data.zones.ConvertAll(z => z.bounds);
        Assert.AreEqual("reactor", Data.zones[AtmosphereRules.ZoneAt(bounds, new Vector3(44f, 1f, -8f))].name);
        Assert.AreEqual("tunnels", Data.zones[AtmosphereRules.ZoneAt(bounds, new Vector3(-43f, -3f, -30f))].name);
        Assert.AreEqual("vault", Data.zones[AtmosphereRules.ZoneAt(bounds, new Vector3(0f, -2f, 45f))].name);
        Assert.IsTrue(Data.zones.Exists(z => z.dark) && Data.zones.Exists(z => !z.dark), "some areas wait for power");
        Assert.IsTrue(Data.kinetics.Exists(k => k.power == KineticPower.Powered), "machinery that starts with the Reactor");
        Assert.IsTrue(Data.kinetics.Exists(k => k.power == KineticPower.Faulty), "machinery that twitches without power");
        foreach (OfficeMapData.Kinetic kinetic in Data.kinetics)
        {
            Assert.Greater(kinetic.axis.sqrMagnitude, 0.01f, "kinetic group " + kinetic.id + " has no axis");
            Assert.IsTrue(Data.kineticParts.Exists(x => x.group == kinetic.id), "kinetic group " + kinetic.id + " has no parts");
        }
        foreach (OfficeMapData.KineticPart part in Data.kineticParts)
        {
            Assert.IsTrue(Data.kinetics.Exists(k => k.id == part.group), "a part of a kinetic group that doesn't exist");
            Assert.That(part.material, Is.InRange(0, Data.materials.Count - 1));
        }
        for (int stage = 1; stage <= AtmosphereRules.MaxInfectionStage; stage++)
        {
            int id = -9 - stage;
            Assert.IsTrue(Data.doorVisuals.Exists(v => v.door == id && v.state == "open"), "nothing grows at infection stage " + stage);
        }
    }

    [Test]
    public void FacilityAnchorsAreUniqueCompleteAndStandClear()
    {
        var anchors = Data.facilityAnchors;
        Assert.AreEqual(22, anchors.Count);
        Assert.AreEqual(22, anchors.Select(a => a.kind + ":" + a.id).Distinct().Count());
        Assert.AreEqual(FacilityRules.UtilityCount, anchors.Count(a => a.kind == "utility"));
        Assert.AreEqual(FacilityRules.ContractCount, anchors.Count(a => a.kind == "contract"));
        Assert.AreEqual(SecretRules.ArchiveCount, anchors.Count(a => a.kind == "archive"));
        Assert.AreEqual(SecretRules.RelayCount, anchors.Count(a => a.kind == "relay"));
        foreach (var a in anchors)
        {
            Assert.IsTrue(a.door == 0 || Data.doors.Exists(d => d.id == a.door));
            AssertStandsClear(a.position, a.kind + " " + a.id);
        }
    }

    [Test]
    public void FacilityRevisionSeparatesOptionalInteractionsFromSpawnAndUpgradePoints()
    {
        var fixedPoints = Data.infectedSpawns.Select(p => p.position - Vector3.up * 1.2f)
            .Concat(Data.spawns.Select(p => p.position - Vector3.up * 1.2f))
            .Concat(Data.workshops).Concat(Data.stations.Select(p => p.position))
            .Concat(Data.coolingTerminals).Concat(new[] { Data.powerConsole, Data.ammoStation }).ToList();
        for (int i = 0; i < Data.facilityAnchors.Count; i++)
        {
            var anchor = Data.facilityAnchors[i];
            foreach (Vector3 other in fixedPoints.Concat(Data.facilityAnchors.Skip(i + 1).Select(a => a.position)))
            {
                Vector3 delta = anchor.position - other;
                if (Mathf.Abs(delta.y) >= 2.5f) continue;
                Assert.GreaterOrEqual(new Vector2(delta.x, delta.z).magnitude, 3.5f, anchor.kind + " " + anchor.id);
            }
        }
        Assert.IsTrue(Data.workshops.Exists(p => p.x > 30f && p.z > 18f), "Cargo Workshop");
    }

    [Test]
    public void MainQuest_HasEveryLocation_StandingClear()
    {
        var points = Data.questPoints;
        Assert.AreEqual(QuestRules.MapLogPoints, points.Count(p => p.kind == QuestPointKind.Log), "the third log is the Warden's");
        Vector3 device = points.First(p => p.kind == QuestPointKind.Device).position;
        var conduits = points.Where(p => p.kind == QuestPointKind.Conduit).ToList();
        Assert.AreEqual(3, conduits.Count, "conduits A-C round the device");
        foreach (var conduit in conduits)
        {
            float reach = new Vector2(conduit.position.x - device.x, conduit.position.z - device.z).magnitude;
            Assert.That(reach, Is.InRange(5f, 16f), "a conduit is a short run from the device");
        }
        Assert.AreEqual(0, points.Count(p => p.kind == QuestPointKind.Calibration), "the quest no longer has calibration terminals");
        foreach (QuestPointKind single in new[] { QuestPointKind.Device, QuestPointKind.Decoder, QuestPointKind.Extraction })
            Assert.AreEqual(1, points.Count(p => p.kind == single), single + " point");
        foreach (OfficeMapData.QuestPoint point in points)
            AssertStandsClear(point.position, "quest " + point.kind);
        // Extraction is at the Landing Bay shuttle; the decoder is in the Observatory, outside the Vault
        Vector3 extraction = points.First(p => p.kind == QuestPointKind.Extraction).position;
        Assert.Less(Mathf.Abs(extraction.x), 16f);
        Assert.Less(extraction.z, -36f);
        Vector3 decoder = points.First(p => p.kind == QuestPointKind.Decoder).position;
        Assert.That(decoder.z, Is.InRange(2f, 30f));
        Assert.IsFalse(QuestRules.InVault(decoder, Data.arena));
        Assert.IsTrue(QuestRules.InVault(Data.arena, Data.arena));
    }

    [Test]
    public void Interiors_AreRoofed()
    {
        // The map and death cameras stop under a ceiling collider; open sky is only over the Cargo Yard
        var inside = Data.spawns.ConvertAll(s => s.position);
        // The Cargo Yard is deliberately outdoors and now has its own Workshop.
        bool InCargoYard(Vector3 p) => p.x > 30f && p.x < 69.5f && p.z > 18f && p.z < 59.5f;
        bool HasRoof(Vector3 point) => Data.boxes.Exists(b => b.collider && b.Bounds.min.y > point.y + 3f && b.Bounds.min.y < point.y + 16f
            && b.Bounds.min.x <= point.x && point.x <= b.Bounds.max.x && b.Bounds.min.z <= point.z && point.z <= b.Bounds.max.z);
        var outdoorWorkshops = Data.workshops.Where(InCargoYard).ToList();
        Assert.AreEqual(1, outdoorWorkshops.Count, "expected one outdoor Cargo Yard Workshop");
        Assert.IsFalse(HasRoof(outdoorWorkshops[0]), "Cargo Yard Workshop must remain open to the sky");
        inside.AddRange(Data.workshops.Where(p => !InCargoYard(p)));
        inside.AddRange(Data.coolingTerminals);
        inside.Add(Data.arena);
        foreach (Vector3 point in inside)
            Assert.IsTrue(HasRoof(point), "no roof over " + point);
    }

    [Test]
    public void Geometry_StaysInsideTheMap()
    {
        foreach (OfficeMapData.Box box in Data.boxes)
        {
            Bounds b = box.Bounds;
            Assert.LessOrEqual(Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x)), HalfX + 1.6f, "box at " + box.center + " sticks out in x");
            Assert.LessOrEqual(Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z)), HalfZ + 1.6f, "box at " + box.center + " sticks out in z");
            Assert.That(b.min.y, Is.GreaterThanOrEqualTo(-5.01f));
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
        OfficeMapData objective = OfficeMapData.Parse("q 1 0 2\nr 3 0 4\nn 5 0 6\nj -8 2.5 -10 13 8 0 8 2.5 -10\n" +
                                                        "t 43 0.9 42 4 1.8 4 106\nt 1 0.9 2 4 1.8 4 0 paid\n" +
                                                        "u 6 10 0 12 12 2.9 12\no decode 0 0.75 13\no log -1 -4 2\n");
        Assert.AreEqual(QuestPointKind.Decoder, objective.questPoints[0].kind);
        Assert.AreEqual(new Vector3(0, 0.75f, 13), objective.questPoints[0].position);
        Assert.AreEqual(QuestPointKind.Log, objective.questPoints[1].kind);
        Assert.Throws<System.FormatException>(() => OfficeMapData.Parse("o shrine 0 0 0\n"));
        Assert.AreEqual(new Vector3(1, 0, 2), objective.coolingTerminals[0]);
        Assert.IsTrue(objective.hasPowerConsole);
        Assert.AreEqual(new Vector3(3, 0, 4), objective.powerConsole);
        Assert.IsTrue(objective.hasAmmoStation);
        Assert.AreEqual(new Vector3(5, 0, 6), objective.ammoStation);
        Assert.AreEqual(new Vector3(-8, 2.5f, -10), objective.launchPads[0].position);
        Assert.AreEqual(new Vector3(13, 8, 0), objective.launchPads[0].velocity);
        Assert.AreEqual(new Vector3(8, 2.5f, -10), objective.launchPads[0].landing);
        Assert.AreEqual(new Vector3(43, 0.9f, 42), objective.traps[0].center);
        Assert.AreEqual(new Vector3(4, 1.8f, 4), objective.traps[0].size);
        Assert.AreEqual(106, objective.traps[0].phaseOffsetTicks);
        Assert.IsFalse(objective.traps[0].paidOnly);
        Assert.IsTrue(objective.traps[1].paidOnly);
        Assert.AreEqual(6, objective.stations[0].kind);
        Assert.AreEqual(new Vector3(10, 0, 12), objective.stations[0].position);
        Assert.AreEqual(new Vector3(12, 2.9f, 12), objective.stations[0].emblem);
        OfficeMapData atmosphere = OfficeMapData.Parse("m a 1 1 1 1 none 1 0 opaque\n" +
                                                         "z labs 4 -4 -5 12 0 10 0.5 0.4 0.6 0.3 0.2 0.4 0.008 labs 1\n" +
                                                         "k 1 swing faulty 1 5 2 0 1 0 0.09 35 120\nx 1 a 1 4 2 0.4 0.4 2 30\n");
        Assert.AreEqual("labs", atmosphere.zones[0].name);
        Assert.AreEqual(new Vector3(-4, -5, 0), atmosphere.zones[0].bounds.min);
        Assert.AreEqual(new Vector3(4, 12, 10), atmosphere.zones[0].bounds.max);
        Assert.AreEqual(0.008f, atmosphere.zones[0].density, 1e-6f);
        Assert.IsTrue(atmosphere.zones[0].dark);
        Assert.AreEqual("labs", atmosphere.zones[0].sound);
        Assert.AreEqual(KineticMotion.Swing, atmosphere.kinetics[0].motion);
        Assert.AreEqual(KineticPower.Faulty, atmosphere.kinetics[0].power);
        Assert.AreEqual(new Vector3(1, 5, 2), atmosphere.kinetics[0].pivot);
        Assert.AreEqual(35f, atmosphere.kinetics[0].amount);
        Assert.AreEqual(1, atmosphere.kineticParts[0].group);
        Assert.AreEqual(30f, atmosphere.kineticParts[0].yaw);
    }
}
