using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// Loads cluster catalogue records, applies ClusterFilter, and uploads the visible
/// clusters to a GPU buffer consumed by StarRenderFeature.
/// No per-cluster GameObjects are created.
/// </summary>
[DisallowMultipleComponent]
public sealed class ClusterStarDataProvider : MonoBehaviour
{
    [Header("Data")]
    [Tooltip("Directory inside the Data directory.")]
    [SerializeField] private string clusterDataDirectory = "Clusters/HuntReffert2024";

    [Header("Filtering")]
    [SerializeField] private ClusterFilter clusterFilter;

    [Header("GPU Appearance")]
    [Tooltip("Scales the cluster's mass-derived luminosity proxy.")]
    [Min(0f)]
    [SerializeField] private float clusterBrightnessScale = 1.0f;

    [Tooltip("Scales the extended cluster halo energy relative to StarRasterizer's glow intensity.")]
    [Min(0f)]
    [SerializeField] private float clusterGlowScale = 1.0f;

    [Header("Age Color")]
    [Tooltip("Minimum log10(cluster age in years). 6 = 1 million years.")]
    [SerializeField] private float minClusterLogAge = 6.0f;

    [Tooltip("Maximum log10(cluster age in years). 10 = 10 billion years.")]
    [SerializeField] private float maxClusterLogAge = 10.0f;

    [Tooltip("Normalized age used when a cluster has no valid age. 0.5 corresponds to white.")]
    [Range(0f, 1f)]
    [SerializeField] private float missingAgeNormalized = 0.5f;

    [Header("Halo Size")]
    [Tooltip("Cluster mass mapped to the smallest halo radius, in solar masses.")]
    [Min(0.001f)]
    [SerializeField] private float minClusterMassSolar = 100f;

    [Tooltip("Cluster mass mapped to the largest halo radius, in solar masses. Mapping is logarithmic.")]
    [Min(0.001f)]
    [SerializeField] private float maxClusterMassSolar = 10000f;

    [Tooltip("Smallest mass-derived halo support radius, in screen pixels.")]
    [Min(1.5f)]
    [SerializeField] private float minClusterHaloRadiusPixels = 2f;

    [Tooltip("Largest mass-derived halo support radius, in screen pixels.")]
    [SerializeField] private float maxClusterHaloRadiusPixels = 16f;

    [Tooltip("Additional multiplier applied to all mass-derived halo radii.")]
    [Min(0.01f)]
    [SerializeField] private float clusterHaloRadiusScale = 1.0f;

    [StructLayout(LayoutKind.Sequential)]
    private struct ClusterGpuData
    {
        // xyz = world position in pc; w = mass-derived halo support radius in pixels.
        public Vector4 positionHaloRadiusPixels;

        // x = total mass in solar masses; y = normalized logarithmic age [0,1].
        public Vector4 parameters;
    }

    private ClusterDatabase database;

    private readonly List<ClusterDatabase.ClusterRecord> clusterRecords =
        new List<ClusterDatabase.ClusterRecord>();

    private readonly List<ClusterGpuData> visibleGpuData =
        new List<ClusterGpuData>();

    private GraphicsBuffer clusterBuffer;

    private int visibleClusterCount;
    private int lastFilterRevision = int.MinValue;

    private bool clustersVisible;
    private bool bufferNeedsRebuild = true;
    private bool loadAttempted;

    /// <summary>GPU data consumed directly by StarRenderFeature.</summary>
    public GraphicsBuffer GpuBuffer => clustersVisible ? clusterBuffer : null;

    /// <summary>Number of visible cluster records in GpuBuffer.</summary>
    public int VisibleCount => clustersVisible ? visibleClusterCount : 0;

    public float ClusterBrightnessScale => clusterBrightnessScale;
    public float ClusterGlowScale => clusterGlowScale;
    public float ClusterHaloRadiusScale => clusterHaloRadiusScale;
    public float MaxClusterHaloRadiusPixels => maxClusterHaloRadiusPixels;

    private void Start()
    {
        LoadClusters();
    }

    private void LoadClusters()
    {
        if (loadAttempted)
            return;

        loadAttempted = true;

        try
        {
            if (clusterFilter != null)
            {
                database = clusterFilter.Database;

                if (database == null)
                {
                    Debug.LogError(
                        "ClusterStarDataProvider: ClusterFilter exists, but its database is not loaded.",
                        this);
                    return;
                }
            }
            else
            {
                database = ClusterDatabase.Load(
                    DataPath.Root,
                    clusterDataDirectory);
            }

            clusterRecords.Clear();

            for (int i = 0; i < database.ClusterCount; i++)
                clusterRecords.Add(database.GetClusterAt(i));

            bufferNeedsRebuild = true;
            lastFilterRevision = int.MinValue;

            if (clustersVisible)
                RebuildGpuBuffer();
        }
        catch (Exception exception)
        {
            ReleaseGpuBuffer();

            Debug.LogError(
                "ClusterStarDataProvider: Failed to load cluster data.\n" + exception,
                this);
        }
    }

    private void Update()
    {
        if (database == null)
            return;

        int currentRevision = clusterFilter != null
            ? clusterFilter.Revision
            : 0;

        if (lastFilterRevision != currentRevision)
            bufferNeedsRebuild = true;

        if (clustersVisible && bufferNeedsRebuild)
            RebuildGpuBuffer();
    }

