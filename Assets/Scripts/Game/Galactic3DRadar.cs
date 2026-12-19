using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;
using TMPro;

public class Galactic3DRadar : MonoBehaviour
{
    private const float ScanSphereOpacity = 0.5f;

    [Header("References")]
    [SerializeField] private GameManager gameManager;

    private GameManager subscribedGameManager;
    private bool isGamingMode;
    public Transform viewerCamera;
    [SerializeField] private Transform leftController;
    [SerializeField] private LandmarkManager landmarkManager;
    [SerializeField] private WorldScanWave worldScanWave;
    [SerializeField] private GameObject toolCanvas;

    [Header("Radar Placement")]
    [SerializeField]
    private Vector3 pcLocalPosition =
        new Vector3(-0.3f, 0f, 0.5f);

    [SerializeField]
    private Vector3 vrLocalPosition =
        Vector3.zero;

    public float radarRadiusVR = 0.12f;
    public float radarRadiusPC = 0.3f;

    [Header("Grid Density")]
    public int longitudeLineCount = 8;
    public int latitudeLineCount = 8;

    private const int CircleSegments = 96;
    private const int MeridianSegments = 64;

    [Header("Grid Appearance")]
    public float lineWidthRatio = 0.05f;

    public Color gridLineColor = new Color(0.25f, 0.7f, 1f, 1f);

    [Header("Player Marker")]
    public Color playerPointColor = Color.white;

    [Range(0.02f, 0.2f)]
    public float playerMarkerSizeRatio = 0.08f;

    [Header("Update Scan Sphere")]
    public Color scanSphereColor = new Color(0.2f, 1f, 1f, 1f);

    [Header("Detected Target")]
    public Color targetPointColor = Color.yellow;

    [Range(0.02f, 0.2f)]
    public float detectedTargetSizeRatio = 0.08f;

    public float detectedTargetDisplayDuration = 0.5f;

    [Header("Radar Zoom")]
    [Min(0.1f)]
    public float targetZoom = 4f;

    [Header("Target UI")]
    [SerializeField] private TextMeshProUGUI targetNameText;

    [Header("VR Target Label")]
    [SerializeField] private float vrTargetLabelOffset = 0.025f;
    [SerializeField] private float vrTargetLabelFontSize = 0.4f;
    [SerializeField] private Color vrTargetLabelColor = Color.white;

    private TextMeshPro vrTargetNameLabel;
    private bool isVR;

    // Objects
    private GameObject radarAnchor;
    private GameObject playerMarker;
    private GameObject pulseSphere;
    private GameObject targetBlip;

    private MeshRenderer playerMarkerRenderer;
    private MeshRenderer targetBlipRenderer;

    // Materials
    private Material radarMaterial;
    private Material pulseMaterial;

    private int materialColorId;
    private int pulseColorId;

    private MaterialPropertyBlock markerBlock;
    private MaterialPropertyBlock targetBlock;

    private readonly List<GameObject> radarLines =
        new List<GameObject>();

    private const int TubeSides = 8;

    // Radar state
    private float builtRadius;
    private bool pulseActive;
    private float targetBlipTimer;
    private bool pulseStartedForCurrentScan;

    // Persistent target
    private MarkerInfo currentTarget;
    private LandmarkManager subscribedManager;

    public MarkerInfo CurrentTarget => currentTarget;
    public bool IsPulsing => pulseActive;

    // ==================================================
    // LIFECYCLE
    // ==================================================

    private void Awake()
    {
        isVR = XRSettings.isDeviceActive;

        markerBlock = new MaterialPropertyBlock();
        targetBlock = new MaterialPropertyBlock();

        ResolveReferences();
        ConfigureToolCanvas();
    }

    private void OnEnable()
    {
        RefreshVRMode();
        ResolveReferences();

        SetGamingMode(
            gameManager != null && gameManager.IsGamingMode
        );
    }

    private void Start()
    {
        RefreshVRMode();

        SetGamingMode(
            gameManager != null && gameManager.IsGamingMode
        );
    }

    private void OnDisable()
    {
        UnsubscribeFromLandmarkManager();
        UnsubscribeFromGameManager();

        SetGamingMode(false);
    }

    private void OnDestroy()
    {
        if (radarAnchor != null)
            Destroy(radarAnchor);

        if (radarMaterial != null)
            Destroy(radarMaterial);

        if (pulseMaterial != null)
            Destroy(pulseMaterial);
    }

