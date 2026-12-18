
using UnityEngine;

public class WorldScanWave : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private GameManager gameManager;

    private bool isGamingMode;
    [SerializeField] private Transform scanOrigin;
    [SerializeField] private Transform waveSphere;
    [SerializeField] private Renderer waveRenderer;
    [SerializeField] private Galactic3DRadar radar;

    [Header("Scan Settings")]
    [SerializeField] private float maxRangePc = 100f;
    [SerializeField] private float duration = 3f;

    [Header("Color Transition")]
    [SerializeField] private Color startColor = Color.white;
    [SerializeField] private Color finalColor = Color.black;

    [Header("End Animation")]
    [SerializeField] private float finalSizeHoldDuration = 0.5f;

    private Material runtimeMaterial;
    private int colorPropertyId;

    private float elapsed;

    private Vector3 scanCenter;

    private MarkerInfo scanTarget;
    private bool targetDetected;

    public bool IsScanning { get; private set; }
    public float CurrentRadius { get; private set; }
    public float MaxRange => maxRangePc;

    private void Awake()
    {
        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        if (scanOrigin == null ||
            waveSphere == null ||
            waveRenderer == null)
        {
            Debug.LogError("WorldScanWave: Missing references.", this);
            enabled = false;
            return;
        }

        if (radar == null)
            radar = FindAnyObjectByType<Galactic3DRadar>();

        runtimeMaterial = waveRenderer.material;

        if (runtimeMaterial.HasProperty("_BaseColor"))
            colorPropertyId = Shader.PropertyToID("_BaseColor");
        else if (runtimeMaterial.HasProperty("_Color"))
            colorPropertyId = Shader.PropertyToID("_Color");
        else
        {
            Debug.LogError(
                "WorldScanWave: Material has no supported color property.",
                this
            );

            enabled = false;
            return;
        }

        waveSphere.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (runtimeMaterial != null)
            Destroy(runtimeMaterial);
    }

    private void Update()
    {
        if (!isGamingMode)
            return;

        if (!IsScanning)
            return;

        elapsed += Time.deltaTime;

        float progress = Mathf.Clamp01(
            elapsed / Mathf.Max(duration, 0.01f)
        );

        // Expand the world sphere.
        CurrentRadius = maxRangePc * progress;

        waveSphere.localScale =
            Vector3.one * (CurrentRadius * 2f);

        // White to black throughout the expansion.
        Color currentColor = Color.Lerp(
            startColor,
            finalColor,
            progress
        );

        runtimeMaterial.SetColor(
            colorPropertyId,
            currentColor
        );

        // Check whether the expanding sphere has reached its target.
        CheckTargetDetection();

        if (elapsed >= duration + finalSizeHoldDuration)
        {
            IsScanning = false;
            waveSphere.gameObject.SetActive(false);

            scanTarget = null;
        }
    }

    public void StartScan()
    {
        if (!isGamingMode || scanOrigin == null || IsScanning)
            return;

        // Snapshot the player's position.
        scanCenter = scanOrigin.position;

        transform.position = scanCenter;
        transform.rotation = Quaternion.identity;

        elapsed = 0f;
        CurrentRadius = 0f;

        targetDetected = false;

        // Snapshot the current target.
        // It won't switch to a different landmark halfway through this scan.
        scanTarget = radar != null
            ? radar.GetCurrentTarget()
            : null;

        waveSphere.localPosition = Vector3.zero;
        waveSphere.localScale = Vector3.one * 0.001f;

        runtimeMaterial.SetColor(
            colorPropertyId,
            startColor
        );

        waveSphere.gameObject.SetActive(true);
        IsScanning = true;
    }

    private void CheckTargetDetection()
    {
        if (targetDetected || radar == null)
            return;

        // Handle the case where landmarks finish generating
        // just after the scan starts.
        if (scanTarget == null)
            scanTarget = radar.GetCurrentTarget();

        if (scanTarget == null)
            return;

        // Don't reveal a target that has since been unlocked
        // or replaced by another target.
        if (!radar.IsCurrentTarget(scanTarget))
            return;

        float distanceToTarget = Vector3.Distance(
            scanCenter,
            scanTarget.transform.position
        );

        // The expanding sphere has reached the landmark.
        if (CurrentRadius >= distanceToTarget)
        {
            bool displayed = radar.ShowTargetOnRadar(
                scanTarget,
                maxRangePc
            );

            if (displayed)
            {
                targetDetected = true;

                //Debug.Log(
                //    "WorldScanWave reached target: " +
                //    scanTarget.objectName
                //);
            }
        }
    }

    private void OnEnable()
    {
        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        if (gameManager != null)
        {
            gameManager.OnEnteredGamingMode += HandleEnteredGamingMode;
            gameManager.OnExitedGamingMode += HandleExitedGamingMode;
        }
    }

    private void Start()
    {
        SetGamingMode(gameManager != null && gameManager.IsGamingMode);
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
        {
            IsScanning = false;
            CurrentRadius = 0f;
            elapsed = 0f;

            scanTarget = null;
            targetDetected = false;

            if (waveSphere != null)
                waveSphere.gameObject.SetActive(false);
        }
    }
}
