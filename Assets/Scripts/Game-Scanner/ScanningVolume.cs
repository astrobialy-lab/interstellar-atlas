
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.InputSystem;

public class ScanningVolume : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform playerCamera;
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
    private float scanTime;

    private Vector3 ScaledVolumeSize => volumeSize * globalScale;
    private float ScaledLineWidth => lineWidth * globalScale;

    private void Start()
    {
        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        if (landmarkManager == null)
            landmarkManager = FindAnyObjectByType<LandmarkManager>();

        if (playerCamera == null && Camera.main != null)
            playerCamera = Camera.main.transform;

        if (gameManager == null ||
            landmarkManager == null ||
            playerCamera == null ||
            lineMaterial == null ||
            planeMaterial == null)
        {
            Debug.LogError(
                "ScanningVolume: Missing GameManager, LandmarkManager, " +
                "player camera, or required materials."
            );

            enabled = false;
            return;
        }

        // Create a separate visual root.
        GameObject root = new GameObject("ScanningVolumeVisual");
        volumeRoot = root.transform;

        CreateCube();
        CreateScanningPlane();

        // Initially hidden.
        volumeRoot.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (!gameManager.IsGamingMode)
        {
            if (volumeRoot.gameObject.activeSelf)
                StopScanning();

            return;
        }

        if (Mouse.current == null)
        {
            if (volumeRoot.gameObject.activeSelf)
                StopScanning();

            return;
        }

        // Start scanning on right mouse button press.
        if (Mouse.current.rightButton.wasPressedThisFrame)
        {
            StartScanning();
            return;
        }

        if (!volumeRoot.gameObject.activeSelf)
            return;

        // Keep the volume visible while the button is held.
        // Releasing before completion cancels the scan.
        if (!Mouse.current.rightButton.isPressed)
        {
            StopScanning();
            return;
        }

        // The scan has already completed.
        if (!isScanning)
            return;

        scanTime += Time.deltaTime;

        UpdateScanningPlanePosition();
    }

    // ========================================================
    // SCANNING CONTROL
    // ========================================================

    private void StartScanning()
    {
        isScanning = true;
        scanTime = 0f;

        volumeRoot.gameObject.SetActive(true);

        // Fix the scanning volume at the current viewing position.
        UpdateVolumePosition();

        // Reset the scanning plane to the left wall.
        float width = ScaledVolumeSize.x;

        scanningPlane.localPosition =
            new Vector3(-width * 0.5f, 0f, 0f);
    }

    private void StopScanning()
    {
        isScanning = false;

        volumeRoot.gameObject.SetActive(false);
    }

    private void UpdateVolumePosition()
    {
        volumeRoot.SetPositionAndRotation(
            playerCamera.position +
            playerCamera.forward * distanceInFront,
            playerCamera.rotation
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
        // Stop the scanning animation.
        isScanning = false;

        // Place the plane exactly at the right wall.
        float width = ScaledVolumeSize.x;

        scanningPlane.localPosition =
            new Vector3(width * 0.5f, 0f, 0f);

        Debug.Log("Scanning completed!");

        UnlockLandmarksInsideVolume();
        volumeRoot.gameObject.SetActive(false);
    }

    // ========================================================
    // LANDMARK DISCOVERY
    // ========================================================

    private void UnlockLandmarksInsideVolume()
    {
        // Include inactive objects because locked landmarks
        // are disabled during Gaming Mode.
        MarkerInfo[] landmarks =
            FindObjectsByType<MarkerInfo>(
                FindObjectsInactive.Include
            );

        Vector3 halfSize = ScaledVolumeSize * 0.5f;

        int unlockedCount = 0;
        int alreadyUnlockedCount = 0;

        foreach (MarkerInfo landmark in landmarks)
        {
            if (landmark == null)
                continue;

            // Convert the landmark position into the scanning
            // volume's local coordinate system.
            Vector3 localPosition =
                volumeRoot.InverseTransformPoint(
                    landmark.transform.position
                );

            // Check whether the landmark is inside the cube.
            bool inside =
                Mathf.Abs(localPosition.x) <= halfSize.x &&
                Mathf.Abs(localPosition.y) <= halfSize.y &&
                Mathf.Abs(localPosition.z) <= halfSize.z;

            if (!inside)
                continue;

            // UnlockLandmark returns true only for newly
            // discovered landmarks.
            if (landmarkManager.UnlockLandmark(landmark))
            {
                unlockedCount++;
            }
            else
            {
                alreadyUnlockedCount++;
            }
        }

        Debug.Log(
            $"Scanning results: {unlockedCount} new landmarks unlocked, " +
            $"{alreadyUnlockedCount} already discovered."
        );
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

        // Rotate the plane so it scans along the X axis.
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

        // Scanning plane outline.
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

        // Initial position: left wall.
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