    private void Update()
    {
        if (!isGamingMode)
            return;

        bool worldScanActive =
            worldScanWave != null && worldScanWave.IsScanning;

        if (!worldScanActive)
        {
            pulseStartedForCurrentScan = false;
        }
        else if (!pulseStartedForCurrentScan)
        {
            StartPulse();
        }

        UpdatePulse();
        UpdateTargetBlip();
    }

    private void LateUpdate()
    {
        RefreshVRMode();
        ResolveReferences();

        Transform placementReference = GetRadarPlacementReference();

        if (!isGamingMode || viewerCamera == null || placementReference == null)
            return;

        if (radarAnchor == null)
            BuildRadar();

        if (radarAnchor == null)
            return;

        if (currentTarget == null &&
            landmarkManager != null &&
            landmarkManager.TotalLandmarkCount >
            landmarkManager.UnlockedCount)
        {
            SelectNextTarget();
        }

        radarAnchor.transform.position = placementReference.TransformPoint(GetRadarLocalPosition());

        radarAnchor.transform.rotation = Quaternion.identity;

        float radius = GetRadarRadius();

        if (!Mathf.Approximately(radius, builtRadius))
        {
            BuildGrid(radius);
            UpdatePlayerMarkerScale(radius);
        }

        UpdateVRTargetLabelPosition(radius);
    }

    private void HandleEnteredGamingMode()
    {
        SetGamingMode(true);
    }

    private void HandleExitedGamingMode()
    {
        SetGamingMode(false);
    }

    private void SetGamingMode(bool active)
    {
        isGamingMode = active;
        UpdatePresentationMode();

        if (!active)
        {
            pulseActive = false;
            targetBlipTimer = 0f;

            if (pulseSphere != null)
                pulseSphere.SetActive(false);

            if (targetBlip != null)
                targetBlip.SetActive(false);

            RestorePlayerMarkerColor();

            if (radarAnchor != null)
                radarAnchor.SetActive(false);

            return;
        }

        if (radarAnchor == null)
        {
            if (viewerCamera != null)
                BuildRadar();
        }
        else
        {
            radarAnchor.SetActive(true);

            if (isVR && vrTargetNameLabel == null)
                CreateVRTargetLabel(GetRadarRadius());
        }

        UpdatePresentationMode();
    }

    private void RefreshVRMode()
    {
        bool detectedVR = XRSettings.isDeviceActive;

        if (detectedVR == isVR)
            return;

        isVR = detectedVR;
        UpdatePresentationMode();

        if (isGamingMode && isVR && radarAnchor != null &&
            vrTargetNameLabel == null)
        {
            CreateVRTargetLabel(GetRadarRadius());
        }
    }

    private void UpdatePresentationMode()
    {
        // The drawing/tool canvas is only used on PC.
        if (toolCanvas != null)
            toolCanvas.SetActive(isGamingMode && !isVR);

        // PC uses the referenced Canvas TextMeshProUGUI label.
        if (targetNameText != null)
            targetNameText.gameObject.SetActive(isGamingMode && !isVR);

        // VR uses the 3D TextMeshPro label above the radar globe.
        if (vrTargetNameLabel != null)
            vrTargetNameLabel.gameObject.SetActive(isGamingMode && isVR);
    }

    private void UnsubscribeFromGameManager()
    {
        if (subscribedGameManager != null)
        {
            subscribedGameManager.OnEnteredGamingMode -=
                HandleEnteredGamingMode;

            subscribedGameManager.OnExitedGamingMode -=
                HandleExitedGamingMode;
        }

        subscribedGameManager = null;
    }

    // ==================================================
    // REFERENCES AND EVENTS
    // ==================================================

    private Vector3 GetRadarLocalPosition()
    {
        return isVR ? vrLocalPosition : pcLocalPosition;
    }

    private void ResolveReferences()
    {
        if (viewerCamera == null && Camera.main != null)
            viewerCamera = Camera.main.transform;

        if (landmarkManager == null)
            landmarkManager =
                FindAnyObjectByType<LandmarkManager>();

        if (worldScanWave == null)
            worldScanWave =
                FindAnyObjectByType<WorldScanWave>();

        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        if (isActiveAndEnabled &&
            gameManager != subscribedGameManager)
        {
            UnsubscribeFromGameManager();

            if (gameManager != null)
            {
                subscribedGameManager = gameManager;

                subscribedGameManager.OnEnteredGamingMode +=
                    HandleEnteredGamingMode;

                subscribedGameManager.OnExitedGamingMode +=
                    HandleExitedGamingMode;
            }
        }

        if (isActiveAndEnabled &&
            landmarkManager != subscribedManager)
        {
            UnsubscribeFromLandmarkManager();

            if (landmarkManager != null)
            {
                subscribedManager = landmarkManager;

                subscribedManager.OnProgressChanged +=
                    HandleProgressChanged;
            }
        }
    }

