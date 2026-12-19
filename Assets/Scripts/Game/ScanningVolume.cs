using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

public class ScanningVolume : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform playerCamera;
    [SerializeField] private Transform leftController;
    [SerializeField] private GameManager gameManager;
    [SerializeField] private LandmarkManager landmarkManager;

    [Header("Scanning Position")]
    [SerializeField, Min(0f)] private float distanceInFront = 10f;

    [Header("Volume")]
    [SerializeField] private Vector3 volumeSize = Vector3.one;
    [SerializeField, Min(0.01f)] private float globalScale = 1f;
    [SerializeField] private float lineWidth = 0.01f;

    [Header("Materials")]
    [SerializeField] private Material lineMaterial;
    [SerializeField] private Material planeMaterial;

    [Header("Colors")]
    [SerializeField]
    private Color cubeColor =
        new Color(0.12f, 0.55f, 1f, 0.8f);

    [SerializeField]
    private Color scannerColor =
        new Color(0.35f, 0.85f, 1f, 1f);

    [SerializeField]
    private Color gridColor =
        new Color(0.15f, 0.6f, 1f, 0.55f);

    [Header("Animation")]
    [SerializeField] private float scanSpeed = 0.5f;
    [SerializeField] private int gridDivisions = 4;

    private Transform volumeRoot;
    private Transform scanningPlane;

    private bool isScanning;
    private bool isGamingMode;

    private float scanTime;

    private Vector3 ScaledVolumeSize => volumeSize * globalScale;
    private float ScaledLineWidth => lineWidth * globalScale;

    // ========================================================
    // LIFECYCLE
    // ========================================================

    private void Awake()
    {
        ResolveReferences();
    }

    private void OnEnable()
    {
        ResolveReferences();

        if (gameManager != null)
        {
            gameManager.OnEnteredGamingMode += HandleEnteredGamingMode;
            gameManager.OnExitedGamingMode += HandleExitedGamingMode;
        }
    }

    private void Start()
    {
        Transform scanningReference = GetScanningReference();

        if (gameManager == null ||
            landmarkManager == null ||
            scanningReference == null ||
            lineMaterial == null ||
            planeMaterial == null)
        {
            Debug.LogError(
                "ScanningVolume: Missing GameManager, LandmarkManager, " +
                "scanning reference (left controller in VR or player camera on PC), " +
                "or required materials.",
                this
            );

            enabled = false;
            return;
        }

        if (XRSettings.isDeviceActive && leftController == null)
        {
            Debug.LogWarning(
                "ScanningVolume: No Left Controller assigned. " +
                "Falling back to the player camera for scanning.",
                this
            );
        }

        // Create the visual root.
        GameObject root = new GameObject("ScanningVolumeVisual");
        volumeRoot = root.transform;

        CreateCube();
        CreateScanningPlane();

        volumeRoot.gameObject.SetActive(false);

        // Synchronize with the saved Gaming Mode setting.
        SetGamingMode(gameManager.IsGamingMode);
    }

    private void OnDisable()
    {
        if (gameManager != null)
        {
            gameManager.OnEnteredGamingMode -= HandleEnteredGamingMode;
            gameManager.OnExitedGamingMode -= HandleExitedGamingMode;
        }

        SetGamingMode(false);
    }

    private void ResolveReferences()
    {
        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        if (landmarkManager == null)
            landmarkManager = FindAnyObjectByType<LandmarkManager>();

        if (playerCamera == null && Camera.main != null)
            playerCamera = Camera.main.transform;
    }

    /// <summary>
    /// Uses the left controller in VR, and the player camera otherwise.
    /// If the controller is not assigned in VR, falls back to the camera.
    /// </summary>
    private Transform GetScanningReference()
    {
        if (XRSettings.isDeviceActive && leftController != null)
            return leftController;

        return playerCamera;
    }

    // ========================================================
    // GAMING MODE
    // ========================================================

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

        if (!active)
            StopScanning();
    }

    // ========================================================
    // UPDATE
    // ========================================================

    private void Update()
    {
        if (!isGamingMode || !isScanning)
            return;

        if (volumeRoot == null ||
            !volumeRoot.gameObject.activeSelf)
            return;

        scanTime += Time.deltaTime;

        UpdateScanningPlanePosition();
    }

    // ========================================================
    // SCANNING CONTROL
    // ========================================================

    public void StartScanning()
    {
        Transform scanningReference = GetScanningReference();

        if (!isGamingMode ||
            isScanning ||
            volumeRoot == null ||
            scanningReference == null)
            return;

        isScanning = true;
        scanTime = 0f;

        volumeRoot.gameObject.SetActive(true);

        // Snapshot the current controller position/direction in VR,
        // or the current camera position/direction on PC.
        UpdateVolumePosition(scanningReference);

        // Reset the scanning plane to the left wall.
        float width = ScaledVolumeSize.x;

        scanningPlane.localPosition =
            new Vector3(-width * 0.5f, 0f, 0f);
    }

    public void StopScanning()
    {
        isScanning = false;

        if (volumeRoot != null)
            volumeRoot.gameObject.SetActive(false);
    }

    private void UpdateVolumePosition(Transform scanningReference)
    {
        volumeRoot.SetPositionAndRotation(
            scanningReference.position +
            scanningReference.forward * distanceInFront,
            scanningReference.rotation
        );
    }

    private void UpdateScanningPlanePosition()
    {
        float width = ScaledVolumeSize.x;

        float distance = scanTime * scanSpeed * globalScale;

        // Check whether the scanning plane reached the right wall.
        if (distance >= width)
        {
            CompleteScanning();
            return;
        }

        float x = distance - width * 0.5f;

        scanningPlane.localPosition =
            new Vector3(x, 0f, 0f);
    }

    private void CompleteScanning()
    {
        isScanning = false;

        // Place the plane exactly at the right wall.
        float width = ScaledVolumeSize.x;

        scanningPlane.localPosition =
            new Vector3(width * 0.5f, 0f, 0f);

        UnlockLandmarksInsideVolume();

        volumeRoot.gameObject.SetActive(false);
    }

    // ========================================================
    // LANDMARK DISCOVERY
    // ========================================================

    private void UnlockLandmarksInsideVolume()
    {
        if (landmarkManager == null)
            return;

        IReadOnlyList<MarkerInfo> landmarks =
            landmarkManager.GeneratedMarkers;

        if (landmarks == null)
            return;

        Vector3 halfSize = ScaledVolumeSize * 0.5f;

        int unlockedCount = 0;
        int alreadyUnlockedCount = 0;

        foreach (MarkerInfo landmark in landmarks)
        {
            if (landmark == null)
                continue;

            Vector3 localPosition =
                volumeRoot.InverseTransformPoint(
                    landmark.transform.position
                );

            bool inside =
                Mathf.Abs(localPosition.x) <= halfSize.x &&
                Mathf.Abs(localPosition.y) <= halfSize.y &&
                Mathf.Abs(localPosition.z) <= halfSize.z;

            if (!inside)
                continue;

            if (landmarkManager.UnlockLandmark(landmark))
                unlockedCount++;
            else
                alreadyUnlockedCount++;
        }

        //Debug.Log(
        //    $"Scanning results: {unlockedCount} new landmarks unlocked, " +
        //    $"{alreadyUnlockedCount} already discovered."
        //);
    }

    // ========================================================
    // CUBE
    // ========================================================

    private void CreateCube()
    {
        Vector3 size = ScaledVolumeSize;

        float x = size.x * 0.5f;
        float y = size.y * 0.5f;
        float z = size.z * 0.5f;

        Vector3[] corners =
        {
            new Vector3(-x, -y, -z),
            new Vector3( x, -y, -z),
            new Vector3( x,  y, -z),
            new Vector3(-x,  y, -z),

            new Vector3(-x, -y,  z),
            new Vector3( x, -y,  z),
            new Vector3( x,  y,  z),
            new Vector3(-x,  y,  z)
        };

        int[,] edges =
        {
            { 0, 1 }, { 1, 2 }, { 2, 3 }, { 3, 0 },
            { 4, 5 }, { 5, 6 }, { 6, 7 }, { 7, 4 },
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }
        };

        for (int i = 0; i < edges.GetLength(0); i++)
        {
            CreateLine(
                volumeRoot,
                "CubeEdge_" + i,
                corners[edges[i, 0]],
                corners[edges[i, 1]],
                cubeColor,
                ScaledLineWidth
            );
        }
    }

    // ========================================================
    // SCANNING PLANE
    // ========================================================

    private void CreateScanningPlane()
    {
        Vector3 size = ScaledVolumeSize;
        float scaledWidth = ScaledLineWidth;
        float offset = 0.001f * globalScale;

        GameObject planeObject = new GameObject("ScanningPlane");
        scanningPlane = planeObject.transform;
        scanningPlane.SetParent(volumeRoot, false);

        scanningPlane.localRotation =
            Quaternion.Euler(0f, 90f, 0f);

        // Transparent square fill.
        GameObject quad =
            GameObject.CreatePrimitive(PrimitiveType.Quad);

        quad.name = "PlaneFill";
        quad.transform.SetParent(scanningPlane, false);

        quad.transform.localScale = new Vector3(
            size.z,
            size.y,
            1f
        );

        Collider quadCollider = quad.GetComponent<Collider>();

        if (quadCollider != null)
            Destroy(quadCollider);

        MeshRenderer renderer = quad.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = planeMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        float x = size.z * 0.5f;
        float y = size.y * 0.5f;

        Vector3[] corners =
        {
            new Vector3(-x, -y, offset),
            new Vector3( x, -y, offset),
            new Vector3( x,  y, offset),
            new Vector3(-x,  y, offset)
        };

        for (int i = 0; i < 4; i++)
        {
            CreateLine(
                scanningPlane,
                "ScannerEdge_" + i,
                corners[i],
                corners[(i + 1) % 4],
                scannerColor,
                scaledWidth * 1.5f
            );
        }

        // Internal grid lines.
        for (int i = 1; i < gridDivisions; i++)
        {
            float t = (float)i / gridDivisions;

            float px = Mathf.Lerp(-x, x, t);
            float py = Mathf.Lerp(-y, y, t);

            CreateLine(
                scanningPlane,
                "GridVertical_" + i,
                new Vector3(px, -y, offset),
                new Vector3(px, y, offset),
                gridColor,
                scaledWidth * 0.5f
            );

            CreateLine(
                scanningPlane,
                "GridHorizontal_" + i,
                new Vector3(-x, py, offset),
                new Vector3(x, py, offset),
                gridColor,
                scaledWidth * 0.5f
            );
        }

        scanningPlane.localPosition =
            new Vector3(-size.x * 0.5f, 0f, 0f);
    }

    // ========================================================
    // LINE CREATION
    // ========================================================

    private void CreateLine(
        Transform parent,
        string objectName,
        Vector3 start,
        Vector3 end,
        Color color,
        float width)
    {
        GameObject obj = new GameObject(objectName);
        obj.transform.SetParent(parent, false);

        LineRenderer line = obj.AddComponent<LineRenderer>();

        line.useWorldSpace = false;
        line.positionCount = 2;

        line.SetPosition(0, start);
        line.SetPosition(1, end);

        line.startWidth = width;
        line.endWidth = width;

        line.startColor = color;
        line.endColor = color;

        line.sharedMaterial = lineMaterial;

        line.alignment = LineAlignment.View;
        line.numCapVertices = 2;
        line.numCornerVertices = 2;

        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
    }
}
