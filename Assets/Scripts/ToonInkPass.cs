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

    // Rendering layers: the dark ink is drawn only for renderers with NearInk (the default layer). Player takes
    // it off distant drones on phones (FarInk keeps their mask non-empty); the coloured lines ignore it.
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