    private Transform GetRadarPlacementReference()
    {
        if (isVR && leftController != null)
            return leftController;

        return viewerCamera;
    }

    private void UnsubscribeFromLandmarkManager()
    {
        if (subscribedManager != null)
        {
            subscribedManager.OnProgressChanged -=
                HandleProgressChanged;
        }

        subscribedManager = null;
    }

    private void HandleProgressChanged(int unlocked, int total)
    {
        if (currentTarget != null &&
            landmarkManager != null &&
            landmarkManager.IsLandmarkUnlocked(currentTarget))
        {
            currentTarget = null;

            if (targetBlip != null)
                targetBlip.SetActive(false);

            targetBlipTimer = 0f;

            SelectNextTarget();
        }
        else if (currentTarget == null)
        {
            SelectNextTarget();
        }
    }

    private bool IsPCPlatform()
    {
        return Application.isEditor ||
               Application.platform == RuntimePlatform.WindowsPlayer ||
               Application.platform == RuntimePlatform.OSXPlayer ||
               Application.platform == RuntimePlatform.LinuxPlayer;
    }

    private float GetRadarRadius()
    {
        return IsPCPlatform() ? radarRadiusPC : radarRadiusVR;
    }

    // ==================================================
    // TARGET SELECTION
    // ==================================================

    public MarkerInfo GetCurrentTarget()
    {
        if (currentTarget == null)
            SelectNextTarget();

        return currentTarget;
    }

    public bool IsCurrentTarget(MarkerInfo target)
    {
        return target != null &&
               target == currentTarget &&
               (landmarkManager == null ||
                !landmarkManager.IsLandmarkUnlocked(target));
    }

    private void SelectNextTarget()
    {
        if (landmarkManager == null)
            return;

        currentTarget = landmarkManager.GetRandomLandmark();

        UpdateTargetLabelText();

        //Debug.Log(
        //    currentTarget != null
        //        ? "Radar target selected: " + currentTarget.objectName
        //        : "Radar: All landmarks have been unlocked."
        //);
    }

    private void UpdateTargetLabelText()
    {
        string targetName = currentTarget != null
            ? currentTarget.objectName
            : "";

        if (targetNameText != null)
            targetNameText.text = targetName;

        if (vrTargetNameLabel != null)
            vrTargetNameLabel.text = targetName;
    }

    private void CreateVRTargetLabel(float radius)
    {
        if (vrTargetNameLabel != null || radarAnchor == null)
            return;

        GameObject labelObject = new GameObject("Radar Target Label");
        labelObject.transform.SetParent(radarAnchor.transform, false);

        vrTargetNameLabel = labelObject.AddComponent<TextMeshPro>();
        vrTargetNameLabel.alignment = TextAlignmentOptions.Center;
        vrTargetNameLabel.fontSize = vrTargetLabelFontSize;
        vrTargetNameLabel.color = vrTargetLabelColor;
        vrTargetNameLabel.textWrappingMode = TextWrappingModes.NoWrap;

        if (targetNameText != null && targetNameText.font != null)
            vrTargetNameLabel.font = targetNameText.font;

        vrTargetNameLabel.rectTransform.sizeDelta =
            new Vector2(0.6f, 0.08f);

        UpdateTargetLabelText();
        UpdateVRTargetLabelPosition(radius);
        labelObject.SetActive(isGamingMode && isVR);
    }

    private void UpdateVRTargetLabelPosition(float radius)
    {
        if (vrTargetNameLabel == null || viewerCamera == null)
            return;

        Transform labelTransform = vrTargetNameLabel.transform;

        labelTransform.localPosition = Vector3.up *
            (radius + vrTargetLabelOffset);

        // Face the headset while remaining above the radar globe.
        labelTransform.rotation = viewerCamera.rotation;
    }

    // ==================================================
    // DETECTED TARGET MARKER
    // ==================================================

