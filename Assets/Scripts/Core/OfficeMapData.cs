using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// The Office map as data: the boxes, materials, signs, spawn points and Domination capture points ("y") that
// Tools/OfficeMap/generate.py writes to Assets/Resources/Maps/Office.txt. OfficeMap builds the
// scene from it. Other generated maps use the same format; Containment 09 (Tools/ContainmentMap)
// adds boxes turned about y (an optional yaw after a box's flags), slowly pulsing glow materials
// ("pulse"), and Outbreak lines: scrap and blast doors, boxes shown by a door's state or moving with
// it, infected spawns by section, Workshop and energy-refill terminals, Reactor cooling terminals and console, launch pads,
// arc traps, modification stations and the Weapon Overcharger, the
// boss's landing point, the main quest's locations ("o", QuestRules), and its visual identity: atmosphere zones (ambient light, fog and ambience per
// area) and kinetic prop groups (parts with no colliders that spin, swing or bob, see AtmosphereRules). Parsing lives here, with no scene access, so EditMode tests can check it.
public class OfficeMapData
{
    public enum MaterialKind { Opaque, Glass, Glow }

    // The most glass panes a map can have: the Manager keeps 2 bits of state for each
    public const int MaxPanes = 1024;

    public class MaterialDef
    {
        public string name;
        public Color color;
        // "none", "wood", "carpet", "checker", "tile", "concrete", "grass", "gravel", "boards",
        // "panels" or "mountains" (the frosted film, with see-through parts): a pattern drawn by OfficeMap
        public string texture;
        // Metres one repeat of the texture covers
        public float tile;
        public float smoothness;
        public MaterialKind kind;
        // A glow that slowly brightens and dims ("pulse" in the file)
        public bool pulse;
    }

