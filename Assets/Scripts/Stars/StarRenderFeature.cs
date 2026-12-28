using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public sealed class StarRenderFeature : ScriptableRendererFeature
{
    [SerializeField] private Shader compositeShader;
    [SerializeField] private Shader finalCompositeShader;
    [SerializeField] private Shader starBloomShader;

    // Kept for compatibility with DustVolumeRenderFeature. Dust extinction is not used here.
    public static bool RealisticExtinctionModeActive => false;

    private StarRasterizer rasterizer;
    private DustSpriteRenderer dustSpriteRenderer;
    private ClusterStarDataProvider clusterStarDataProvider;
    private StarRenderPass renderPass;
    private StarFinalCompositePass finalCompositePass;
    private readonly StarFrameState frameState = new StarFrameState();

    public override void Create()
    {
        if (compositeShader == null)
            compositeShader = Shader.Find("Hidden/StarComposite");

        if (finalCompositeShader == null)
            finalCompositeShader = Shader.Find("Hidden/SpaceSkyComposite");

        if (starBloomShader == null)
            starBloomShader = Shader.Find("Hidden/StarBloom");

        int afterSkybox = (int)RenderPassEvent.AfterRenderingSkybox;

        renderPass = new StarRenderPass(compositeShader, starBloomShader, frameState);
        renderPass.renderPassEvent = (RenderPassEvent)(afterSkybox + 1);

        finalCompositePass = new StarFinalCompositePass(finalCompositeShader, frameState);
        finalCompositePass.renderPassEvent = (RenderPassEvent)(afterSkybox + 2);
    }

    public override void AddRenderPasses(
        ScriptableRenderer renderer,
        ref RenderingData renderingData)
    {
        CameraData cameraData = renderingData.cameraData;
        if (cameraData.cameraType != CameraType.Game ||
            cameraData.renderType == CameraRenderType.Overlay)
            return;

        if (rasterizer == null)
        {
            rasterizer = FindAnyObjectByType<StarRasterizer>();
            renderPass.SetRasterizer(rasterizer);
        }

        if (dustSpriteRenderer == null)
            dustSpriteRenderer = FindAnyObjectByType<DustSpriteRenderer>();

        if (dustSpriteRenderer != null)
        {
            dustSpriteRenderer.SetEnhancedMode(true);
            dustSpriteRenderer.SetTargetCamera(cameraData.camera);
        }

        if (clusterStarDataProvider == null)
            clusterStarDataProvider = FindAnyObjectByType<ClusterStarDataProvider>();

        renderPass.SetDustSpriteRenderer(dustSpriteRenderer);
        renderPass.SetClusterStarDataProvider(clusterStarDataProvider);
        frameState.ready = false;

        if (rasterizer == null || !rasterizer.enabled)
            return;

        renderer.EnqueuePass(renderPass);
        renderer.EnqueuePass(finalCompositePass);
    }

    protected override void Dispose(bool disposing)
    {
        renderPass?.Dispose();
        renderPass = null;

        finalCompositePass?.Dispose();
        finalCompositePass = null;
        frameState.ready = false;
    }

    private sealed class StarFrameState
    {
        public bool ready;
    }

    // Stars and their custom glow are composited after URP post-processing.
    // This keeps Unity Bloom from re-thresholding the 2x2 star pixels.
    private sealed class StarFinalCompositePass : ScriptableRenderPass
    {
        private readonly StarFrameState frameState;
        private readonly Material material;

        private static readonly int StarHDRID = Shader.PropertyToID("_StarHDR");
        private static readonly int StarTransmittanceID = Shader.PropertyToID("_StarTransmittance");
        private static readonly int StarGlow0ID = Shader.PropertyToID("_StarGlow0");
        private static readonly int StarGlow1ID = Shader.PropertyToID("_StarGlow1");
        private static readonly int StarGlow2ID = Shader.PropertyToID("_StarGlow2");

        public StarFinalCompositePass(Shader shader, StarFrameState state)
        {
            requiresIntermediateTexture = true;
            frameState = state;
            if (shader != null)
                material = CoreUtils.CreateEngineMaterial(shader);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!frameState.ready || material == null)
                return;

            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            TextureHandle cameraColor = resourceData.activeColorTexture;
            if (!cameraColor.IsValid())
                return;

            TextureDesc descriptor = cameraColor.GetDescriptor(renderGraph);
            descriptor.depthBufferBits = DepthBits.None;
            descriptor.msaaSamples = MSAASamples.None;
            descriptor.bindTextureMS = false;
            descriptor.clearBuffer = false;
            descriptor.name = "Camera With Stable Stars";
            TextureHandle finalTarget = renderGraph.CreateTexture(descriptor);

            using (var builder = renderGraph.AddRasterRenderPass<FinalCompositePassData>(
                "Composite Stars After Post Processing", out FinalCompositePassData data))
            {
                data.material = material;
                data.cameraColor = cameraColor;

                builder.UseTexture(cameraColor, AccessFlags.Read);
                builder.UseGlobalTexture(StarHDRID, AccessFlags.Read);
                builder.UseGlobalTexture(StarTransmittanceID, AccessFlags.Read);
                builder.UseGlobalTexture(StarGlow0ID, AccessFlags.Read);
                builder.UseGlobalTexture(StarGlow1ID, AccessFlags.Read);
                builder.UseGlobalTexture(StarGlow2ID, AccessFlags.Read);
                builder.SetRenderAttachment(finalTarget, 0, AccessFlags.Write);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(
                    static (FinalCompositePassData passData, RasterGraphContext context) =>
                        Blitter.BlitTexture(
                            context.cmd,
                            passData.cameraColor,
                            new Vector4(1f, 1f, 0f, 0f),
                            passData.material,
                            0));
            }

            resourceData.cameraColor = finalTarget;
        }

        public void Dispose()
        {
            if (material != null)
                CoreUtils.Destroy(material);
        }

        private sealed class FinalCompositePassData
        {
            public Material material;
            public TextureHandle cameraColor;
        }
    }

    private sealed class StarRenderPass : ScriptableRenderPass
    {
        private Material starCompositeMaterial;
        private Material starBloomMaterial;
        private StarRasterizer rasterizer;
        private readonly StarFrameState frameState;
        private DustSpriteRenderer dustSpriteRenderer;
        private ClusterStarDataProvider clusterStarDataProvider;
        private bool dustPassWarningLogged;

        private GraphicsBuffer starLuminance;
        private GraphicsBuffer starBloomLuminance;
        private GraphicsBuffer starDepthColor;
        private int bufferWidth;
        private int bufferHeight;
        private int bufferEyeCount;

        private readonly List<GraphicsBuffer> starBuffers = new List<GraphicsBuffer>();
        private readonly List<int> starCounts = new List<int>();
        private readonly List<BufferHandle> starBufferHandles = new List<BufferHandle>();
        private readonly List<int> starCountArray = new List<int>();
        private readonly List<float> starFades = new List<float>();
        private readonly List<float> validStarFades = new List<float>();

        private static readonly int WidthID = Shader.PropertyToID("_Width");
        private static readonly int HeightID = Shader.PropertyToID("_Height");
        private static readonly int EyeCountID = Shader.PropertyToID("_EyeCount");
        private static readonly int StarCountID = Shader.PropertyToID("_StarCount");
        private static readonly int StarLuminanceID = Shader.PropertyToID("_StarLuminance");
        private static readonly int StarBloomLuminanceID = Shader.PropertyToID("_StarBloomLuminance");
        private static readonly int StarDepthColorID = Shader.PropertyToID("_StarDepthColor");
        private static readonly int StarsID = Shader.PropertyToID("_Stars");
        private static readonly int ClustersID = Shader.PropertyToID("_Clusters");
        private static readonly int ClusterCountID = Shader.PropertyToID("_ClusterCount");
        private static readonly int ClusterBrightnessScaleID = Shader.PropertyToID("_ClusterBrightnessScale");
        private static readonly int ClusterGlowScaleID = Shader.PropertyToID("_ClusterGlowScale");
        private static readonly int ClusterHaloRadiusScaleID = Shader.PropertyToID("_ClusterHaloRadiusScale");
        private static readonly int ClusterMaxHaloRadiusPixelsID = Shader.PropertyToID("_ClusterMaxHaloRadiusPixels");
        private static readonly int ProjectionScaleY0ID = Shader.PropertyToID("_ProjectionScaleY0");
        private static readonly int ProjectionScaleY1ID = Shader.PropertyToID("_ProjectionScaleY1");
        private static readonly int ViewProj0ID = Shader.PropertyToID("_ViewProj0");
        private static readonly int ViewProj1ID = Shader.PropertyToID("_ViewProj1");
        private static readonly int View0ID = Shader.PropertyToID("_View0");
        private static readonly int View1ID = Shader.PropertyToID("_View1");
        private static readonly int EyePosition0ID = Shader.PropertyToID("_EyePosition0");
        private static readonly int EyePosition1ID = Shader.PropertyToID("_EyePosition1");
        private static readonly int DepthMaxID = Shader.PropertyToID("_DepthMax");
        private static readonly int BrightnessID = Shader.PropertyToID("_BrightnessMultiplier");
        private static readonly int BloomThresholdID = Shader.PropertyToID("_StarBloomThreshold");
        private static readonly int BloomSoftKneeID = Shader.PropertyToID("_StarBloomSoftKnee");
        private static readonly int BloomIntensityID = Shader.PropertyToID("_StarBloomIntensity");
        private static readonly int FixedScaleID = Shader.PropertyToID("_FixedScale");
        private static readonly int ColorMinID = Shader.PropertyToID("_ColorMin");
        private static readonly int ColorMaxID = Shader.PropertyToID("_ColorMax");
        private static readonly int StorageScaleInvID = Shader.PropertyToID("_StorageScaleInv");
        private static readonly int StarHDRID = Shader.PropertyToID("_StarHDR");
        private static readonly int StarTransmittanceID = Shader.PropertyToID("_StarTransmittance");
        private static readonly int StarGlow0ID = Shader.PropertyToID("_StarGlow0");
        private static readonly int StarGlow1ID = Shader.PropertyToID("_StarGlow1");
        private static readonly int StarGlow2ID = Shader.PropertyToID("_StarGlow2");

        public StarRenderPass(Shader compositeShader, Shader starBloomShader, StarFrameState sharedFrameState)
        {
            requiresIntermediateTexture = true;
            ConfigureInput(ScriptableRenderPassInput.Depth);
            frameState = sharedFrameState;

            if (compositeShader != null)
                starCompositeMaterial = CoreUtils.CreateEngineMaterial(compositeShader);

            if (starBloomShader != null)
                starBloomMaterial = CoreUtils.CreateEngineMaterial(starBloomShader);
        }

        public void SetRasterizer(StarRasterizer value) => rasterizer = value;
        public void SetDustSpriteRenderer(DustSpriteRenderer value) => dustSpriteRenderer = value;
        public void SetClusterStarDataProvider(ClusterStarDataProvider value) => clusterStarDataProvider = value;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            frameState.ready = false;

            if (rasterizer == null || !rasterizer.enabled ||
                rasterizer.RasterizerCompute == null || rasterizer.StarLoader == null ||
                starCompositeMaterial == null || starBloomMaterial == null)
                return;

            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            TextureHandle cameraColor = resourceData.activeColorTexture;
            if (!cameraColor.IsValid())
                return;

            Camera camera = cameraData.camera;
            if (camera == null)
                return;

            int width = cameraData.cameraTargetDescriptor.width;
            int height = cameraData.cameraTargetDescriptor.height;
            int eyeCount = cameraData.xr.enabled && cameraData.xr.viewCount >= 2 ? 2 : 1;
            if (!EnsureBuffers(width, height, eyeCount))
                return;

            float starDepthMax = Mathf.Max(camera.farClipPlane, 5000f);

            starBuffers.Clear();
            starCounts.Clear();
            starFades.Clear();
            rasterizer.GetLoadedStarBuffers(starBuffers, starCounts, starFades);

            starBufferHandles.Clear();
            starCountArray.Clear();
            validStarFades.Clear();
            for (int i = 0; i < starBuffers.Count; i++)
            {
                GraphicsBuffer buffer = starBuffers[i];
                int count = starCounts[i];
                if (buffer == null || count <= 0)
                    continue;

                starBufferHandles.Add(renderGraph.ImportBuffer(buffer));
                starCountArray.Add(count);
                validStarFades.Add(i < starFades.Count ? starFades[i] : 1f);
            }

            BufferHandle luminanceHandle = renderGraph.ImportBuffer(starLuminance);
            BufferHandle bloomLuminanceHandle = renderGraph.ImportBuffer(starBloomLuminance);
            BufferHandle depthColorHandle = renderGraph.ImportBuffer(starDepthColor);

            GraphicsBuffer clusterGpuBuffer = clusterStarDataProvider != null
                ? clusterStarDataProvider.GpuBuffer
                : null;
            int clusterCount = clusterStarDataProvider != null
                ? clusterStarDataProvider.VisibleCount
                : 0;
            BufferHandle clusterBufferHandle = default;
            if (clusterGpuBuffer != null && clusterCount > 0)
                clusterBufferHandle = renderGraph.ImportBuffer(clusterGpuBuffer);
            else
                clusterCount = 0;

            GetCameraMatrices(
                cameraData,
                camera,
                out Matrix4x4 viewProjLeft,
                out Matrix4x4 viewProjRight,
                out Matrix4x4 viewLeft,
                out Matrix4x4 viewRight,
                out Vector4 eyePositionLeft,
                out Vector4 eyePositionRight,
                out float projectionScaleY0,
                out float projectionScaleY1);

            AddComputePass(
                renderGraph,
                luminanceHandle,
                bloomLuminanceHandle,
                depthColorHandle,
                starBufferHandles,
                starCountArray,
                validStarFades,
                width,
                height,
                eyeCount,
                viewProjLeft,
                viewProjRight,
                viewLeft,
                viewRight,
                eyePositionLeft,
                eyePositionRight,
                starDepthMax,
                clusterBufferHandle,
                clusterCount,
                clusterStarDataProvider != null ? clusterStarDataProvider.ClusterBrightnessScale : 1f,
                clusterStarDataProvider != null ? clusterStarDataProvider.ClusterGlowScale : 1f,
                clusterStarDataProvider != null ? clusterStarDataProvider.ClusterHaloRadiusScale : 1f,
                clusterStarDataProvider != null ? clusterStarDataProvider.MaxClusterHaloRadiusPixels : 16f,
                projectionScaleY0,
                projectionScaleY1);

            TextureHandle starHDR = CreateTexture(
                renderGraph,
                cameraColor,
                GraphicsFormat.R16G16B16A16_SFloat,
                "Star HDR",
                false,
                Color.clear,
                MSAASamples.None);

            AddStarBufferPass(
                renderGraph,
                starHDR,
                luminanceHandle,
                depthColorHandle,
                width,
                height,
                eyeCount);

            TextureHandle starBloomSource = CreateTexture(
                renderGraph,
                cameraColor,
                GraphicsFormat.R16G16B16A16_SFloat,
                "Star Bloom Source",
                false,
                Color.clear,
                MSAASamples.None);

            AddStarBloomSourcePass(
                renderGraph,
                starBloomSource,
                bloomLuminanceHandle,
                depthColorHandle,
                width,
                height,
                eyeCount);

            // A white value means no dust attenuation. The dust draw multiplies this
            // by (1 - alpha) only for dust fragments in front of the nearest star.
            TextureHandle transmittance = CreateTexture(
                renderGraph,
                cameraColor,
                GraphicsFormat.R8_UNorm,
                "Star Dust Transmittance",
                true,
                Color.white,
                GetColorAttachmentSamples(cameraColor, renderGraph));

            DustSpriteRenderer dust = dustSpriteRenderer;
            Mesh dustMesh = null;
            Material dustMaterial = null;
            int dustCount = 0;
            MaterialPropertyBlock dustProperties = null;
            bool drawDust = dust != null && dust.TryPrepareRender(
                camera,
                starDepthColor,
                starDepthMax,
                width,
                height,
                eyeCount,
                out dustMesh,
                out dustMaterial,
                out dustCount,
                out dustProperties);

            int dustColorPass = drawDust ? dustMaterial.FindPass("DustColor") : -1;
            int dustTransmittancePass = drawDust ? dustMaterial.FindPass("StarTransmittance") : -1;

            if (drawDust && dustColorPass >= 0)
            {
                AddDustColorPass(
                    renderGraph,
                    cameraColor,
                    resourceData.activeDepthTexture,
                    dustMesh,
                    dustMaterial,
                    dustCount,
                    dustProperties,
                    dustColorPass);
            }

            if (drawDust && dustTransmittancePass >= 0)
            {
                AddDustTransmittancePass(
                    renderGraph,
                    transmittance,
                    depthColorHandle,
                    dustMesh,
                    dustMaterial,
                    dustCount,
                    dustProperties,
                    dustTransmittancePass);
            }
            else
            {
                AddClearTransmittancePass(renderGraph, transmittance);
            }

            if (drawDust && (dustColorPass < 0 || dustTransmittancePass < 0) &&
                !dustPassWarningLogged)
            {
                Debug.LogError(
                    $"StarRenderFeature: Dust shader '{dustMaterial.shader.name}' must contain passes named " +
                    "'DustColor' and 'StarTransmittance'. " +
                    $"Found {dustMaterial.passCount} pass(es); DustColor={dustColorPass}, " +
                    $"StarTransmittance={dustTransmittancePass}.");
                dustPassWarningLogged = true;
            }

            // Apply foreground-dust transmittance before blur. The subsequent
            // downsample and Gaussian passes are linear and normalized.
            TextureHandle occludedBloomSource = CreateTexture(
                renderGraph,
                cameraColor,
                GraphicsFormat.R16G16B16A16_SFloat,
                "Star Bloom Source After Dust",
                false,
                Color.clear,
                MSAASamples.None);

            AddStarBloomBlitPass(
                renderGraph,
                starBloomSource,
                occludedBloomSource,
                starBloomMaterial,
                0,
                "Apply Star Dust Transmittance",
                -1,
                true);

            TextureHandle currentBloom = occludedBloomSource;
            int[] glowGlobalIds = { StarGlow0ID, StarGlow1ID, StarGlow2ID };

            for (int level = 0; level < 3; level++)
            {
                int divisor = 1 << (level + 1);
                int levelWidth = Mathf.Max(1, width / divisor);
                int levelHeight = Mathf.Max(1, height / divisor);

                TextureHandle downsampled = CreateScaledTexture(
                    renderGraph, cameraColor, levelWidth, levelHeight,
                    $"Star Bloom Downsample {level}");
                TextureHandle horizontal = CreateScaledTexture(
                    renderGraph, cameraColor, levelWidth, levelHeight,
                    $"Star Bloom Horizontal {level}");
                TextureHandle vertical = CreateScaledTexture(
                    renderGraph, cameraColor, levelWidth, levelHeight,
                    $"Star Bloom Vertical {level}");

                AddStarBloomBlitPass(
                    renderGraph, currentBloom, downsampled, starBloomMaterial,
                    1, $"Star Bloom Downsample Pass {level}");
                AddStarBloomBlitPass(
                    renderGraph, downsampled, horizontal, starBloomMaterial,
                    2, $"Star Bloom Horizontal Pass {level}");
                AddStarBloomBlitPass(
                    renderGraph, horizontal, vertical, starBloomMaterial,
                    3, $"Star Bloom Vertical Pass {level}", glowGlobalIds[level]);

                currentBloom = vertical;
            }

            frameState.ready = true;
        }

        private void AddComputePass(
            RenderGraph renderGraph,
            BufferHandle luminance,
            BufferHandle bloomLuminance,
            BufferHandle depthColor,
            List<BufferHandle> sourceBuffers,
            List<int> sourceCounts,
            List<float> sourceFades,
            int width,
            int height,
            int eyeCount,
            Matrix4x4 viewProj0,
            Matrix4x4 viewProj1,
            Matrix4x4 view0,
            Matrix4x4 view1,
            Vector4 eyePosition0,
            Vector4 eyePosition1,
            float depthMax,
            BufferHandle clusters,
            int clusterCount,
            float clusterBrightnessScale,
            float clusterGlowScale,
            float clusterHaloRadiusScale,
            float clusterMaxHaloRadiusPixels,
            float projectionScaleY0,
            float projectionScaleY1)
        {
            using (var builder = renderGraph.AddComputePass<ComputePassData>(
                "Star Rasterization", out ComputePassData data))
            {
                data.computeShader = rasterizer.RasterizerCompute;
                data.clearKernel = rasterizer.ClearKernel;
                data.rasterizeKernel = rasterizer.RasterizeKernel;
                data.clusterRasterizeKernel = rasterizer.ClusterRasterizeKernel;
                data.clusters = clusters;
                data.clusterCount = clusterCount;
                data.clusterBrightnessScale = clusterBrightnessScale;
                data.clusterGlowScale = clusterGlowScale;
                data.clusterHaloRadiusScale = clusterHaloRadiusScale;
                data.clusterMaxHaloRadiusPixels = clusterMaxHaloRadiusPixels;
                data.projectionScaleY0 = projectionScaleY0;
                data.projectionScaleY1 = projectionScaleY1;
                data.luminance = luminance;
                data.bloomLuminance = bloomLuminance;
                data.depthColor = depthColor;
                data.starBuffers = sourceBuffers.ToArray();
                data.starCounts = sourceCounts.ToArray();
                data.starFades = sourceFades.ToArray();
                data.width = width;
                data.height = height;
                data.eyeCount = eyeCount;
                data.brightnessMultiplier = rasterizer.BrightnessMultiplier;
                data.starBloomThreshold = rasterizer.StarBloomThreshold;
                data.starBloomSoftKnee = rasterizer.StarBloomSoftKnee;
                data.starBloomIntensity = rasterizer.StarBloomIntensity;
                data.fixedScale = rasterizer.FixedScale;
                data.colorMin = rasterizer.ColorMin;
                data.colorMax = rasterizer.ColorMax;
                data.viewProj0 = viewProj0;
                data.viewProj1 = viewProj1;
                data.view0 = view0;
                data.view1 = view1;
                data.eyePosition0 = eyePosition0;
                data.eyePosition1 = eyePosition1;
                data.depthMax = depthMax;

                builder.UseBuffer(data.luminance, AccessFlags.Write);
                builder.UseBuffer(data.bloomLuminance, AccessFlags.Write);
                builder.UseBuffer(data.depthColor, AccessFlags.Write);

                for (int i = 0; i < data.starBuffers.Length; i++)
                    builder.UseBuffer(data.starBuffers[i], AccessFlags.Read);

                if (data.clusterCount > 0)
                    builder.UseBuffer(data.clusters, AccessFlags.Read);

                builder.AllowPassCulling(false);
                builder.SetRenderFunc(
                    static (ComputePassData passData, ComputeGraphContext context) =>
                        ExecuteComputePass(passData, context));
            }
        }

        private void AddStarBufferPass(
            RenderGraph renderGraph,
            TextureHandle starHDR,
            BufferHandle luminance,
            BufferHandle depthColor,
            int width,
            int height,
            int eyeCount)
        {
            using (var builder = renderGraph.AddRasterRenderPass<StarBufferPassData>(
                "Star Buffers To HDR", out StarBufferPassData data))
            {
                data.material = starCompositeMaterial;
                data.luminanceBuffer = starLuminance;
                data.depthColorBuffer = starDepthColor;
                data.width = width;
                data.height = height;
                data.eyeCount = eyeCount;
                data.storageScaleInverse = rasterizer.StorageScaleInverse;
                data.fixedScale = rasterizer.FixedScale;
                data.colorMin = rasterizer.ColorMin;
                data.colorMax = rasterizer.ColorMax;

                builder.UseBuffer(luminance, AccessFlags.Read);
                builder.UseBuffer(depthColor, AccessFlags.Read);
                builder.SetRenderAttachment(starHDR, 0, AccessFlags.Write);
                builder.SetGlobalTextureAfterPass(starHDR, StarHDRID);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(
                    static (StarBufferPassData passData, RasterGraphContext context) =>
                        ExecuteStarBufferPass(passData, context));
            }
        }

        private void AddStarBloomSourcePass(
            RenderGraph renderGraph,
            TextureHandle bloomSource,
            BufferHandle bloomLuminance,
            BufferHandle depthColor,
            int width,
            int height,
            int eyeCount)
        {
            using (var builder = renderGraph.AddRasterRenderPass<StarBloomSourcePassData>(
                "Star Bloom Buffer To HDR", out StarBloomSourcePassData data))
            {
                data.material = starCompositeMaterial;
                data.bloomLuminanceBuffer = starBloomLuminance;
                data.depthColorBuffer = starDepthColor;
                data.width = width;
                data.height = height;
                data.eyeCount = eyeCount;
                data.storageScaleInverse = rasterizer.StorageScaleInverse;
                data.fixedScale = rasterizer.FixedScale;
                data.colorMin = rasterizer.ColorMin;
                data.colorMax = rasterizer.ColorMax;

                builder.UseBuffer(bloomLuminance, AccessFlags.Read);
                builder.UseBuffer(depthColor, AccessFlags.Read);
                builder.SetRenderAttachment(bloomSource, 0, AccessFlags.Write);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(
                    static (StarBloomSourcePassData passData, RasterGraphContext context) =>
                        ExecuteStarBloomSourcePass(passData, context));
            }
        }

        private void AddStarBloomBlitPass(
            RenderGraph renderGraph,
            TextureHandle source,
            TextureHandle destination,
            Material material,
            int shaderPass,
            string passName,
            int exportGlobalTextureId = -1,
            bool useStarTransmittance = false)
        {
            using (var builder = renderGraph.AddRasterRenderPass<StarBloomBlitPassData>(
                passName, out StarBloomBlitPassData data))
            {
                data.source = source;
                data.material = material;
                data.shaderPass = shaderPass;

                builder.UseTexture(source, AccessFlags.Read);
                if (useStarTransmittance)
                    builder.UseGlobalTexture(StarTransmittanceID, AccessFlags.Read);

                builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                if (exportGlobalTextureId >= 0)
                    builder.SetGlobalTextureAfterPass(destination, exportGlobalTextureId);

                builder.AllowPassCulling(false);
                builder.SetRenderFunc(
                    static (StarBloomBlitPassData passData, RasterGraphContext context) =>
                        ExecuteStarBloomBlitPass(passData, context));
            }
        }

        private void AddDustColorPass(
            RenderGraph renderGraph,
            TextureHandle cameraColor,
            TextureHandle cameraDepth,
            Mesh mesh,
            Material material,
            int count,
            MaterialPropertyBlock properties,
            int shaderPass)
        {
            using (var builder = renderGraph.AddRasterRenderPass<DustPassData>(
                "Dust Sprites", out DustPassData data))
            {
                data.mesh = mesh;
                data.material = material;
                data.count = count;
                data.properties = properties;
                data.shaderPass = shaderPass;

                builder.SetRenderAttachment(cameraColor, 0, AccessFlags.ReadWrite);
                if (cameraDepth.IsValid())
                    builder.SetRenderAttachmentDepth(cameraDepth, AccessFlags.Read);

                builder.AllowPassCulling(false);
                builder.SetRenderFunc(
                    static (DustPassData passData, RasterGraphContext context) =>
                        ExecuteDustPass(passData, context));
            }
        }

        private void AddDustTransmittancePass(
            RenderGraph renderGraph,
            TextureHandle transmittance,
            BufferHandle starDepthColorHandle,
            Mesh mesh,
            Material material,
            int count,
            MaterialPropertyBlock properties,
            int shaderPass)
        {
            using (var builder = renderGraph.AddRasterRenderPass<DustPassData>(
                "Dust Star Transmittance", out DustPassData data))
            {
                data.mesh = mesh;
                data.material = material;
                data.count = count;
                data.properties = properties;
                data.shaderPass = shaderPass;

                builder.UseBuffer(starDepthColorHandle, AccessFlags.Read);
                builder.SetRenderAttachment(transmittance, 0, AccessFlags.ReadWrite);
                builder.SetGlobalTextureAfterPass(transmittance, StarTransmittanceID);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(
                    static (DustPassData passData, RasterGraphContext context) =>
                        ExecuteDustPass(passData, context));
            }
        }

        private void AddClearTransmittancePass(RenderGraph renderGraph, TextureHandle transmittance)
        {
            using (var builder = renderGraph.AddRasterRenderPass<ClearPassData>(
                "Clear Star Transmittance", out ClearPassData data))
            {
                builder.SetRenderAttachment(transmittance, 0, AccessFlags.Write);
                builder.SetGlobalTextureAfterPass(transmittance, StarTransmittanceID);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(
                    static (ClearPassData passData, RasterGraphContext context) =>
                        context.cmd.ClearRenderTarget(false, true, Color.white));
            }
        }

        private static void ExecuteComputePass(ComputePassData data, ComputeGraphContext context)
        {
            ComputeShader shader = data.computeShader;

            context.cmd.SetComputeBufferParam(shader, data.clearKernel, StarLuminanceID, data.luminance);
            context.cmd.SetComputeBufferParam(shader, data.clearKernel, StarBloomLuminanceID, data.bloomLuminance);
            context.cmd.SetComputeBufferParam(shader, data.clearKernel, StarDepthColorID, data.depthColor);
            context.cmd.SetComputeIntParam(shader, WidthID, data.width);
            context.cmd.SetComputeIntParam(shader, HeightID, data.height);
            context.cmd.SetComputeIntParam(shader, EyeCountID, data.eyeCount);

            context.cmd.DispatchCompute(
                shader,
                data.clearKernel,
                Mathf.CeilToInt(data.width / 8f),
                Mathf.CeilToInt(data.height / 8f),
                data.eyeCount);

            context.cmd.SetComputeFloatParam(shader, BrightnessID, data.brightnessMultiplier);
            context.cmd.SetComputeFloatParam(shader, BloomThresholdID, data.starBloomThreshold);
            context.cmd.SetComputeFloatParam(shader, BloomSoftKneeID, data.starBloomSoftKnee);
            context.cmd.SetComputeFloatParam(shader, BloomIntensityID, data.starBloomIntensity);
            context.cmd.SetComputeIntParam(shader, FixedScaleID, data.fixedScale);
            context.cmd.SetComputeFloatParam(shader, ColorMinID, data.colorMin);
            context.cmd.SetComputeFloatParam(shader, ColorMaxID, data.colorMax);
            context.cmd.SetComputeMatrixParam(shader, ViewProj0ID, data.viewProj0);
            context.cmd.SetComputeMatrixParam(shader, ViewProj1ID, data.viewProj1);
            context.cmd.SetComputeMatrixParam(shader, View0ID, data.view0);
            context.cmd.SetComputeMatrixParam(shader, View1ID, data.view1);
            context.cmd.SetComputeVectorParam(shader, EyePosition0ID, data.eyePosition0);
            context.cmd.SetComputeVectorParam(shader, EyePosition1ID, data.eyePosition1);
            context.cmd.SetComputeFloatParam(shader, DepthMaxID, data.depthMax);

            for (int i = 0; i < data.starBuffers.Length; i++)
            {
                context.cmd.SetComputeBufferParam(shader, data.rasterizeKernel, StarsID, data.starBuffers[i]);
                context.cmd.SetComputeBufferParam(shader, data.rasterizeKernel, StarLuminanceID, data.luminance);
                context.cmd.SetComputeBufferParam(shader, data.rasterizeKernel, StarBloomLuminanceID, data.bloomLuminance);
                context.cmd.SetComputeBufferParam(shader, data.rasterizeKernel, StarDepthColorID, data.depthColor);
                context.cmd.SetComputeIntParam(shader, StarCountID, data.starCounts[i]);
                context.cmd.SetComputeFloatParam(shader, "_LOD_Fade", data.starFades[i]);

                context.cmd.DispatchCompute(
                    shader,
                    data.rasterizeKernel,
                    Mathf.CeilToInt(data.starCounts[i] / 64f),
                    1,
                    1);
            }
            if (data.clusterCount > 0)
            {
                int kernel = data.clusterRasterizeKernel;
                context.cmd.SetComputeBufferParam(shader, kernel, ClustersID, data.clusters);
                context.cmd.SetComputeBufferParam(shader, kernel, StarLuminanceID, data.luminance);
                context.cmd.SetComputeBufferParam(shader, kernel, StarBloomLuminanceID, data.bloomLuminance);
                context.cmd.SetComputeBufferParam(shader, kernel, StarDepthColorID, data.depthColor);
                context.cmd.SetComputeIntParam(shader, ClusterCountID, data.clusterCount);
                context.cmd.SetComputeFloatParam(shader, ClusterBrightnessScaleID, data.clusterBrightnessScale);
                context.cmd.SetComputeFloatParam(shader, ClusterGlowScaleID, data.clusterGlowScale);
                context.cmd.SetComputeFloatParam(shader, ClusterHaloRadiusScaleID, data.clusterHaloRadiusScale);
                context.cmd.SetComputeFloatParam(shader, ClusterMaxHaloRadiusPixelsID, data.clusterMaxHaloRadiusPixels);
                context.cmd.SetComputeFloatParam(shader, ProjectionScaleY0ID, data.projectionScaleY0);
                context.cmd.SetComputeFloatParam(shader, ProjectionScaleY1ID, data.projectionScaleY1);

                context.cmd.DispatchCompute(
                    shader,
                    kernel,
                    Mathf.CeilToInt(data.clusterCount / 64f),
                    1,
                    1);
            }
        }

        private static void ExecuteStarBufferPass(StarBufferPassData data, RasterGraphContext context)
        {
            data.material.SetBuffer(StarLuminanceID, data.luminanceBuffer);
            data.material.SetBuffer(StarDepthColorID, data.depthColorBuffer);
            data.material.SetFloat(StorageScaleInvID, data.storageScaleInverse);
            data.material.SetFloat(FixedScaleID, data.fixedScale);
            data.material.SetInt(WidthID, data.width);
            data.material.SetInt(HeightID, data.height);
            data.material.SetFloat(ColorMinID, data.colorMin);
            data.material.SetFloat(ColorMaxID, data.colorMax);
            CoreUtils.DrawFullScreen(context.cmd, data.material);
        }

        private static void ExecuteStarBloomSourcePass(
            StarBloomSourcePassData data,
            RasterGraphContext context)
        {
            data.material.SetBuffer(StarBloomLuminanceID, data.bloomLuminanceBuffer);
            data.material.SetBuffer(StarDepthColorID, data.depthColorBuffer);
            data.material.SetFloat(StorageScaleInvID, data.storageScaleInverse);
            data.material.SetFloat(FixedScaleID, data.fixedScale);
            data.material.SetInt(WidthID, data.width);
            data.material.SetInt(HeightID, data.height);
            data.material.SetFloat(ColorMinID, data.colorMin);
            data.material.SetFloat(ColorMaxID, data.colorMax);
            CoreUtils.DrawFullScreen(context.cmd, data.material, null, 1);
        }

        private static void ExecuteStarBloomBlitPass(
            StarBloomBlitPassData data,
            RasterGraphContext context)
        {
            Blitter.BlitTexture(
                context.cmd,
                data.source,
                new Vector4(1f, 1f, 0f, 0f),
                data.material,
                data.shaderPass);
        }

        private static void ExecuteDustPass(DustPassData data, RasterGraphContext context)
        {
            context.cmd.DrawMeshInstancedProcedural(
                data.mesh,
                0,
                data.material,
                data.shaderPass,
                data.count,
                data.properties);
        }

        private static void GetCameraMatrices(
            UniversalCameraData cameraData,
            Camera camera,
            out Matrix4x4 viewProjLeft,
            out Matrix4x4 viewProjRight,
            out Matrix4x4 viewLeft,
            out Matrix4x4 viewRight,
            out Vector4 eyePositionLeft,
            out Vector4 eyePositionRight,
            out float projectionScaleY0,
            out float projectionScaleY1)
        {
            if (cameraData.xr.enabled && cameraData.xr.viewCount >= 2)
            {
                viewLeft = cameraData.xr.GetViewMatrix(0);
                Matrix4x4 projectionLeft = GL.GetGPUProjectionMatrix(cameraData.xr.GetProjMatrix(0), true);
                viewRight = cameraData.xr.GetViewMatrix(1);
                Matrix4x4 projectionRight = GL.GetGPUProjectionMatrix(cameraData.xr.GetProjMatrix(1), true);
                projectionScaleY0 = Mathf.Abs(projectionLeft.m11);
                projectionScaleY1 = Mathf.Abs(projectionRight.m11);

                viewProjLeft = projectionLeft * viewLeft;
                viewProjRight = projectionRight * viewRight;

                Vector3 leftPosition = viewLeft.inverse.GetColumn(3);
                Vector3 rightPosition = viewRight.inverse.GetColumn(3);
                eyePositionLeft = new Vector4(leftPosition.x, leftPosition.y, leftPosition.z, 1f);
                eyePositionRight = new Vector4(rightPosition.x, rightPosition.y, rightPosition.z, 1f);
            }
            else
            {
                viewLeft = camera.worldToCameraMatrix;
                Matrix4x4 projection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true);
                projectionScaleY0 = Mathf.Abs(projection.m11);
                projectionScaleY1 = projectionScaleY0;
                viewProjLeft = projection * viewLeft;

                viewRight = viewLeft;
                viewProjRight = viewProjLeft;

                Vector3 position = camera.transform.position;
                eyePositionLeft = new Vector4(position.x, position.y, position.z, 1f);
                eyePositionRight = eyePositionLeft;
            }
        }

        private static TextureHandle CreateTexture(
            RenderGraph renderGraph,
            TextureHandle reference,
            GraphicsFormat format,
            string name,
            bool clearBuffer,
            Color clearColor,
            MSAASamples samples)
        {
            TextureDesc descriptor = reference.GetDescriptor(renderGraph);
            descriptor.colorFormat = format;
            descriptor.depthBufferBits = DepthBits.None;
            descriptor.msaaSamples = samples;
            descriptor.bindTextureMS = false;
            descriptor.clearBuffer = clearBuffer;
            descriptor.clearColor = clearColor;
            descriptor.name = name;
            return renderGraph.CreateTexture(descriptor);
        }

        private static TextureHandle CreateScaledTexture(
            RenderGraph renderGraph,
            TextureHandle reference,
            int width,
            int height,
            string name)
        {
            TextureDesc descriptor = reference.GetDescriptor(renderGraph);
            descriptor.width = width;
            descriptor.height = height;
            descriptor.colorFormat = GraphicsFormat.R16G16B16A16_SFloat;
            descriptor.depthBufferBits = DepthBits.None;
            descriptor.msaaSamples = MSAASamples.None;
            descriptor.bindTextureMS = false;
            descriptor.clearBuffer = false;
            descriptor.name = name;
            return renderGraph.CreateTexture(descriptor);
        }

        private static MSAASamples GetColorAttachmentSamples(
            TextureHandle texture,
            RenderGraph renderGraph)
        {
            return texture.GetDescriptor(renderGraph).msaaSamples;
        }

        private bool EnsureBuffers(int width, int height, int eyeCount)
        {
            if (width <= 0 || height <= 0 || eyeCount <= 0)
                return false;

            if (starLuminance != null && starBloomLuminance != null && starDepthColor != null &&
                bufferWidth == width && bufferHeight == height && bufferEyeCount == eyeCount)
                return true;

            ReleaseBuffers();
            long pixelCountLong = (long)width * height * eyeCount;
            if (pixelCountLong <= 0 || pixelCountLong > int.MaxValue)
            {
                Debug.LogError($"StarRenderPass: Invalid pixel count: {pixelCountLong}");
                return false;
            }

            int pixelCount = (int)pixelCountLong;
            try
            {
                starLuminance = new GraphicsBuffer(GraphicsBuffer.Target.Structured, pixelCount, sizeof(uint));
                starBloomLuminance = new GraphicsBuffer(GraphicsBuffer.Target.Structured, pixelCount, sizeof(uint));
                starDepthColor = new GraphicsBuffer(GraphicsBuffer.Target.Structured, pixelCount, sizeof(uint));
            }
            catch (Exception exception)
            {
                Debug.LogError($"StarRenderPass: Failed to allocate GPU buffers.\n{exception}");
                ReleaseBuffers();
                return false;
            }

            bufferWidth = width;
            bufferHeight = height;
            bufferEyeCount = eyeCount;
            return true;
        }

        private void ReleaseBuffers()
        {
            starLuminance?.Release();
            starBloomLuminance?.Release();
            starDepthColor?.Release();

            starLuminance = null;
            starBloomLuminance = null;
            starDepthColor = null;

            bufferWidth = 0;
            bufferHeight = 0;
            bufferEyeCount = 0;
        }

        public void Dispose()
        {
            ReleaseBuffers();

            if (starCompositeMaterial != null)
            {
                CoreUtils.Destroy(starCompositeMaterial);
                starCompositeMaterial = null;
            }

            if (starBloomMaterial != null)
            {
                CoreUtils.Destroy(starBloomMaterial);
                starBloomMaterial = null;
            }
        }

        private sealed class ComputePassData
        {
            public ComputeShader computeShader;
            public int clearKernel;
            public int rasterizeKernel;
            public int clusterRasterizeKernel;
            public BufferHandle clusters;
            public int clusterCount;
            public float clusterBrightnessScale;
            public float clusterGlowScale;
            public float clusterHaloRadiusScale;
            public float clusterMaxHaloRadiusPixels;
            public float projectionScaleY0;
            public float projectionScaleY1;
            public BufferHandle luminance;
            public BufferHandle bloomLuminance;
            public BufferHandle depthColor;
            public BufferHandle[] starBuffers;
            public int[] starCounts;
            public float[] starFades;
            public int width;
            public int height;
            public int eyeCount;
            public float brightnessMultiplier;
            public float starBloomThreshold;
            public float starBloomSoftKnee;
            public float starBloomIntensity;
            public int fixedScale;
            public float colorMin;
            public float colorMax;
            public Matrix4x4 viewProj0;
            public Matrix4x4 viewProj1;
            public Matrix4x4 view0;
            public Matrix4x4 view1;
            public Vector4 eyePosition0;
            public Vector4 eyePosition1;
            public float depthMax;
        }

        private sealed class StarBufferPassData
        {
            public Material material;
            public GraphicsBuffer luminanceBuffer;
            public GraphicsBuffer depthColorBuffer;
            public int width;
            public int height;
            public int eyeCount;
            public float storageScaleInverse;
            public int fixedScale;
            public float colorMin;
            public float colorMax;
        }

        private sealed class DustPassData
        {
            public Mesh mesh;
            public Material material;
            public int count;
            public MaterialPropertyBlock properties;
            public int shaderPass;
        }

        private sealed class StarBloomSourcePassData
        {
            public Material material;
            public GraphicsBuffer bloomLuminanceBuffer;
            public GraphicsBuffer depthColorBuffer;
            public int width;
            public int height;
            public int eyeCount;
            public float storageScaleInverse;
            public int fixedScale;
            public float colorMin;
            public float colorMax;
        }

        private sealed class StarBloomBlitPassData
        {
            public TextureHandle source;
            public Material material;
            public int shaderPass;
        }

        private sealed class ClearPassData { }
    }
}