    private void CreateTargetBlip(float radius)
    {
        targetBlip = GameObject.CreatePrimitive(
            PrimitiveType.Sphere
        );

        targetBlip.name = "Radar Detected Target";

        targetBlip.transform.SetParent(
            radarAnchor.transform,
            false
        );

        Collider collider =
            targetBlip.GetComponent<Collider>();

        if (collider != null)
            Destroy(collider);

        targetBlipRenderer =
            targetBlip.GetComponent<MeshRenderer>();

        targetBlipRenderer.sharedMaterial = radarMaterial;

        targetBlipRenderer.shadowCastingMode =
            ShadowCastingMode.Off;

        targetBlipRenderer.receiveShadows = false;

        targetBlip.transform.localScale =
            Vector3.one * radius * detectedTargetSizeRatio;

        SetTargetBlipColor(targetPointColor);

        targetBlip.SetActive(false);
    }

    private void SetTargetBlipColor(Color color)
    {
        if (targetBlipRenderer == null)
            return;

        targetBlipRenderer.GetPropertyBlock(targetBlock);

        targetBlock.SetColor(materialColorId, color);

        targetBlipRenderer.SetPropertyBlock(targetBlock);
    }

    public bool ShowTargetOnRadar(
        MarkerInfo target,
        float scanRangePc)
    {
        if (!IsCurrentTarget(target) ||
            targetBlip == null ||
            viewerCamera == null)
        {
            return false;
        }

        float radius = GetRadarRadius();
        float safeRange = Mathf.Max(scanRangePc, 0.001f);

        Vector3 relativePosition =
            target.transform.position - viewerCamera.position;

        Vector3 radarPosition =
            relativePosition * (radius / safeRange) * targetZoom;

        float maxBlipRadius =
            radius * Mathf.Clamp01(1f - detectedTargetSizeRatio * 0.5f);

        if (radarPosition.magnitude > maxBlipRadius)
        {
            radarPosition =
                radarPosition.normalized * maxBlipRadius;
        }

        targetBlip.transform.localPosition = radarPosition;

        targetBlip.transform.localScale =
            Vector3.one * (radius * detectedTargetSizeRatio);

        SetTargetBlipColor(targetPointColor);

        targetBlip.SetActive(true);

        targetBlipTimer = detectedTargetDisplayDuration;

        //Debug.Log(
        //    "Radar detected target: " + target.objectName
        //);

        return true;
    }

    private void UpdateTargetBlip()
    {
        if (targetBlipTimer <= 0f)
            return;

        targetBlipTimer -= Time.deltaTime;

        if (targetBlipTimer <= 0f)
        {
            targetBlipTimer = 0f;

            if (targetBlip != null)
                targetBlip.SetActive(false);
        }
    }

    // ==================================================
    // MATERIALS
    // ==================================================

    private void CreateRadarMaterial()
    {
        Shader shader =
            Shader.Find("Universal Render Pipeline/Unlit");

        if (shader == null)
            shader = Shader.Find("Unlit/Color");

        if (shader == null)
        {
            Debug.LogError("Radar: Unlit shader not found.", this);
            return;
        }

        radarMaterial = new Material(shader);
        radarMaterial.name = "Galactic Radar Material";

        radarMaterial.renderQueue = (int)RenderQueue.Overlay;

        materialColorId = radarMaterial.HasProperty("_BaseColor")
            ? Shader.PropertyToID("_BaseColor")
            : Shader.PropertyToID("_Color");

        radarMaterial.SetColor(materialColorId, Color.white);
    }

    private void CreatePulseMaterial()
    {
        Shader shader =
            Shader.Find("Universal Render Pipeline/Unlit");

        if (shader == null)
            return;

        pulseMaterial = new Material(shader);
        pulseMaterial.name = "Radar Pulse Transparent Material";

        pulseColorId = pulseMaterial.HasProperty("_BaseColor")
            ? Shader.PropertyToID("_BaseColor")
            : Shader.PropertyToID("_Color");

        pulseMaterial.SetFloat("_Surface", 1f);
        pulseMaterial.SetFloat("_Blend", 0f);

        pulseMaterial.SetFloat(
            "_SrcBlend", (float)BlendMode.SrcAlpha
        );

        pulseMaterial.SetFloat(
            "_DstBlend", (float)BlendMode.OneMinusSrcAlpha
        );

        pulseMaterial.SetFloat("_ZWrite", 0f);
        pulseMaterial.SetFloat("_AlphaClip", 0f);

        pulseMaterial.SetOverrideTag(
            "RenderType", "Transparent"
        );

        pulseMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        pulseMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        pulseMaterial.DisableKeyword("_ALPHATEST_ON");

        pulseMaterial.renderQueue = (int)RenderQueue.Transparent;

        UpdatePulseMaterialColor();
    }

