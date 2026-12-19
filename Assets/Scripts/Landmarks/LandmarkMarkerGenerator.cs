using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using TMPro;
using UnityEngine.XR;

public class LandmarkMarkerGenerator : MonoBehaviour
{
    [Header("Binary Source Data")]
    [Tooltip("Path inside the Data dir.")]
    public string landmarkBinaryDataPath = "Landmarks/landmarks.bin";

    [Header("Marker Root")]
    [Tooltip("All generated landmark markers will be created under this object.")]
    public GameObject markersRoot;

    [Header("Marker Prefabs")]
    public GameObject pointMarkerPrefab;
    public GameObject landmarkMarkerPrefab;

    [Header("Marker Colors")]
    public Color stellarColor = new Color32(255, 181, 46, 255);
    public Color nebulaColor = new Color32(200, 121, 217, 255);
    public Color structureColor = new Color32(69, 214, 176, 255);

    public Color pointColor = Color.white;
    public Color sunColor = Color.yellow;
    public Color galacticCenterColor = Color.white;

    [Header("Marker Settings")]
    [Tooltip("Visible size of each marker.")]
    public float markerScale = 0.1f;

    [Header("Marker Facing")]
    [Tooltip("XR headset camera transform. If empty, Camera.main is used.")]
    public Transform playerCamera;

    [Header("Collider Settings")]
    [Tooltip("Multiplier for the automatically fitted collider. 1 = fit the marker's maximum rendered dimension.")]
    [Min(0.01f)]
    public float colliderSizeMultiplier = 1f;

    [Tooltip("Fallback collider radius in world units when the prefab has no Renderer.")]
    [Min(0.001f)]
    public float fallbackColliderRadius = 0.05f;

    [Header("Nearby Star Separation")]
    [Tooltip("Stars closer than this distance to the origin are nudged outward.")]
    public float nearbyStarThreshold = 0f;

    [Tooltip("Extra distance added to nearby star markers so they do not overlap the Sun.")]
    public float nearbyStarOffset = 0f;

    [Header("Landmark Name Labels")]
    public bool showNameLabels = true;
    public TMP_FontAsset labelFont;

    [Header("Visibility Control")]
    [SerializeField] private VRPlayerController vrPlayerController;
    [SerializeField] private DesktopPlayerController desktopPlayerController;

    private readonly List<MarkerInfo> generatedMarkers = new List<MarkerInfo>();

    public IReadOnlyList<MarkerInfo> GeneratedMarkers => generatedMarkers;

    [Tooltip("Controls the text size.")]
    public float labelFontSize = 36f;

    [Tooltip("World-space scale of the label, independent of marker scale.")]
    public float labelScale = 0.2f;

    [Tooltip("Vertical distance above the marker, in world units.")]
    public float labelVerticalOffset = 0.1f;


    private bool isVR;

    private readonly List<Transform> nameLabels = new List<Transform>();

    private bool markersVisible = true;

    private void Start()
    {
        if (markersRoot == null)
        {
            Debug.LogError(
                "LandmarkMarkerGenerator: No Markers object assigned.");
            return;
        }

        markersVisible = markersRoot.activeSelf;

        isVR = XRSettings.isDeviceActive;
        ApplyPlatformVisibility(markersVisible);

        if (playerCamera == null && Camera.main != null)
            playerCamera = Camera.main.transform;

        LoadBinaryAndGenerateMarkers();
    }

    private void LateUpdate()
    {
        RefreshVRMode();

        if (playerCamera == null)
            return;

        foreach (Transform label in nameLabels)
        {
            if (label == null)
                continue;

            Vector3 direction = playerCamera.position - label.position;

            label.rotation = Quaternion.LookRotation(direction, Vector3.up)
                * Quaternion.Euler(0f, 180f, 0f);
        }
    }

    private void LoadBinaryAndGenerateMarkers()
    {
        generatedMarkers.Clear();

        string binaryPath = Path.Combine(DataPath.Root, landmarkBinaryDataPath);

        if (string.IsNullOrEmpty(binaryPath))
            return;

        byte[] bytes;

        try
        {
            bytes = File.ReadAllBytes(binaryPath);
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"LandmarkMarkerGenerator: Could not read landmark binary:\n" +
                $"{binaryPath}\n{ex.Message}");
            return;
        }

        List<LandmarkBinaryRecord> records;