    public struct Box
    {
        // Index into materials, or -1 for an invisible collider
        public int material;
        public Vector3 center, size;
        public bool collider;
        // Collider on the Glass layer: blocks players but not shots
        public bool glass;
        public bool castShadows;
        // Whether its bottom and top faces are drawn: not when they can never be seen (standing on a
        // floor, or pressed against the ceiling)
        public bool drawBottom, drawTop;
        // Scenery far from the play area: merged into bigger meshes
        public bool far;
        // Degrees turned about y (0 for most boxes)
        public float yaw, pitch;
        public Quaternion Rotation => Quaternion.Euler(pitch, yaw, 0f);
        public Bounds Bounds
        {
            get
            {
                if (pitch == 0f) return TurnedBounds(center, size, yaw);
                Vector3 x = Rotation * new Vector3(size.x, 0f, 0f);
                Vector3 y = Rotation * new Vector3(0f, size.y, 0f);
                Vector3 z = Rotation * new Vector3(0f, 0f, size.z);
                return new Bounds(center, new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                    Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z)));
            }
        }
    }

    // Only full, solid transport crates are eligible for the shallow visual chamfer.
    // The collider stays a box; the maximum 2 cm corner cut is smaller than typical prop detailing.
    public static float CargoChamfer(Box box, string material)
    {
        if (material != "crate" || !box.collider || box.glass || box.far || box.pitch != 0f ||
            box.size.x < 0.8f || box.size.z < 0.8f || box.size.y < 0.7f ||
            Mathf.Max(box.size.x, box.size.z) > 3.8f || box.size.y > 3.2f) return 0f;
        return Mathf.Min(0.02f, Mathf.Min(box.size.x, box.size.z) * 0.025f);
    }

    public static Bounds TurnedBounds(Vector3 center, Vector3 size, float yaw)
    {
        if (yaw == 0f) return new Bounds(center, size);
        float r = yaw * Mathf.Deg2Rad, c = Mathf.Abs(Mathf.Cos(r)), s = Mathf.Abs(Mathf.Sin(r));
        return new Bounds(center, new Vector3(c * size.x + s * size.z, size.y, s * size.x + c * size.z));
    }

    // A glass pane that cracks when shot and shatters on the second hit
    public struct Pane
    {
        public Vector3 center, size;
        // The frosted band across the pane (height 0 for none)
        public float frostY, frostHeight;
        public Bounds Bounds => new Bounds(center, size);
    }

    public struct Sign
    {
        public Vector3 position;
        public float yaw, height;
        public Color color;
        public string text;
    }

    // A Domination capture point ("y" lines), on the floor
    public struct CapturePoint
    {
        public string label;
        public Vector3 position;
        public float radius;
    }

    public struct Spawn
    {
        public Vector3 position;
        public float yaw;
        // The team whose side it's on (see SpawnSide), or -1 for anyone
        public int team;
    }

    // A door that blocks an opening until Outbreak opens it: bought with scrap ("route", "powered", "power") or
    // opened by the first boss wave ("boss"). Boxes with the same id open together.
    public struct Door
    {
        public int id;
        public int cost;
        public string effect;
        public string material;
        public Vector3 center, size;
        public string name;
        public Bounds Bounds => new Bounds(center, size);
    }

    // Detail that follows door state, or an Outbreak objective state (negative id). No collider:
    // door blocks alone decide whether a route is open.
    public struct DoorVisual
    {
        public int door;
        public string state;
        public int material;
        public Vector3 center, size;
        public float yaw;
        public Bounds Bounds => TurnedBounds(center, size, yaw);
    }

    // Where infected may come in, and the door that opens its section (0: open from the start)
    public struct InfectedSpawn
    {
        public Vector3 position;
        public int door;
    }

    // A deterministic launch impulse and the intended landing point for an Outbreak traversal pad
    public struct LaunchPad
    {
        public Vector3 position;
        public Vector3 velocity;
        public Vector3 landing;
    }

    // A floor trap gated by restored Outbreak power: periodically energized, or ("paid") only once a
    // survivor buys a discharge cycle; any trap can be bought into that faster, deadlier cycle
    public struct Trap
    {
        public Vector3 center, size;
        public int phaseOffsetTicks;
        public bool paidOnly;
    }

    // An Outbreak machine (StationRules): the kind (a CoopMod), where a survivor stands to use it and
    // where its spinning emblem floats
    public struct Station
    {
        public int kind;
        public Vector3 position, emblem;
    }

    // An area's atmosphere: the ambient light, fog and ambience loop (GameSfx.Ambience) while the
    // camera is inside; dark areas run dim on emergency lighting until Reactor power is restored
    public struct Zone
    {
        public string name;
        public Bounds bounds;
        public Color ambient, fog;
        public float density;
        public string sound;
        public bool dark;
    }

    // Parts that move together about a pivot (local and cosmetic): degrees or metres along the axis
    public struct Kinetic
    {
        public int id;
        public KineticMotion motion;
        public KineticPower power;
        public Vector3 pivot, axis;
        public float speed, amount, phase;
    }

    // A box of a kinetic group, in world space at rest; never a collider
    public struct KineticPart
    {
        public int group;
        public int material;
        public Vector3 center, size;
        public float yaw;
    }

    // A main-quest location (QuestRules, Manager.CoopQuest.cs): research logs, calibration terminals,
    // the containment device, the transmission decoder and the extraction point, in file order
    public struct QuestPoint
    {
        public QuestPointKind kind;
        public Vector3 position;
    }

    public struct FacilityAnchor
    {
        public string kind;
        public int id, door;
        public Vector3 position;
    }
    public readonly List<FacilityAnchor> facilityAnchors = new List<FacilityAnchor>();

    public readonly List<QuestPoint> questPoints = new List<QuestPoint>();
    public readonly List<Zone> zones = new List<Zone>();
    public readonly List<Kinetic> kinetics = new List<Kinetic>();
    public readonly List<KineticPart> kineticParts = new List<KineticPart>();
    public readonly List<Door> doors = new List<Door>();
    public readonly List<DoorVisual> doorVisuals = new List<DoorVisual>();
    public readonly List<InfectedSpawn> infectedSpawns = new List<InfectedSpawn>();
    public readonly List<LaunchPad> launchPads = new List<LaunchPad>();
    public readonly List<Trap> traps = new List<Trap>();
    public readonly List<Station> stations = new List<Station>();
    // Outbreak upgrade terminals: on a map with any, scrap upgrades are bought there
    public readonly List<Vector3> workshops = new List<Vector3>();
    // Outbreak Reactor objective interaction points
    public readonly List<Vector3> coolingTerminals = new List<Vector3>();
    public bool hasPowerConsole;
    public Vector3 powerConsole;
    public bool hasAmmoStation;
    public Vector3 ammoStation;
    public bool hasArena;
    // Where Patient Zero comes in
    public Vector3 arena;
    public readonly List<MaterialDef> materials = new List<MaterialDef>();
    public readonly List<Box> boxes = new List<Box>();
    public readonly List<Pane> panes = new List<Pane>();
    public readonly List<Sign> signs = new List<Sign>();
    public readonly List<Spawn> spawns = new List<Spawn>();
    public readonly List<CapturePoint> capturePoints = new List<CapturePoint>();
    // Size of the squares boxes are merged in (0: OfficeMap's default); "g" in the file. A small, dense
    // map draws fewer meshes with bigger squares.
    public float cellSize;
    public bool hasCamera;
    public Vector3 cameraPosition;
    public float cameraPitch, cameraYaw;

    public static OfficeMapData Parse(string text)
    {
        var data = new OfficeMapData();
        var materialIndex = new Dictionary<string, int>();
        string[] lines = text.Split('\n');
        for (int n = 0; n < lines.Length; n++)
        {
            string line = lines[n].Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            string[] p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            try
            {
                switch (p[0])
                {
                    case "m":
                        materialIndex[p[1]] = data.materials.Count;
                        data.materials.Add(new MaterialDef
                        {
                            name = p[1],
                            color = new Color(F(p[2]), F(p[3]), F(p[4]), F(p[5])),
                            texture = p[6],
                            tile = Mathf.Max(0.01f, F(p[7])),
                            smoothness = F(p[8]),
                            kind = p[9] == "glass" ? MaterialKind.Glass : p[9] == "glow" || p[9] == "pulse" ? MaterialKind.Glow : MaterialKind.Opaque,
                            pulse = p[9] == "pulse",
                        });
                        break;
                    case "b":
                        string flags = p[8];
                        int material = -1;
                        if (p[1] != "-" && !materialIndex.TryGetValue(p[1], out material))
                            throw new FormatException("unknown material " + p[1]);
                        bool colliderOnly = flags.Contains("o");
                        data.boxes.Add(new Box
                        {
                            material = colliderOnly ? -1 : material,
                            center = new Vector3(F(p[2]), F(p[3]), F(p[4])),
                            size = new Vector3(F(p[5]), F(p[6]), F(p[7])),
                            collider = colliderOnly || !flags.Contains("n"),
                            glass = flags.Contains("g"),
                            castShadows = !flags.Contains("s"),
                            drawBottom = !flags.Contains("b"),
                            drawTop = !flags.Contains("t"),
                            far = flags.Contains("f"),
                            yaw = p.Length > 9 ? F(p[9]) : 0f,
                            // Optional pitch is reserved for invisible collision ramps.
                            pitch = colliderOnly && p.Length > 10 ? F(p[10]) : 0f,
                        });
                        break;
                    case "p":
                        data.panes.Add(new Pane
                        {
                            center = new Vector3(F(p[1]), F(p[2]), F(p[3])),
                            size = new Vector3(F(p[4]), F(p[5]), F(p[6])),
                            frostY = F(p[7]),
                            frostHeight = F(p[8]),
                        });
                        break;
                    case "s":
                        data.spawns.Add(new Spawn
                        {
                            position = new Vector3(F(p[1]), F(p[2]), F(p[3])),
                            yaw = F(p[4]),
                            team = p.Length > 5 ? int.Parse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture) : -1,
                        });
                        break;
                    case "y":
                        data.capturePoints.Add(new CapturePoint
                        {
                            label = p[1],
                            position = new Vector3(F(p[2]), F(p[3]), F(p[4])),
                            radius = F(p[5]),
                        });
                        break;
                    case "l":
                        data.signs.Add(new Sign
                        {
                            position = new Vector3(F(p[1]), F(p[2]), F(p[3])),
                            yaw = F(p[4]),
                            height = F(p[5]),
                            color = new Color(F(p[6]), F(p[7]), F(p[8])),
                            text = string.Join(" ", p, 9, p.Length - 9),
                        });
                        break;
                    case "d":
                        data.doors.Add(new Door
                        {
                            id = int.Parse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture),
                            cost = int.Parse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture),
                            effect = p[3],
                            material = p[4],
                            center = new Vector3(F(p[5]), F(p[6]), F(p[7])),
                            size = new Vector3(F(p[8]), F(p[9]), F(p[10])),
                            name = string.Join(" ", p, 11, p.Length - 11),
                        });
                        break;
                    case "v":
                        if (!materialIndex.TryGetValue(p[3], out int visualMaterial))
                            throw new FormatException("unknown material " + p[3]);
                        data.doorVisuals.Add(new DoorVisual
                        {
                            door = int.Parse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture),
                            state = p[2],
                            material = visualMaterial,
                            center = new Vector3(F(p[4]), F(p[5]), F(p[6])),
                            size = new Vector3(F(p[7]), F(p[8]), F(p[9])),
                            yaw = p.Length > 10 ? F(p[10]) : 0f,
                        });
                        break;
                    case "e":
                        data.infectedSpawns.Add(new InfectedSpawn
                        {
                            position = new Vector3(F(p[1]), F(p[2]), F(p[3])),
                            door = int.Parse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        });
                        break;
                    case "w":
                        data.workshops.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
                        break;
                    case "q":
                        data.coolingTerminals.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
                        break;
                    case "r":
                        data.hasPowerConsole = true;
                        data.powerConsole = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                        break;
                    case "n":
                        data.hasAmmoStation = true;
                        data.ammoStation = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                        break;
                    case "j":
                        data.launchPads.Add(new LaunchPad
                        {
                            position = new Vector3(F(p[1]), F(p[2]), F(p[3])),
                            velocity = new Vector3(F(p[4]), F(p[5]), F(p[6])),
                            landing = new Vector3(F(p[7]), F(p[8]), F(p[9])),
                        });
                        break;
                    case "t":
                        data.traps.Add(new Trap
                        {
                            center = new Vector3(F(p[1]), F(p[2]), F(p[3])),
                            size = new Vector3(F(p[4]), F(p[5]), F(p[6])),
                            phaseOffsetTicks = int.Parse(p[7], NumberStyles.Integer, CultureInfo.InvariantCulture),
                            paidOnly = p.Length > 8 && p[8] == "paid",
                        });
                        break;
                    case "u":
                        data.stations.Add(new Station
                        {
                            kind = int.Parse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture),
                            position = new Vector3(F(p[2]), F(p[3]), F(p[4])),
                            emblem = new Vector3(F(p[5]), F(p[6]), F(p[7])),
                        });
                        break;
                    case "a":
                        data.hasArena = true;
                        data.arena = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                        break;
                    case "o":
                        if (!QuestRules.TryParsePoint(p[1], out QuestPointKind questKind))
                            throw new FormatException("unknown quest point " + p[1]);
                        data.questPoints.Add(new QuestPoint { kind = questKind, position = new Vector3(F(p[2]), F(p[3]), F(p[4])) });
                        break;
                    case "h":
                        int anchorId = int.Parse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture);
                        int anchorDoor = int.Parse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture);
                        int anchorLimit = p[1] switch
                        {
                            "utility" => FacilityRules.UtilityCount, "contract" => FacilityRules.ContractCount,
                            "archive" => SecretRules.ArchiveCount, "relay" => SecretRules.RelayCount,
                            "pickup" or "cache" => 1, _ => 0
                        };
                        if (anchorId < 0 || anchorId >= anchorLimit || anchorDoor < 0 || anchorDoor > CoopRules.MaxDoorId
                            || data.facilityAnchors.Exists(a => a.kind == p[1] && a.id == anchorId))
                            throw new FormatException("invalid or duplicate facility anchor " + p[1] + " " + anchorId);
                        data.facilityAnchors.Add(new FacilityAnchor { kind = p[1], id = anchorId, door = anchorDoor,
                            position = new Vector3(F(p[4]), F(p[5]), F(p[6])) });
                        break;
                    case "z":
                        Vector3 min = new Vector3(F(p[2]), F(p[4]), F(p[6])), max = new Vector3(F(p[3]), F(p[5]), F(p[7]));
                        var zoneBounds = new Bounds();
                        zoneBounds.SetMinMax(Vector3.Min(min, max), Vector3.Max(min, max));
                        data.zones.Add(new Zone
                        {
                            name = p[1],
                            bounds = zoneBounds,
                            ambient = new Color(F(p[8]), F(p[9]), F(p[10])),
                            fog = new Color(F(p[11]), F(p[12]), F(p[13])),
                            density = F(p[14]),
                            sound = p[15],
                            dark = p[16] == "1",
                        });
                        break;
                    case "k":
                        if (!AtmosphereRules.TryParse(p[2], p[3], out KineticMotion motion, out KineticPower power))
                            throw new FormatException("unknown motion " + p[2] + " " + p[3]);
                        data.kinetics.Add(new Kinetic
                        {
                            id = int.Parse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture),
                            motion = motion,
                            power = power,
                            pivot = new Vector3(F(p[4]), F(p[5]), F(p[6])),
                            axis = new Vector3(F(p[7]), F(p[8]), F(p[9])),
                            speed = F(p[10]),
                            amount = F(p[11]),
                            phase = F(p[12]),
                        });
                        break;
                    case "x":
                        if (!materialIndex.TryGetValue(p[2], out int partMaterial))
                            throw new FormatException("unknown material " + p[2]);
                        data.kineticParts.Add(new KineticPart
                        {
                            group = int.Parse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture),
                            material = partMaterial,
                            center = new Vector3(F(p[3]), F(p[4]), F(p[5])),
                            size = new Vector3(F(p[6]), F(p[7]), F(p[8])),
                            yaw = p.Length > 9 ? F(p[9]) : 0f,
                        });
                        break;
                    case "g":
                        data.cellSize = F(p[1]);
                        break;
                    case "c":
                        data.hasCamera = true;
                        data.cameraPosition = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                        data.cameraPitch = F(p[4]);
                        data.cameraYaw = F(p[5]);
                        break;
                    default:
                        throw new FormatException("unknown line type " + p[0]);
                }
            }
            catch (Exception e) when (e is FormatException || e is IndexOutOfRangeException)
            {
                throw new FormatException("Office map line " + (n + 1) + ": " + e.Message, e);
            }
        }
        return data;
    }

    private static float F(string s)
    {
        return float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    }
}