    private void UpdatePulseMaterialColor()
    {
        if (pulseMaterial == null)
            return;

        Color color = scanSphereColor;
        color.a = ScanSphereOpacity;

        pulseMaterial.SetColor(pulseColorId, color);
    }

    // ==================================================
    // BUILD RADAR
    // ==================================================

    private void BuildRadar()
    {
        Transform placementReference = GetRadarPlacementReference();

        if (radarAnchor != null || viewerCamera == null || placementReference == null)
            return;

        CreateRadarMaterial();
        CreatePulseMaterial();

        if (radarMaterial == null || pulseMaterial == null)
            return;

        radarAnchor = new GameObject("Galactic 3D Radar");

        radarAnchor.transform.position = placementReference.TransformPoint(GetRadarLocalPosition());

        radarAnchor.transform.rotation = Quaternion.identity;

        float radius = GetRadarRadius();

        BuildGrid(radius);
        CreatePlayerMarker(radius);
        CreatePulseSphere();
        CreateTargetBlip(radius);

        if (isVR)
            CreateVRTargetLabel(radius);
    }

    [ContextMenu("Rebuild Radar")]
    public void RebuildRadar()
    {
        if (radarAnchor == null)
        {
            BuildRadar();
            return;
        }

        float radius = GetRadarRadius();

        BuildGrid(radius);
        UpdatePlayerMarkerScale(radius);
    }

    // ==================================================
    // PLAYER MARKER
    // ==================================================

    private void CreatePlayerMarker(float radius)
    {
        playerMarker = GameObject.CreatePrimitive(
            PrimitiveType.Sphere
        );

        playerMarker.name = "Radar Player Marker";

        playerMarker.transform.SetParent(
            radarAnchor.transform,
            false
        );

        Collider collider =
            playerMarker.GetComponent<Collider>();

        if (collider != null)
            Destroy(collider);

        playerMarkerRenderer =
            playerMarker.GetComponent<MeshRenderer>();

        playerMarkerRenderer.sharedMaterial = radarMaterial;

        playerMarkerRenderer.shadowCastingMode =
            ShadowCastingMode.Off;

        playerMarkerRenderer.receiveShadows = false;

        UpdatePlayerMarkerScale(radius);
        RestorePlayerMarkerColor();
    }

    private void UpdatePlayerMarkerScale(float radius)
    {
        if (playerMarker == null)
            return;

        playerMarker.transform.localScale =
            Vector3.one * (radius * playerMarkerSizeRatio);
    }

    private void SetPlayerMarkerColor(Color color)
    {
        if (playerMarkerRenderer == null)
            return;

        playerMarkerRenderer.GetPropertyBlock(markerBlock);

        markerBlock.SetColor(materialColorId, color);

        playerMarkerRenderer.SetPropertyBlock(markerBlock);
    }

    private Color GetScanningPlayerColor()
    {
        // Simulate the 50% opacity of the scan sphere
        // blending over the player's normal color.
        Color blendedColor = Color.Lerp(
            playerPointColor,
            scanSphereColor,
            ScanSphereOpacity
        );

        blendedColor.a = playerPointColor.a;

        return blendedColor;
    }

    private void RestorePlayerMarkerColor()
    {
        SetPlayerMarkerColor(playerPointColor);
    }

    // ==================================================
    // RADAR PULSE SPHERE
    // ==================================================

    private void CreatePulseSphere()
    {
        pulseSphere = GameObject.CreatePrimitive(
            PrimitiveType.Sphere
        );

        pulseSphere.name = "Radar Expanding Pulse";

        pulseSphere.transform.SetParent(
            radarAnchor.transform,
            false
        );

        pulseSphere.transform.localPosition = Vector3.zero;
        pulseSphere.transform.localScale = Vector3.zero;

        Collider collider =
            pulseSphere.GetComponent<Collider>();

        if (collider != null)
            Destroy(collider);

        MeshRenderer renderer =
            pulseSphere.GetComponent<MeshRenderer>();

        renderer.sharedMaterial = pulseMaterial;

        renderer.shadowCastingMode =
            ShadowCastingMode.Off;

        renderer.receiveShadows = false;

        pulseSphere.SetActive(false);
    }