        try
        {
            records = LandmarkBinaryReader.Read(bytes);
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"LandmarkMarkerGenerator: Invalid landmark binary: {ex.Message}");
            return;
        }

        int created = 0;

        foreach (LandmarkBinaryRecord record in records)
        {
            string typeCode = NormalizeTypeCode(record.Type);

            // The Local Bubble is represented by a separate translucent ellipsoid.
            if (typeCode == "bubble" ||
                record.Name.IndexOf(
                    "Local Bubble",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                continue;
            }

            GameObject markerPrefab = GetMarkerPrefab(typeCode);

            if (markerPrefab == null)
            {
                Debug.LogWarning(
                    $"LandmarkMarkerGenerator: No marker prefab assigned for " +
                    $"type '{record.Type}' (mapped to '{typeCode}') on " +
                    $"landmark '{record.Name}'.");
                continue;
            }

            Vector3 markerPosition =
                AdjustNearbyStarPosition(record.UnityPosition, typeCode);

            GameObject marker = Instantiate(
                markerPrefab,
                markerPosition,
                Quaternion.identity,
                markersRoot.transform);

            marker.transform.localScale = Vector3.one * markerScale * (typeCode == "point" ? 50f : 1f);
            marker.name = $"{GetMarkerNamePrefix(typeCode)}_{record.Name}";

            ConfigureMarkerColor(marker, record.Name, typeCode);

            ConfigureCollider(marker);

            ConfigureLandmarkInfo(
                marker,
                record.Name,
                typeCode,
                record.ShortDescription,
                record.ParagraphDescription);

            MarkerInfo markerInfo = marker.GetComponent<MarkerInfo>();

            if (markerInfo != null)
                generatedMarkers.Add(markerInfo);

            if (showNameLabels)
            {
                CreateNameLabel(marker, record.Name);
            }

            created++;
        }

        //Debug.Log(
        //    $"LandmarkMarkerGenerator: Created {created:N0} landmark markers " +
        //    $"from {records.Count:N0} binary records.");
    }

    private void CreateNameLabel(GameObject marker, string landmarkName)
    {
        GameObject labelObject = new GameObject("NameLabel");

        TextMeshPro label = labelObject.AddComponent<TextMeshPro>();

        label.text = landmarkName;
        label.font = labelFont;
        label.fontSize = labelFontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;

        // Give the text enough room to display longer names.
        label.rectTransform.sizeDelta = new Vector2(100f, 10f);

        // Find the marker's rendered bounds.
        Renderer[] renderers = marker.GetComponentsInChildren<Renderer>(true);

        Bounds bounds = new Bounds(marker.transform.position, Vector3.zero);
        bool hasBounds = false;

        foreach (Renderer renderer in renderers)
        {
            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        // Position the label above the marker.
        labelObject.transform.position =
            bounds.center + Vector3.up * (bounds.extents.y + labelVerticalOffset);

        // Parent it to the marker so it follows the marker.
        labelObject.transform.SetParent(marker.transform, true);

        // Compensate for marker scaling so the text keeps its own size.
        Vector3 parentScale = marker.transform.lossyScale;

        labelObject.transform.localScale = new Vector3(
            labelScale / Mathf.Max(Mathf.Abs(parentScale.x), 0.0001f),
            labelScale / Mathf.Max(Mathf.Abs(parentScale.y), 0.0001f),
            labelScale / Mathf.Max(Mathf.Abs(parentScale.z), 0.0001f)
        );

        nameLabels.Add(labelObject.transform);
    }

    private void ConfigureMarkerColor(
        GameObject marker,
        string objectName,
        string typeCode)
    {
        Color color;

        bool isSun = string.Equals(
            objectName, "Sun", StringComparison.OrdinalIgnoreCase);

        bool isGalacticCenter =
            objectName.IndexOf("Galactic Center",
                StringComparison.OrdinalIgnoreCase) >= 0 ||
            objectName.IndexOf("Galactic Centre",
                StringComparison.OrdinalIgnoreCase) >= 0;

        if (isSun)
            color = sunColor;
        else if (isGalacticCenter)
            color = galacticCenterColor;
        else
        {
            switch (typeCode)
            {
                case "point":
                    color = pointColor;
                    break;

                case "star":
                case "cluster":
                case "association":
                    color = stellarColor;
                    break;

                case "cloud":
                case "nebula":
                    color = nebulaColor;
                    break;

                case "structure":
                    color = structureColor;
                    break;

                default:
                    return;
            }
        }

        // Sprite renderers
        foreach (SpriteRenderer renderer in
            marker.GetComponentsInChildren<SpriteRenderer>(true))
        {
            renderer.color = color;
        }

        // Line renderers
        foreach (LineRenderer renderer in
            marker.GetComponentsInChildren<LineRenderer>(true))
        {
            renderer.startColor = color;
            renderer.endColor = color;
        }

        // Trail renderers
        foreach (TrailRenderer renderer in
            marker.GetComponentsInChildren<TrailRenderer>(true))
        {
            renderer.startColor = color;
            renderer.endColor = color;
        }

        // Particle systems
        foreach (ParticleSystem particleSystem in
            marker.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = particleSystem.main;
            main.startColor = color;
        }

        // Mesh renderers and other material-based renderers.
        // MaterialPropertyBlock changes the appearance without
        // creating material instances or modifying shared materials.
        Renderer[] renderers =
            marker.GetComponentsInChildren<Renderer>(true);

        MaterialPropertyBlock block = new MaterialPropertyBlock();

        int baseColorId = Shader.PropertyToID("_BaseColor");
        int colorId = Shader.PropertyToID("_Color");
        int tintColorId = Shader.PropertyToID("_TintColor");

        foreach (Renderer renderer in renderers)
        {
            Material[] materials = renderer.sharedMaterials;

            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];

                if (material == null)
                    continue;

                renderer.GetPropertyBlock(block, i);

                bool hasColorProperty = false;

                if (material.HasProperty(baseColorId))
                {
                    block.SetColor(baseColorId, color);
                    hasColorProperty = true;
                }

                if (material.HasProperty(colorId))
                {
                    block.SetColor(colorId, color);
                    hasColorProperty = true;
                }

                if (material.HasProperty(tintColorId))
                {
                    block.SetColor(tintColorId, color);
                    hasColorProperty = true;
                }

                if (hasColorProperty)
                    renderer.SetPropertyBlock(block, i);
            }
        }
    }

    private static string NormalizeTypeCode(string type)
    {
        string value = (type ?? string.Empty).Trim().ToLowerInvariant();

        if (value.Contains("bubble") ||
            value.Contains("cavity in the ism"))
            return "bubble";

        if (value.Contains("association"))
            return "association";

        if (value.Contains("cluster"))
            return "cluster";

        // Check extended structures BEFORE star detection.
        if (value.Contains("shell") ||
            value.Contains("wave") ||
            value.Contains("structure"))
            return "structure";

        if (value.Contains("nebula") ||
            value.Contains("h ii") ||
            value.Contains("hii region") ||
            value.Contains("supernova remnant") ||
            value.Contains("snr"))
            return "nebula";

        if (value.Contains("cloud") ||
            value.Contains("interstellar matter") ||
            value.Contains("interstellar"))
            return "cloud";

        // Check stars last because "interstellar" contains "stellar".
        if (value == "star" ||
            value.Contains(" star") ||
            value.EndsWith("star") ||
            value.Contains("main-sequence") ||
            value.Contains("white dwarf") ||
            value.Contains("stellar") ||
            value.Contains("binary"))
            return "star";

        return value;
    }

    public void ToggleMarkers()
    {
        SetMarkersVisible(!markersVisible);
    }

    public void SetMarkersVisible(bool visible)
    {
        markersVisible = visible;

        if (markersRoot != null)
            markersRoot.SetActive(visible);

        ApplyPlatformVisibility(visible);
    }

    private Vector3 AdjustNearbyStarPosition(
        Vector3 originalPosition,
        string typeCode)
    {
        if (typeCode != "star" ||
            originalPosition.magnitude >= nearbyStarThreshold)
        {
            return originalPosition;
        }

        if (originalPosition.sqrMagnitude < 0.0001f)
            return Vector3.right * nearbyStarOffset;

        return originalPosition +
               originalPosition.normalized * nearbyStarOffset;
    }

    private GameObject GetMarkerPrefab(string typeCode)
    {
        switch (typeCode)
        {
            case "point":
                return pointMarkerPrefab;

            case "star":
            case "cluster":
            case "association":
            case "cloud":
            case "nebula":
            case "structure":
                return landmarkMarkerPrefab;

            default:
                return null;
        }
    }

    private string GetMarkerNamePrefix(string typeCode)
    {
        switch (typeCode)
        {
            case "point": return "PointMarker";
            case "cloud": return "CloudMarker";
            case "star": return "StarMarker";
            case "nebula": return "NebulaMarker";
            case "cluster": return "ClusterMarker";
            case "association": return "AssociationMarker";
            default: return "LandmarkMarker";
        }
    }

    private void ConfigureCollider(GameObject marker)
    {
        SphereCollider sphereCollider =
            marker.GetComponent<SphereCollider>();

        // Remove other colliders so old, oversized colliders cannot
        // register selection hits.
        Collider[] existingColliders =
            marker.GetComponentsInChildren<Collider>(true);

        foreach (Collider existing in existingColliders)
        {
            if (existing == sphereCollider)
                continue;

            existing.enabled = false;
            Destroy(existing);
        }

        if (sphereCollider == null)
            sphereCollider = marker.AddComponent<SphereCollider>();

        Renderer[] renderers =
            marker.GetComponentsInChildren<Renderer>(true);

        bool hasBounds = false;
        Bounds combinedBounds = new Bounds();

        foreach (Renderer rendererComponent in renderers)
        {
            if (!hasBounds)
            {
                combinedBounds = rendererComponent.bounds;
                hasBounds = true;
            }
            else
            {
                combinedBounds.Encapsulate(rendererComponent.bounds);
            }
        }

        float worldRadius;

        if (hasBounds)
        {
            float largestDimension = Mathf.Max(
                combinedBounds.size.x,
                combinedBounds.size.y,
                combinedBounds.size.z);

            worldRadius =
                0.5f * largestDimension *
                Mathf.Max(0.01f, colliderSizeMultiplier);
        }
        else
        {
            worldRadius = fallbackColliderRadius;
        }

        // Convert the desired world-space radius to the collider's
        // local radius, accounting for marker and parent transforms.
        Vector3 scale = marker.transform.lossyScale;

        float maxScale = Mathf.Max(
            Mathf.Abs(scale.x),
            Mathf.Abs(scale.y),
            Mathf.Abs(scale.z));

        sphereCollider.radius =
            worldRadius / Mathf.Max(maxScale, 0.000001f);

        sphereCollider.center = Vector3.zero;
        sphereCollider.isTrigger = false;
        sphereCollider.enabled = true;
    }

    private void ConfigureLandmarkInfo(
        GameObject marker,
        string objectName,
        string typeCode,
        string shortDescription,
        string paragraphDescription)
    {
        MarkerInfo info = marker.GetComponent<MarkerInfo>();

        if (info == null)
        {
            Debug.LogWarning(
                $"{marker.name} is missing a LandmarkInfo component.");
            return;
        }

        info.objectName = objectName;
        info.typeCode = typeCode;
        info.shortDescription = shortDescription;
        info.paragraphDescription = paragraphDescription;
    }

    private void ApplyPlatformVisibility(bool visible)
    {
        if (isVR)
        {
            // Hide the PC cursor.
            if (desktopPlayerController == null)
                desktopPlayerController =
                    FindAnyObjectByType<DesktopPlayerController>();

            if (desktopPlayerController != null)
                desktopPlayerController.SetLandmarkCursorVisible(false);

            // Control the VR right-hand ray.
            if (vrPlayerController == null)
                vrPlayerController =
                    FindAnyObjectByType<VRPlayerController>();

            if (vrPlayerController != null)
                vrPlayerController.SetLandmarkRayVisible(visible);
        }
        else
        {
            // Control the PC cursor.
            if (desktopPlayerController == null)
                desktopPlayerController =
                    FindAnyObjectByType<DesktopPlayerController>();

            if (desktopPlayerController != null)
                desktopPlayerController.SetLandmarkCursorVisible(visible);
        }
    }

    private void RefreshVRMode()
    {
        bool detectedVR = XRSettings.isDeviceActive;

        if (detectedVR == isVR)
            return;

        isVR = detectedVR;

        if (isVR && vrPlayerController == null)
            vrPlayerController = FindAnyObjectByType<VRPlayerController>();

        // Restore the native pointer when leaving VR.
        if (!isVR && vrPlayerController != null)
            vrPlayerController.SetLandmarkRayVisible(false);

        ApplyPlatformVisibility(markersVisible);
    }
}