    private void RebuildGpuBuffer()
    {
        if (database == null || !clustersVisible)
        {
            bufferNeedsRebuild = true;
            return;
        }

        GaiaClusterFilterSettings settings = clusterFilter != null
            ? clusterFilter.CreateSnapshot()
            : default;

        visibleGpuData.Clear();

        for (int i = 0; i < clusterRecords.Count; i++)
        {
            ClusterDatabase.ClusterRecord record = clusterRecords[i];

            if (!PassesClusterFilter(record, settings))
                continue;

            float massSolar = ResolveClusterMass(record);
            float ageNormalized = ResolveClusterAgeNormalized(record.logAge50);

            visibleGpuData.Add(new ClusterGpuData
            {
                positionHaloRadiusPixels =
                    CreatePositionAndHaloRadius(record, massSolar),

                parameters = new Vector4(
                    massSolar,
                    ageNormalized,
                    0f,
                    0f)
            });
        }

        UploadGpuBuffer();

        lastFilterRevision = clusterFilter != null
            ? clusterFilter.Revision
            : 0;

        bufferNeedsRebuild = false;
    }

    private float ResolveClusterAgeNormalized(float logAge)
    {
        // Missing or invalid catalogue ages get the neutral white color.
        if (!IsFinite(logAge))
            return Mathf.Clamp01(missingAgeNormalized);

        float minAge = IsFinite(minClusterLogAge)
            ? minClusterLogAge
            : 6f;

        float maxAge = IsFinite(maxClusterLogAge)
            ? maxClusterLogAge
            : 10f;

        // Avoid an invalid InverseLerp range.
        if (maxAge <= minAge)
            maxAge = minAge + 0.001f;

        // The age is already logarithmic, so normalize directly in log space.
        return Mathf.Clamp01(Mathf.InverseLerp(minAge, maxAge, logAge));
    }

    private bool PassesClusterFilter(
        ClusterDatabase.ClusterRecord cluster,
        GaiaClusterFilterSettings settings)
    {
        if (clusterFilter == null || !settings.HasAnyFilter)
            return true;

        if (settings.useAgeRange &&
            (!IsFinite(cluster.logAge50) ||
             cluster.logAge50 < settings.minLogAge ||
             cluster.logAge50 > settings.maxLogAge))
            return false;

        if (settings.useDistanceRange &&
            (!IsFinite(cluster.dist50) ||
             cluster.dist50 < settings.minDistancePc ||
             cluster.dist50 > settings.maxDistancePc))
            return false;

        if (settings.useTotalMassRange &&
            (!IsFinite(cluster.massTot) ||
             cluster.massTot < settings.minTotalMass ||
             cluster.massTot > settings.maxTotalMass))
            return false;

        if (settings.useTypeCode && cluster.type != settings.typeCode)
            return false;

        bool usesMembershipFilters =
            settings.useMembershipProbability ||
            settings.requireInRj ||
            settings.requireInRt;

        if (usesMembershipFilters &&
            !database.ClusterHasMatchingMembership(cluster.id, settings))
            return false;

        return true;
    }

    private void UploadGpuBuffer()
    {
        int newCount = visibleGpuData.Count;

        if (newCount <= 0)
        {
            ReleaseGpuBuffer();
            return;
        }

        const int stride = sizeof(float) * 8;

        if (clusterBuffer == null || clusterBuffer.count != newCount)
        {
            ReleaseGpuBuffer();

            clusterBuffer = new GraphicsBuffer(
                GraphicsBuffer.Target.Structured,
                newCount,
                stride);
        }

        clusterBuffer.SetData(visibleGpuData);
        visibleClusterCount = newCount;
    }

    private Vector4 CreatePositionAndHaloRadius(
        ClusterDatabase.ClusterRecord record,
        float massSolar)
    {
        float haloRadiusPixels = ResolveHaloRadiusPixels(massSolar);

        return new Vector4(
            record.x,
            record.y,
            record.z,
            haloRadiusPixels);
    }

    private float ResolveHaloRadiusPixels(float massSolar)
    {
        float minMass = Mathf.Max(minClusterMassSolar, 0.001f);
        float maxMass = Mathf.Max(maxClusterMassSolar, minMass * 1.001f);
        float safeMass = Mathf.Clamp(massSolar, minMass, maxMass);

        float t = Mathf.InverseLerp(
            Mathf.Log10(minMass),
            Mathf.Log10(maxMass),
            Mathf.Log10(safeMass));

        float maxRadius = Mathf.Max(maxClusterHaloRadiusPixels, 1.5f);
        float minRadius = Mathf.Clamp(
            minClusterHaloRadiusPixels,
            1.5f,
            maxRadius);

        return Mathf.Lerp(minRadius, maxRadius, t);
    }

    private static float ResolveClusterMass(
        ClusterDatabase.ClusterRecord record)
    {
        if (IsPositive(record.massTot)) return record.massTot;
        if (IsPositive(record.massJ)) return record.massJ;
        if (record.nt > 0) return record.nt;
        if (record.n > 0) return record.n;

        return 1f;
    }

    public void SetClustersVisible(bool visible)
    {
        if (clustersVisible == visible)
        {
            if (visible && bufferNeedsRebuild && database != null)
                RebuildGpuBuffer();

            return;
        }

        clustersVisible = visible;

        if (clustersVisible && database != null)
        {
            bufferNeedsRebuild = true;
            RebuildGpuBuffer();
        }
    }

    public void ToggleClustersVisible()
    {
        SetClustersVisible(!clustersVisible);
    }

    private static bool IsPositive(float value)
    {
        return IsFinite(value) && value > 0f;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private void OnDestroy()
    {
        ReleaseGpuBuffer();
    }

    private void ReleaseGpuBuffer()
    {
        if (clusterBuffer != null)
        {
            clusterBuffer.Release();
            clusterBuffer = null;
        }

        visibleClusterCount = 0;
    }
}