    public void StartPulse()
    {
        if (!isGamingMode ||
            pulseActive ||
            pulseSphere == null ||
            radarAnchor == null)
            return;

        pulseActive = true;
        pulseStartedForCurrentScan = true;

        pulseSphere.transform.localScale = Vector3.zero;
        pulseSphere.SetActive(true);

        SetPlayerMarkerColor(GetScanningPlayerColor());

        UpdatePulseMaterialColor();
    }

    private void UpdatePulse()
    {
        if (!pulseActive || pulseSphere == null)
            return;

        if (worldScanWave == null || !worldScanWave.IsScanning)
        {
            StopPulse();
            return;
        }

        float radarRadius = GetRadarRadius();

        float scanRange = Mathf.Max(
            worldScanWave.MaxRange, 0.001f
        );

        float currentRadius =
            worldScanWave.CurrentRadius *
            (radarRadius / scanRange) *
            targetZoom;

        if (currentRadius >= radarRadius)
        {
            StopPulse();
            return;
        }

        // Unity's sphere has a default radius of 0.5.
        pulseSphere.transform.localScale =
            Vector3.one * (currentRadius * 2f);
    }

    private void StopPulse()
    {
        pulseActive = false;

        if (pulseSphere != null)
            pulseSphere.SetActive(false);

        RestorePlayerMarkerColor();
    }

    // ==================================================
    // GRID
    // ==================================================

    private void BuildGrid(float radius)
    {
        ClearRadarLines();

        builtRadius = radius;

        float width = radius * lineWidthRatio;

        // Longitude (l) lines.
        int longitudeCount = Mathf.Max(1, longitudeLineCount);

        for (int i = 0; i < longitudeCount; i++)
        {
            float longitude = 360f * i / longitudeCount;

            float radians = longitude * Mathf.Deg2Rad;

            // Normal to this longitude's meridian plane.
            Vector3 planeNormal = new Vector3(
                -Mathf.Sin(radians),
                0f,
                Mathf.Cos(radians)
            );

            CreateLongitudeLine(
                longitude,
                radius,
                width,
                gridLineColor,
                planeNormal
            );
        }

        // Latitude (b) lines, evenly distributed between the poles.
        int latitudeCount = Mathf.Max(0, latitudeLineCount);

        for (int i = 0; i < latitudeCount; i++)
        {
            float latitude =
                -90f + 180f * (i + 1) / (latitudeCount + 1);

            CreateLatitudeLine(
                latitude,
                radius,
                width,
                gridLineColor
            );
        }
    }

    private void ClearRadarLines()
    {
        foreach (GameObject line in radarLines)
        {
            if (line == null)
                continue;

            MeshFilter filter = line.GetComponent<MeshFilter>();

            if (filter != null && filter.sharedMesh != null)
                Destroy(filter.sharedMesh);

            Destroy(line);
        }

        radarLines.Clear();
    }

    private Vector3 GalacticDirection(
        float longitudeDegrees,
        float latitudeDegrees)
    {
        float longitude =
            longitudeDegrees * Mathf.Deg2Rad;

        float latitude =
            latitudeDegrees * Mathf.Deg2Rad;

        float cosLatitude = Mathf.Cos(latitude);

        return new Vector3(
            cosLatitude * Mathf.Cos(longitude),
            Mathf.Sin(latitude),
            cosLatitude * Mathf.Sin(longitude)
        );
    }

    private void CreateLongitudeLine(
        float longitude,
        float radius,
        float width,
        Color color,
        Vector3 planeNormal)
    {
        Vector3[] points = new Vector3[MeridianSegments + 1];

        for (int i = 0; i <= MeridianSegments; i++)
        {
            float latitude = Mathf.Lerp(
                -90f,
                90f,
                (float)i / MeridianSegments
            );

            points[i] =
                GalacticDirection(longitude, latitude) * radius;
        }

        CreateLine(
            "Longitude l=" + longitude,
            points,
            false,
            width,
            color,
            planeNormal
        );
    }

    private void CreateLatitudeLine(
        float latitude,
        float radius,
        float width,
        Color color)
    {
        Vector3[] points = new Vector3[CircleSegments];

        for (int i = 0; i < CircleSegments; i++)
        {
            float longitude = 360f * i / CircleSegments;

            points[i] =
                GalacticDirection(longitude, latitude) * radius;
        }

        CreateLine(
            "Latitude b=" + latitude,
            points,
            true,
            width,
            color,
            Vector3.up
        );
    }

