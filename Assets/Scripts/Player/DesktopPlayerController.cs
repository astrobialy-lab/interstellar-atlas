using UnityEngine;
using UnityEngine.InputSystem;

public class DesktopPlayerController : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed = 1.25f;
    public float speedChangeFactor = 2.0f;

    [Header("Mouse Look")]
    public Transform cameraTransform;
    public float mouseSensitivity = 0.1f;
    public float arrowLookSpeed = 30.0f;
    public float maxLookAngle = 89.0f;

    [Header("Camera Roll")]
    public float rollSpeed = 60.0f;

    [Header("Landmarks")]
    public LandmarkMarkerGenerator landmarkMarkerGenerator;
    public MarkerPopup markerPopup;
    public float selectionRayDistance = 500.0f;

    [Header("Orientation")]
    public GameObject orientation;

    [Header("Stars")]
    public StarsLODLoader starsLodLoader;

    [Header("Stars LOD Debug")]
    public StarsLODNodesVisualizer starsLODNodesVisualizer;

    [Header("Dust Rendering")]
    public DustSpriteRenderer dustSpriteRenderer;

    [Header("Menu")]
    [SerializeField] private MenuController menuController;

    [Header("Game Mode")]
    [SerializeField] private GameManager gameManager;
    private bool isGamingMode;
    private bool previousLandmarkVisibility;
    private bool hasSavedLandmarkVisibility;

    [Header("Scanning")]
    [SerializeField] private WorldScanWave worldScanWave;
    [SerializeField] private ScanningVolume scanningVolume;

    [Header("Cursor")]
    [SerializeField] private GameObject cursorCanvas;

    // Camera pitch and roll are stored independently.
    private float cameraPitch = 0f;
    private float cameraRoll = 0f;

    private bool landmarkCursorRequestedVisible = false;

    private void Start()
    {
        if (!Application.isEditor &&
            Application.platform != RuntimePlatform.WindowsPlayer &&
            Application.platform != RuntimePlatform.OSXPlayer &&
            Application.platform != RuntimePlatform.LinuxPlayer &&
            Application.platform != RuntimePlatform.WindowsEditor &&
            Application.platform != RuntimePlatform.OSXEditor &&
            Application.platform != RuntimePlatform.LinuxEditor)
        {
            Destroy(this);
            return;
        }

        if (starsLodLoader == null)
            starsLodLoader = FindAnyObjectByType<StarsLODLoader>();

        if (dustSpriteRenderer == null)
            dustSpriteRenderer = FindAnyObjectByType<DustSpriteRenderer>();

        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;

        if (starsLODNodesVisualizer == null)
        {
            starsLODNodesVisualizer =
                FindAnyObjectByType<StarsLODNodesVisualizer>();
        }

        if (landmarkMarkerGenerator == null)
        {
            landmarkMarkerGenerator =
                FindAnyObjectByType<LandmarkMarkerGenerator>();
        }

        if (menuController == null)
            menuController = FindAnyObjectByType<MenuController>();

        if (worldScanWave == null)
            worldScanWave = FindAnyObjectByType<WorldScanWave>();

        if (scanningVolume == null)
            scanningVolume = FindAnyObjectByType<ScanningVolume>();

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        SetGamingMode(gameManager != null && gameManager.IsGamingMode);
    }

    private void Update()
    {
        if (Keyboard.current == null)
            return;

        if (Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        HandleMovement();
        HandleMouseLook();
        HandleArrowKeyLook();
        HandleRoll();
        HandleControls();
        HandleScanInput();
    }

    private void HandleMovement()
    {
        if (cameraTransform == null)
            return;

        float move = 0f;

        if (Keyboard.current.wKey.isPressed)
            move += 1f;

        if (Keyboard.current.sKey.isPressed)
            move -= 1f;

        float strafe = 0f;

        if (Keyboard.current.aKey.isPressed)
            strafe -= 1f;

        if (Keyboard.current.dKey.isPressed)
            strafe += 1f;

        float vertical = 0f;

        if (Keyboard.current.spaceKey.isPressed)
            vertical += 1f;

        if (Keyboard.current.leftShiftKey.isPressed)
            vertical -= 1f;

        // Movement follows the camera, including camera roll.
        Vector3 movement =
            cameraTransform.forward * move +
            cameraTransform.right * strafe +
            cameraTransform.up * vertical;

        // Prevent diagonal movement from being faster.
        if (movement.sqrMagnitude > 1f)
            movement.Normalize();

        transform.position +=
            movement *
            moveSpeed *
            Time.deltaTime;
    }

    private void HandleMouseLook()
    {
        if (Mouse.current == null || cameraTransform == null)
            return;

        Vector2 mouseDelta = Mouse.current.delta.ReadValue();

        ApplyLook(
            mouseDelta.x * mouseSensitivity,
            mouseDelta.y * mouseSensitivity
        );
    }

    private void HandleArrowKeyLook()
    {
        if (cameraTransform == null)
            return;

        float horizontal = 0f;
        float vertical = 0f;

        if (Keyboard.current.leftArrowKey.isPressed)
            horizontal -= 1f;

        if (Keyboard.current.rightArrowKey.isPressed)
            horizontal += 1f;

        if (Keyboard.current.upArrowKey.isPressed)
            vertical += 1f;

        if (Keyboard.current.downArrowKey.isPressed)
            vertical -= 1f;

        if (horizontal == 0f && vertical == 0f)
            return;

        float lookDelta = arrowLookSpeed * Time.deltaTime;

        ApplyLook(
            horizontal * lookDelta,
            vertical * lookDelta
        );
    }

    private void ApplyLook(float lookX, float lookY)
    {
        // Rotation caused by the current roll, but WITHOUT the current pitch.
        Quaternion rollRotation =
            Quaternion.AngleAxis(cameraRoll, Vector3.forward);

        // "Up" after applying roll, but before pitch.
        Vector3 rolledUp =
            transform.TransformDirection(
                rollRotation * Vector3.up
            );

        // "Right" after applying roll, but before pitch.
        Vector3 rolledRight =
            transform.TransformDirection(
                rollRotation * Vector3.right
            );

        // LEFT / RIGHT: rotate around the current rolled-up axis.
        if (lookX != 0f)
        {
            transform.Rotate(
                rolledUp,
                lookX,
                Space.World
            );
        }

        // UP / DOWN: rotate around the current rolled-right axis.
        cameraPitch -= lookY;

        cameraPitch = Mathf.Clamp(
            cameraPitch,
            -maxLookAngle,
            maxLookAngle
        );

        ApplyCameraRotation();
    }

    private void HandleRoll()
    {
        if (cameraTransform == null)
            return;

        float roll = 0f;

        // E = clockwise
        if (Keyboard.current.eKey.isPressed)
            roll += 1f;

        // Q = counter-clockwise
        if (Keyboard.current.qKey.isPressed)
            roll -= 1f;

        if (roll == 0f)
            return;

        // Roll around the ZERO-PITCH forward axis.
        // This axis does not include the current pitch.
        cameraRoll -=
            roll *
            rollSpeed *
            Time.deltaTime;

        ApplyCameraRotation();
    }

    private void ApplyCameraRotation()
    {
        Quaternion rollRotation =
            Quaternion.AngleAxis(
                cameraRoll,
                Vector3.forward
            );

        Quaternion pitchRotation =
            Quaternion.AngleAxis(
                cameraPitch,
                Vector3.right
            );

        // Pitch is applied first, then the rolled reference frame is applied around it.
        cameraTransform.localRotation =
            rollRotation * pitchRotation;
    }

    private void HandleControls()
    {
        // Equals = increase movement speed
        if (Keyboard.current.equalsKey.wasPressedThisFrame)
            moveSpeed *= speedChangeFactor;

        // Minus = decrease movement speed
        if (Keyboard.current.minusKey.wasPressedThisFrame)
            moveSpeed /= speedChangeFactor;

        // C = display controls
        if (Keyboard.current.cKey.wasPressedThisFrame && menuController != null)
            menuController.ShowControls();

        // Left mouse click = select landmark
        if (Mouse.current != null &&
            Mouse.current.leftButton.wasPressedThisFrame)
        {
            TrySelectLandmark();
        }

        // 3 = cycle dust sprite transparency
        if (Keyboard.current.digit3Key.wasPressedThisFrame &&
            dustSpriteRenderer != null)
        {
            dustSpriteRenderer.CycleSpriteTransparency();
        }

        // 4 = cycle dust color schemes
        if (Keyboard.current.digit4Key.wasPressedThisFrame &&
            dustSpriteRenderer != null)
        {
            dustSpriteRenderer.NextColorScheme();
        }

        // 5 = cycle star LOD modes and clusters-only mode
        if (Keyboard.current.digit5Key.wasPressedThisFrame &&
            starsLodLoader != null)
        {
            starsLodLoader.CycleStarDisplayMode();
        }

        // 6 = toggle landmark markers and Orientation.
        // Locked during Gaming Mode, where landmark markers must remain visible.
        if (!isGamingMode && Keyboard.current.digit6Key.wasPressedThisFrame)
        {
            if (landmarkMarkerGenerator != null)
                landmarkMarkerGenerator.ToggleMarkers();

            if (orientation != null)
                orientation.SetActive(!orientation.activeSelf);
        }

        // 8 = toggle Stars LOD node bounds
        if (Keyboard.current.digit8Key.wasPressedThisFrame &&
            starsLODNodesVisualizer != null)
        {
            starsLODNodesVisualizer.RefreshBounds();
        }
    }

    private void HandleScanInput()
    {
        // Scanning controls are only available in Gaming Mode.
        if (!isGamingMode)
        {
            if (scanningVolume != null)
                scanningVolume.StopScanning();

            return;
        }

        // F: Start world scan.
        if (Keyboard.current != null &&
            Keyboard.current.fKey.wasPressedThisFrame)
        {
            if (worldScanWave != null)
                worldScanWave.StartScan();
        }

        if (Mouse.current == null)
        {
            if (scanningVolume != null)
                scanningVolume.StopScanning();

            return;
        }

        // Right click: Start scanning volume.
        if (Mouse.current.rightButton.wasPressedThisFrame)
        {
            if (scanningVolume != null)
                scanningVolume.StartScanning();
        }

        // Right mouse release: Stop scanning volume.
        if (Mouse.current.rightButton.wasReleasedThisFrame)
        {
            if (scanningVolume != null)
                scanningVolume.StopScanning();
        }
    }

    private void TrySelectLandmark()
    {
        if (cameraTransform == null)
        {
            Debug.LogWarning(
                "DesktopPlayerController: No camera assigned."
            );

            return;
        }

        Ray ray = new Ray(
            cameraTransform.position,
            cameraTransform.forward
        );

        if (Physics.Raycast(
            ray,
            out RaycastHit hit,
            selectionRayDistance
        ))
        {
            MarkerInfo info = hit.collider.GetComponentInParent<MarkerInfo>();

            if (info != null)
            {
                if (markerPopup != null)
                    markerPopup.Show(info);
            }
            else
            {
                Debug.Log(
                    "Ray hit object without MarkerInfo: " +
                    hit.collider.name
                );
            }
        }
    }

    private void OnEnable()
    {
        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        if (landmarkMarkerGenerator == null)
        {
            landmarkMarkerGenerator =
                FindAnyObjectByType<LandmarkMarkerGenerator>();
        }

        if (gameManager != null)
        {
            gameManager.OnEnteredGamingMode += HandleEnteredGamingMode;
            gameManager.OnExitedGamingMode += HandleExitedGamingMode;
        }

        // Synchronize with the current game mode.
        SetGamingMode(gameManager != null && gameManager.IsGamingMode);

        UpdateLandmarkCursorVisibility();
    }

    private void OnDisable()
    {
        if (gameManager != null)
        {
            gameManager.OnEnteredGamingMode -= HandleEnteredGamingMode;
            gameManager.OnExitedGamingMode -= HandleExitedGamingMode;
        }

        SetGamingMode(false);

        if (cursorCanvas != null)
            cursorCanvas.SetActive(false);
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
        if (active)
        {
            // Remember the free-exploration visibility setting once per game-mode session.
            if (!hasSavedLandmarkVisibility &&
                landmarkMarkerGenerator != null &&
                landmarkMarkerGenerator.markersRoot != null)
            {
                previousLandmarkVisibility =
                    landmarkMarkerGenerator.markersRoot.activeSelf;

                hasSavedLandmarkVisibility = true;
            }

            // Landmarks are always visible during Gaming Mode.
            if (landmarkMarkerGenerator != null &&
                landmarkMarkerGenerator.markersRoot != null &&
                !landmarkMarkerGenerator.markersRoot.activeSelf)
            {
                landmarkMarkerGenerator.SetMarkersVisible(true);
            }
        }
        else if (isGamingMode)
        {
            // Restore the visibility setting from before entering Gaming Mode.
            if (hasSavedLandmarkVisibility &&
                landmarkMarkerGenerator != null &&
                landmarkMarkerGenerator.markersRoot != null &&
                landmarkMarkerGenerator.markersRoot.activeSelf != previousLandmarkVisibility)
            {
                landmarkMarkerGenerator.SetMarkersVisible(
                    previousLandmarkVisibility
                );
            }

            hasSavedLandmarkVisibility = false;
        }

        isGamingMode = active;

        if (!active && scanningVolume != null)
            scanningVolume.StopScanning();
    }

    public void SetLandmarkCursorVisible(bool visible)
    {
        landmarkCursorRequestedVisible = visible;
        UpdateLandmarkCursorVisibility();
    }

    private void UpdateLandmarkCursorVisibility()
    {
        if (cursorCanvas != null)
        {
            cursorCanvas.SetActive(
                isActiveAndEnabled && landmarkCursorRequestedVisible
            );
        }
    }
}
