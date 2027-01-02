using UnityEngine;
using UnityEngine.Rendering;

// One floating robotic hand, drawn: the palm and eight finger joints under a tracked point that DroneHands moves.
// Its shell and its dark parts are one skinned mesh each, its glowing knuckle strip and heel ring a plain one, all shared by
// every hand (HandShape); a distant hand is a single still mesh instead. Poses come from HandMoves through Pose.
// Props hang on the tracked point (Root), never on the fingers. No colliders; cosmetic only.
public sealed class DroneHand
{
    private static readonly Mesh[] meshes = new Mesh[6], stillMeshes = new Mesh[2];
    private static Matrix4x4[] bindPoses;

    public readonly Transform Root;
    public readonly Renderer Shell, StillShell, Strip;
    private readonly Renderer dark;
    private readonly Transform[] bones = new Transform[HandRig.Bones];
    private readonly bool left;

    public bool Simple { get; private set; }
    // The pose on screen now
    public HandPose Shown { get; private set; }

    public DroneHand(Transform parent, string name, bool left)
    {
        this.left = left;
        Root = new GameObject(name).transform;
        Root.SetParent(parent, false);
        for (int i = 0; i < bones.Length; i++)
        {
            int over = HandRig.Parent(i);
            bones[i] = new GameObject(i == HandRig.Palm ? "Palm" : "Joint " + i).transform;
            bones[i].SetParent(over < 0 ? Root : bones[over], false);
            bones[i].localPosition = HandRig.JointPosition(i, left);
        }
        Shell = Skinned("Shell", HandShape.Part.Shell, DroneBody.ShellMaterial, true);
        dark = Skinned("Joints", HandShape.Part.Dark, DroneBody.Steady(DroneBody.ShellMaterial, DroneBody.SkinColor(HandStyles.PlainInnerRgb)), false);
        Strip = Plain("Lights", SharedMesh(HandShape.Part.Strip, left), DroneBody.GlowMaterial, false);
        StillShell = Plain("Distant Shell", StillMesh(left), DroneBody.ShellMaterial, true);
        StillShell.enabled = false;
        Pose(HandMoves.Plain(left));
    }

    // The colour of the joints and the palm's inside; not while they are see-through (spawn protection)
    internal void PaintInner(Color color)
    {
        if (dark.sharedMaterial == null || dark.sharedMaterial.renderQueue < 3000) dark.sharedMaterial = DroneBody.Steady(DroneBody.ShellMaterial, color);
    }

    // Poses the joints. A distant hand only turns as a whole.
    public void Pose(in HandPose pose)
    {
        Shown = pose;
        bones[HandRig.Palm].localPosition = pose.offset;
        bones[HandRig.Palm].localRotation = pose.turn;
        if (Simple) return;
        for (int i = 1; i < bones.Length; i++) bones[i].localRotation = HandRig.JointRotation(i, pose, left);
    }

    // One still, closed mesh instead of the jointed ones. Both are never on at once.
    public void SetSimple(bool simple)
    {
        if (simple == Simple) return;
        Simple = simple;
        if (!simple) Pose(Shown);
        Shell.enabled = dark.enabled = !simple;
        StillShell.enabled = simple;
    }

    private Renderer Skinned(string name, HandShape.Part part, Material material, bool shadows)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(Root, false);
        SkinnedMeshRenderer renderer = child.AddComponent<SkinnedMeshRenderer>();
        renderer.sharedMesh = SharedMesh(part, left);
        renderer.bones = bones;
        renderer.rootBone = bones[HandRig.Palm];
        // Holds the open hand in every pose, so it's never measured again
        renderer.localBounds = new Bounds(new Vector3(0f, -0.01f, 0.02f) * HandRig.Scale, Vector3.one * (0.34f * HandRig.Scale));
        renderer.quality = SkinQuality.Bone1;
        renderer.updateWhenOffscreen = false;
        renderer.skinnedMotionVectors = false;
        return Dress(renderer, material, shadows);
    }

    private Renderer Plain(string name, Mesh mesh, Material material, bool shadows)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(bones[HandRig.Palm], false);
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        return Dress(child.AddComponent<MeshRenderer>(), material, shadows);
    }

    private static Renderer Dress(Renderer renderer, Material material, bool shadows)
    {
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return renderer;
    }

    private static Mesh SharedMesh(HandShape.Part part, bool left)
    {
        int key = (int)part * 2 + (left ? 1 : 0);
        if (meshes[key] != null) return meshes[key];
        HandShape.Data data = HandShape.Build(part, left, false);
        Mesh mesh = ToMesh(data, "Drone Hand " + part + (left ? " L" : " R"));
        if (part != HandShape.Part.Strip)
        {
            // Every point is already in its own bone's space
            if (bindPoses == null)
            {
                bindPoses = new Matrix4x4[HandRig.Bones];
                for (int i = 0; i < bindPoses.Length; i++) bindPoses[i] = Matrix4x4.identity;
            }
            var weights = new BoneWeight[data.bones.Count];
            for (int i = 0; i < weights.Length; i++) weights[i] = new BoneWeight { boneIndex0 = data.bones[i], weight0 = 1f };
            mesh.boneWeights = weights;
            mesh.bindposes = bindPoses;
        }
        return meshes[key] = mesh;
    }

    private static Mesh StillMesh(bool left)
    {
        int key = left ? 1 : 0;
        if (stillMeshes[key] != null) return stillMeshes[key];
        return stillMeshes[key] = ToMesh(HandShape.Frozen(HandShape.Part.Shell, left, HandMoves.Plain(left)), "Distant Drone Hand" + (left ? " L" : " R"));
    }

    private static Mesh ToMesh(HandShape.Data data, string name)
    {
        Mesh mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
        mesh.SetVertices(data.vertices);
        mesh.SetNormals(data.normals);
        mesh.SetUVs(0, data.uvs);
        mesh.SetTriangles(data.triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