    private void CreateLine(
        string lineName,
        Vector3[] points,
        bool loop,
        float width,
        Color color,
        Vector3 referenceNormal)
    {
        GameObject lineObject = new GameObject(lineName);

        lineObject.transform.SetParent(
            radarAnchor.transform,
            false
        );

        Mesh mesh = CreateTubeMesh(
            points,
            loop,
            referenceNormal,
            width * 0.5f
        );

        mesh.name = lineName + " Mesh";

        MeshFilter meshFilter =
            lineObject.AddComponent<MeshFilter>();

        meshFilter.sharedMesh = mesh;

        MeshRenderer meshRenderer =
            lineObject.AddComponent<MeshRenderer>();

        meshRenderer.sharedMaterial = radarMaterial;

        meshRenderer.shadowCastingMode =
            ShadowCastingMode.Off;

        meshRenderer.receiveShadows = false;

        radarLines.Add(lineObject);
    }

    private Mesh CreateTubeMesh(
        Vector3[] points,
        bool loop,
        Vector3 referenceNormal,
        float tubeRadius)
    {
        int pointCount = points.Length;

        int segmentCount = loop
            ? pointCount
            : pointCount - 1;

        Vector3[] vertices =
            new Vector3[pointCount * TubeSides];

        int[] triangles =
            new int[segmentCount * TubeSides * 6];

        referenceNormal.Normalize();

        // Generate tube vertices.
        for (int i = 0; i < pointCount; i++)
        {
            Vector3 tangent;

            if (loop)
            {
                Vector3 previous =
                    points[(i - 1 + pointCount) % pointCount];

                Vector3 next =
                    points[(i + 1) % pointCount];

                tangent = next - previous;
            }
            else if (i == 0)
            {
                tangent = points[1] - points[0];
            }
            else if (i == pointCount - 1)
            {
                tangent = points[i] - points[i - 1];
            }
            else
            {
                tangent = points[i + 1] - points[i - 1];
            }

            tangent.Normalize();

            // Construct a cross-section perpendicular to the curve.
            Vector3 normal = Vector3.ProjectOnPlane(
                referenceNormal,
                tangent
            ).normalized;

            if (normal.sqrMagnitude < 0.001f)
            {
                normal = Vector3.ProjectOnPlane(
                    Vector3.up,
                    tangent
                ).normalized;
            }

            if (normal.sqrMagnitude < 0.001f)
            {
                normal = Vector3.ProjectOnPlane(
                    Vector3.right,
                    tangent
                ).normalized;
            }

            Vector3 binormal =
                Vector3.Cross(tangent, normal).normalized;

            for (int j = 0; j < TubeSides; j++)
            {
                float angle =
                    2f * Mathf.PI * j / TubeSides;

                Vector3 offset =
                    normal * Mathf.Cos(angle) +
                    binormal * Mathf.Sin(angle);

                vertices[i * TubeSides + j] =
                    points[i] + offset * tubeRadius;
            }
        }

        // Connect the tube rings.
        int triangleIndex = 0;

        for (int i = 0; i < segmentCount; i++)
        {
            int nextRing = (i + 1) % pointCount;

            for (int j = 0; j < TubeSides; j++)
            {
                int nextSide = (j + 1) % TubeSides;

                int a = i * TubeSides + j;
                int b = i * TubeSides + nextSide;

                int c = nextRing * TubeSides + j;
                int d = nextRing * TubeSides + nextSide;

                triangles[triangleIndex++] = a;
                triangles[triangleIndex++] = b;
                triangles[triangleIndex++] = c;

                triangles[triangleIndex++] = b;
                triangles[triangleIndex++] = d;
                triangles[triangleIndex++] = c;
            }
        }

        Mesh mesh = new Mesh();

        mesh.vertices = vertices;
        mesh.triangles = triangles;

        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        return mesh;
    }

    private void ConfigureToolCanvas()
    {
        if (toolCanvas == null)
            return;

        Canvas canvas = toolCanvas.GetComponent<Canvas>();

        if (canvas == null)
        {
            Debug.LogWarning("Galactic3DRadar: Tool Canvas has no Canvas component.", this);
            return;
        }

        canvas.overrideSorting = true;
        canvas.sortingOrder = -1;
    }
}