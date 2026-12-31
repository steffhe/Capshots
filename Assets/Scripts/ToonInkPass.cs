using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

// Draws the cel shading's outlines (ToonLook) in a step of their own, after the solid world and the sky: first
// the ink round drones, caps and guns, then the lines in the drones' own colours round that (EnemyRim).
// Drawn together with the surfaces, a material's ink would keep URP from batching either of them.
// Runs for every camera while the outlines are on; local and cosmetic.
public class ToonInkPass : ScriptableRenderPass
{
    // The LightMode of every outline pass. URP doesn't know it, so nothing else draws them.
    public const string LightMode = "CapshotsInk";

    // Rendering layers: the dark ink is drawn only for renderers with NearInk (the default layer). DistantInk
    // takes it off distant drones (FarInk keeps their mask non-empty); the coloured lines ignore it.
    public const uint NearInk = 1u, FarInk = 1u << 8;

    private static readonly ShaderTagId tag = new ShaderTagId(LightMode);
    private static ToonInkPass pass;

    private class PassData
    {
        public RendererListHandle ink, lines;
    }

    private ToonInkPass()
    {
        renderPassEvent = RenderPassEvent.AfterRenderingSkybox;
    }

    public static void Begin()
    {
        End();
        RenderPipelineManager.beginCameraRendering += Enqueue;
    }

    public static void End() => RenderPipelineManager.beginCameraRendering -= Enqueue;

    private static void Enqueue(ScriptableRenderContext context, Camera camera)
    {
        if (!ToonLook.Inked) return;
        ScriptableRenderer renderer = camera.TryGetComponent(out UniversalAdditionalCameraData data) ? data.scriptableRenderer
            : UniversalRenderPipeline.asset != null ? UniversalRenderPipeline.asset.scriptableRenderer : null;
        if (renderer == null) return;
        if (pass == null) pass = new ToonInkPass();
        renderer.EnqueuePass(pass);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        var resources = frameData.Get<UniversalResourceData>();
        var rendering = frameData.Get<UniversalRenderingData>();
        var camera = frameData.Get<UniversalCameraData>();
        DrawingSettings drawing = RenderingUtils.CreateDrawingSettings(tag, rendering, camera,
            frameData.Get<UniversalLightData>(), camera.defaultOpaqueSortFlags);
        drawing.perObjectData = PerObjectData.None;

        using (var builder = renderGraph.AddRasterRenderPass<PassData>("Capshots Ink", out PassData data))
        {
            data.ink = renderGraph.CreateRendererList(new RendererListParams(rendering.cullResults, drawing,
                new FilteringSettings(RenderQueueRange.opaque, -1, NearInk)));
            data.lines = renderGraph.CreateRendererList(new RendererListParams(rendering.cullResults, drawing,
                new FilteringSettings(RenderQueueRange.transparent)));
            builder.UseRendererList(data.ink);
            builder.UseRendererList(data.lines);
            builder.SetRenderAttachment(resources.activeColorTexture, 0);
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
            builder.SetRenderFunc(static (PassData passData, RasterGraphContext graph) =>
            {
                graph.cmd.DrawRendererList(passData.ink);
                graph.cmd.DrawRendererList(passData.lines);
            });
        }
    }
}

// Takes the dark ink off one drone (a player's or an infected's) beyond Range of the view, further through a
// scope: it is an extra draw for every part of the drone, its gun and cap, and the coloured line, which stays,
// already marks the drone. Rendering layers light nothing here (light layers are off). Local and cosmetic; its
// owner calls Refresh every frame.
public sealed class DistantInk
{
    // Metres: off beyond Range, back on within KeepShare of it
    private const float Range = 10f, KeepShare = 0.9f, PartsRecheck = 1f;

    private static readonly List<Renderer> scan = new List<Renderer>();
    private static int viewFrame = -1;
    private static bool inked;
    private static Vector3 eye;
    private static float range;

    private readonly List<(Renderer Part, uint Mask)> parts = new List<(Renderer, uint)>();
    private bool off;
    private float checkedAt;

    // Once a frame for all drones: where the view is and how far away its ink shows
    private static void ReadView()
    {
        if (viewFrame == Time.frameCount) return;
        viewFrame = Time.frameCount;
        // Low quality draws no dark ink at all (ToonLook)
        Camera view = ToonLook.Inked && !GameSettings.LowDetail ? Manager.ViewCamera : null;
        inked = view != null;
        if (!inked) return;
        eye = view.transform.position;
        range = Range * Mathf.Max(1f, Mathf.Tan(GameSettings.DefaultFov * 0.5f * Mathf.Deg2Rad) /
            Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad));
    }

    public void Refresh(Component drone)
    {
        ReadView();
        float limit = off ? range * KeepShare : range;
        bool drop = inked && (drone.transform.position - eye).sqrMagnitude > limit * limit;
        if (drop == off && (!drop || Time.unscaledTime - checkedAt < PartsRecheck)) return;
        if (drop)
        {
            // Also catches parts made since the last look (a gun form shown for the first time, a new cap)
            checkedAt = Time.unscaledTime;
            drone.GetComponentsInChildren(true, scan);
            foreach (Renderer r in scan)
            {
                if ((r.renderingLayerMask & ToonInkPass.NearInk) == 0) continue;
                parts.Add((r, r.renderingLayerMask));
                r.renderingLayerMask = (r.renderingLayerMask & ~ToonInkPass.NearInk) | ToonInkPass.FarInk;
            }
            scan.Clear();
        }
        else
        {
            foreach ((Renderer part, uint mask) in parts)
                if (part != null) part.renderingLayerMask = mask;
            parts.Clear();
        }
        off = drop;
    }
}
