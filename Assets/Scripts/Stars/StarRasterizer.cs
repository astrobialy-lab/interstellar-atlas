using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class StarRasterizer : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private ComputeShader rasterizerCompute;
    [SerializeField] private StarBufferProvider starLoader;

    [Header("Brightness")]
    [SerializeField] private float brightnessMultiplier = 100.0f;
    [SerializeField] private float storageScale = 1.0f / 1024.0f;

    [Header("Stellar colour")]
    [SerializeField] private float colorMin = -0.5f;
    [SerializeField] private float colorMax = 3.5f;

    [Header("Stable star glow")]
    [Tooltip("Linear HDR brightness threshold applied per star before its 2x2 pixel distribution.")]
    [SerializeField, Min(0f)] private float starBloomThreshold = 1.0f;
    [Tooltip("Soft-knee fraction of the threshold. Set to zero for a hard threshold.")]
    [SerializeField, Range(0f, 1f)] private float starBloomSoftKnee = 0.5f;
    [Tooltip("Scales the extracted star glow before blur. This is independent of Unity Bloom.")]
    [SerializeField, Min(0f)] private float starBloomIntensity = 0.15f;

    private const int FixedScaleValue = 65536;

    private int clearKernel;
    private int rasterizeKernel;
    private int clusterRasterizeKernel;

    public ComputeShader RasterizerCompute => rasterizerCompute;
    public StarBufferProvider StarLoader => starLoader;
    public int ClearKernel => clearKernel;
    public int RasterizeKernel => rasterizeKernel;
    public int ClusterRasterizeKernel => clusterRasterizeKernel;
    public float BrightnessMultiplier => brightnessMultiplier;
    public float StorageScale => storageScale;
    public float StorageScaleInverse => 1.0f / Mathf.Max(storageScale, 1e-8f);
    public float ColorMin => colorMin;
    public float ColorMax => colorMax;
    public float StarBloomThreshold => starBloomThreshold;
    public float StarBloomSoftKnee => starBloomSoftKnee;
    public float StarBloomIntensity => starBloomIntensity;
    public int FixedScale => FixedScaleValue;

    private void Awake()
    {
        if (rasterizerCompute == null)
        {
            Debug.LogError("StarRasterizer: No ComputeShader assigned.", this);
            enabled = false;
            return;
        }

        if (!SystemInfo.supportsComputeShaders)
        {
            Debug.LogError("StarRasterizer: Compute shaders are not supported on this platform.", this);
            enabled = false;
            return;
        }

        clearKernel = rasterizerCompute.FindKernel("ClearKernel");
        rasterizeKernel = rasterizerCompute.FindKernel("RasterizeKernel");
        clusterRasterizeKernel = rasterizerCompute.FindKernel("RasterizeClustersKernel");

        if (starLoader == null)
            starLoader = GetComponent<StarBufferProvider>();

        if (starLoader == null)
        {
            Debug.LogError("StarRasterizer: No StarBufferProvider found.", this);
            enabled = false;
        }
    }

    public void GetLoadedStarBuffers(
        List<GraphicsBuffer> buffers,
        List<int> counts,
        List<float> fades)
    {
        if (starLoader == null)
        {
            buffers.Clear();
            counts.Clear();
            fades.Clear();
            return;
        }

        starLoader.GetLoadedStarBuffers(buffers, counts, fades);
    }
}
