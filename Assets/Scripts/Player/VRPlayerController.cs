using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

public class VRPlayerController : MonoBehaviour
{
    public MarkerPopup markerPopup;
    public LandmarkMarkerGenerator landmarkMarkerGenerator;

    [Header("Orientation")]
    public GameObject orientation;
    public Transform xrOrigin;
    public Transform headsetCamera;
    public Transform rightControllerTransform;

    [Header("Stars")]
    public StarsLODLoader starsLodLoader;

    [Header("Stars LOD Debug")]
    public StarsLODNodesVisualizer starsLODNodesVisualizer;

    [Header("Menu")]
    public MenuController menuController;

    [Header("Movement")]
    public float moveSpeed = 1.25f;
    public float speedChangeFactor = 2.0f;
    public float turnSpeed = 50.0f;

    public float inputDeadzone = 0.15f;
    public float movementSmoothing = 4.0f;
    public float turnSmoothing = 4.0f;

    [Header("Raycast Selection")]
    public float selectionRayDistance = 500.0f;
    public LayerMask landmarkLayerMask = ~0;
    public LineRenderer rightRayLine;

    [Header("Landmark Mode Ray")]
    [SerializeField] private CurveVisualController rightCurveVisual;

    private bool landmarksModeActive = false;
    private bool originalCurveVisualEnabled;
    private bool rayModeInitialized = false;
    private LineRenderer nativeRightRayLine;
    private bool originalNativeRayLineEnabled;

    [Header("Game-Scanning")]
    [SerializeField] private GameManager gameManager;
    [SerializeField] private WorldScanWave worldScanWave;
    [SerializeField] private ScanningVolume scanningVolume;

    private bool isGamingMode;
    private bool scanningVolumeInputActive;

    // Landmark display state to restore after Gaming Mode.
    private bool previousLandmarkMarkersVisible;
    private bool previousLandmarksModeActive;
    private bool previousOrientationActive;
    private bool landmarkDisplayStateSaved;

    [Header("Dust")]
    public DustSpriteRenderer dustSpriteRenderer;

    private float smoothedTurn = 0f;

    private bool previousLeftX = false;
    private bool previousLeftY = false;
    private bool previousLeftStickClick = false;
    private bool previousRightA = false;
    private bool previousRightB = false;
    private bool previousLeftTrigger = false;
    private bool previousLeftGrip = false;
    private bool previousRightTrigger = false;
    private bool previousRightGrip = false;

    // Right trigger single/double-click detection.
    [SerializeField, Min(0.1f)]
    private float rightTriggerDoubleClickWindow = 0.3f;

    private bool rightTriggerSingleClickPending = false;
    private float rightTriggerFirstClickTime = 0f;

    private void Start()
    {
        if (!XRSettings.isDeviceActive)
        {
            Destroy(this);
            return;
        }

        ResolveReferences();

        // Save the original XR pointer and its Line Renderer.
        if (rightCurveVisual != null)
        {
            originalCurveVisualEnabled = rightCurveVisual.enabled;

            // This is the Line Renderer used by the native XR pointer.
            nativeRightRayLine = rightCurveVisual.lineRenderer;

            if (nativeRightRayLine == null)
                nativeRightRayLine = rightCurveVisual.GetComponent<LineRenderer>();

            if (nativeRightRayLine != null)
                originalNativeRayLineEnabled = nativeRightRayLine.enabled;
            else
                Debug.LogWarning("Native Near-Far Line Renderer not found.");
        }
        else
        {
            Debug.LogWarning("Right Curve Visual Controller not assigned.");
        }

        // Initialize our separate LandmarkSelectionLine renderer.
        if (rightRayLine != null)
        {
            if (rightRayLine == nativeRightRayLine)
            {
                Debug.LogError(
                    "Right Ray Line must be the NEW LandmarkSelectionLine renderer, " +
                    "not the Line Renderer used by the Near-Far pointer.");
            }

            rightRayLine.useWorldSpace = true;
            rightRayLine.positionCount = 2;
            rightRayLine.enabled = false;
        }
        else
        {
            Debug.LogWarning("Landmark Selection Line Renderer not assigned.");
        }

        rayModeInitialized = true;
        SetRightLandmarkRayMode(landmarksModeActive);

        SubscribeToGameManager();
        SetGamingMode(gameManager != null && gameManager.IsGamingMode);
    }

    private void Update()
    {
        InputDevice leftHand =
            InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

        InputDevice rightHand =
            InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

        Vector2 leftStick = Vector2.zero;
        Vector2 rightStick = Vector2.zero;

        leftHand.TryGetFeatureValue(
            CommonUsages.primary2DAxis, out leftStick);

        rightHand.TryGetFeatureValue(
            CommonUsages.primary2DAxis, out rightStick);

        float rawMove =
            Mathf.Abs(leftStick.y) > inputDeadzone
                ? leftStick.y : 0f;

        float rawStrafe =
            Mathf.Abs(leftStick.x) > inputDeadzone
                ? leftStick.x : 0f;

        // Right stick left/right: rotate horizontally around Unity's global Y axis.
        float rawLookTurn =
            Mathf.Abs(rightStick.x) > inputDeadzone
                ? rightStick.x : 0f;

        smoothedTurn = Mathf.Lerp(
            smoothedTurn,
            rawLookTurn,
            turnSmoothing * Time.deltaTime);

        // Rotate around the headset position, keeping the viewer in place.
        // Vector3.up is Unity's global Y axis, so rotation stays in the X-Z plane.
        Transform rotationPivot =
            headsetCamera != null ? headsetCamera : transform;

        transform.RotateAround(
            rotationPivot.position,
            Vector3.up,
            smoothedTurn * turnSpeed * Time.deltaTime);

        // Left stick movement follows the headset's direction.
        Transform movementReference =
            headsetCamera != null ? headsetCamera : transform;

        Vector3 forward = movementReference.forward;
        Vector3 viewRight = movementReference.right;

        Vector3 movement =
            forward * rawMove +
            viewRight * rawStrafe;

        transform.position +=
            movement * moveSpeed * Time.deltaTime;

        HandleStarDisplayControl(rightHand);
        HandleVerticalMovement(rightHand);
        HandleSpeedControls(leftHand);
        HandleDustRenderingControls(leftHand);
        HandleRightTriggerGestures(rightHand);
        HandleControls(leftHand);
    }

    private void LateUpdate()
    {
        if (!landmarksModeActive ||
            rightRayLine == null ||
            rightControllerTransform == null)
            return;

        // Follow the tracked right controller every frame.
        Vector3 origin = rightControllerTransform.position;
        Vector3 direction = rightControllerTransform.forward;

        rightRayLine.SetPosition(0, origin);
        rightRayLine.SetPosition(
            1,
            origin + direction * selectionRayDistance);
    }

    private void OnEnable()
    {
        ResolveReferences();
        SubscribeToGameManager();

        if (gameManager != null)
            SetGamingMode(gameManager.IsGamingMode);

        if (rayModeInitialized)
            SetRightLandmarkRayMode(landmarksModeActive);
    }

    private void OnDisable()
    {
        if (gameManager != null)
        {
            gameManager.OnEnteredGamingMode -= HandleEnteredGamingMode;
            gameManager.OnExitedGamingMode -= HandleExitedGamingMode;
        }

        SetGamingMode(false);

        if (rayModeInitialized)
            SetRightLandmarkRayMode(false);
    }

    private void ResolveReferences()
    {
        if (landmarkMarkerGenerator == null)
            landmarkMarkerGenerator = FindAnyObjectByType<LandmarkMarkerGenerator>();

        if (dustSpriteRenderer == null)
            dustSpriteRenderer = FindAnyObjectByType<DustSpriteRenderer>();

        if (starsLodLoader == null)
            starsLodLoader = FindAnyObjectByType<StarsLODLoader>();

        if (starsLODNodesVisualizer == null)
            starsLODNodesVisualizer = FindAnyObjectByType<StarsLODNodesVisualizer>();

        if (menuController == null)
            menuController = FindAnyObjectByType<MenuController>();

        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        if (worldScanWave == null)
            worldScanWave = FindAnyObjectByType<WorldScanWave>();

        if (scanningVolume == null)
            scanningVolume = FindAnyObjectByType<ScanningVolume>();
    }

    private void SetRightLandmarkRayMode(bool enabled)
    {
        if (enabled)
        {
            // Stop the native XR visual from controlling its own renderer.
            if (rightCurveVisual != null)
                rightCurveVisual.enabled = false;

            if (nativeRightRayLine != null)
                nativeRightRayLine.enabled = false;

            // Show our independent straight line.
            if (rightRayLine != null)
                rightRayLine.enabled = true;
        }
        else
        {
            // Hide our custom line.
            if (rightRayLine != null)
                rightRayLine.enabled = false;

            // Restore the original XR pointer.
            if (rightCurveVisual != null)
                rightCurveVisual.enabled = originalCurveVisualEnabled;

            if (nativeRightRayLine != null)
                nativeRightRayLine.enabled = originalNativeRayLineEnabled;
        }
    }

    private void HandleStarDisplayControl(InputDevice rightHand)
    {
        bool rightGripPressed = false;

        rightHand.TryGetFeatureValue(
            CommonUsages.gripButton,
            out rightGripPressed);

        // Cycle once per press, not continuously while holding.
        if (rightGripPressed && !previousRightGrip)
        {
            if (starsLodLoader != null)
            {
                starsLodLoader.CycleStarDisplayMode();
            }
        }

        previousRightGrip = rightGripPressed;
    }

    private void HandleVerticalMovement(InputDevice rightHand)
    {
        bool buttonA = false;
        bool buttonB = false;

        rightHand.TryGetFeatureValue(CommonUsages.primaryButton, out buttonA);
        rightHand.TryGetFeatureValue(CommonUsages.secondaryButton, out buttonB);

        Transform view = headsetCamera != null ? headsetCamera : transform;

        // Use the headset's up direction, including its tilt.
        Vector3 viewUp = view.up;

        if (buttonB)
            transform.position += viewUp * moveSpeed * Time.deltaTime;

        if (buttonA)
            transform.position -= viewUp * moveSpeed * Time.deltaTime;

        previousRightA = buttonA;
        previousRightB = buttonB;
    }

    private void HandleSpeedControls(InputDevice leftHand)
    {
        bool leftX = false;
        bool leftY = false;

        leftHand.TryGetFeatureValue(CommonUsages.primaryButton, out leftX);
        leftHand.TryGetFeatureValue(CommonUsages.secondaryButton, out leftY);

        // X = decrease speed.
        if (leftX && !previousLeftX)
        {
            moveSpeed /= speedChangeFactor;
        }

        // Y = increase speed.
        if (leftY && !previousLeftY)
        {
            moveSpeed *= speedChangeFactor;
        }

        previousLeftX = leftX;
        previousLeftY = leftY;
    }

    private void HandleControls(InputDevice leftHand)
    {
        bool leftStickPressed = false;

        leftHand.TryGetFeatureValue(
            CommonUsages.primary2DAxisClick,
            out leftStickPressed);

        // Detect a new press, not a held stick.
        if (leftStickPressed && !previousLeftStickClick)
        {
            if (menuController != null)
                menuController.ShowControls();
        }

        previousLeftStickClick = leftStickPressed;
    }

    private void HandleDustRenderingControls(InputDevice leftHand)
    {
        bool leftTriggerPressed = false;
        bool leftGripPressed = false;

        leftHand.TryGetFeatureValue(
            CommonUsages.triggerButton,
            out leftTriggerPressed);

        leftHand.TryGetFeatureValue(
            CommonUsages.gripButton,
            out leftGripPressed);

        bool leftTriggerDown =
            leftTriggerPressed && !previousLeftTrigger;

        bool leftGripDown =
            leftGripPressed && !previousLeftGrip;

        if (isGamingMode)
        {
            // Left trigger: hold to scan.
            if (leftTriggerPressed && !scanningVolumeInputActive)
            {
                if (scanningVolume != null)
                {
                    scanningVolume.StartScanning();
                    scanningVolumeInputActive = true;
                }
            }
            else if (!leftTriggerPressed && scanningVolumeInputActive)
            {
                if (scanningVolume != null)
                    scanningVolume.StopScanning();

                scanningVolumeInputActive = false;
            }

            // Left grip: start world scan once per press.
            if (leftGripDown && worldScanWave != null)
            {
                worldScanWave.StartScan();
            }
        }
        else
        {
            // Normal controls outside Gaming Mode.
            if (dustSpriteRenderer != null)
            {
                // Left trigger: cycle dust color schemes.
                if (leftTriggerDown)
                    dustSpriteRenderer.NextColorScheme();

                // Left grip: cycle dust transparency.
                if (leftGripDown)
                    dustSpriteRenderer.CycleSpriteTransparency();
            }
        }

        previousLeftTrigger = leftTriggerPressed;
        previousLeftGrip = leftGripPressed;
    }

    private void HandleRightTriggerGestures(InputDevice rightHand)
    {
        bool triggerPressed = false;

        rightHand.TryGetFeatureValue(
            CommonUsages.triggerButton,
            out triggerPressed);

        // Detect a new press, rather than a held trigger.
        bool triggerDown = triggerPressed && !previousRightTrigger;
        previousRightTrigger = triggerPressed;

        // Execute a single click if its double-click window has expired.
        if (rightTriggerSingleClickPending &&
            Time.time - rightTriggerFirstClickTime >
            rightTriggerDoubleClickWindow)
        {
            rightTriggerSingleClickPending = false;
            TrySelectLandmark();
        }

        if (!triggerDown)
            return;

        // Second click within the time window = double click.
        if (rightTriggerSingleClickPending &&
            Time.time - rightTriggerFirstClickTime <=
            rightTriggerDoubleClickWindow)
        {
            rightTriggerSingleClickPending = false;

            if (!isGamingMode)
                ToggleLandmarksAndOrientation();
        }
        else
        {
            // Wait briefly to see whether another click follows.
            rightTriggerSingleClickPending = true;
            rightTriggerFirstClickTime = Time.time;
        }
    }

    private void ToggleLandmarksAndOrientation()
    {
        // Landmark display mode is locked on while Gaming Mode is active.
        if (isGamingMode)
            return;

        bool showLandmarks = !landmarksModeActive;

        if (landmarkMarkerGenerator != null)
            landmarkMarkerGenerator.SetMarkersVisible(showLandmarks);

        SetLandmarkRayVisible(showLandmarks);

        if (orientation != null)
            orientation.SetActive(!orientation.activeSelf);
    }

    private void TrySelectLandmark()
    {
        if (rightControllerTransform == null)
        {
            Debug.LogWarning("Right Controller Transform has not been assigned.");
            return;
        }

        // Use the same position and direction as the visible Landmark line.
        Vector3 rayOrigin = rightControllerTransform.position;
        Vector3 rayDirection = rightControllerTransform.forward;

        Ray ray = new Ray(rayOrigin, rayDirection);

        if (Physics.Raycast(
            ray,
            out RaycastHit hit,
            selectionRayDistance,
            landmarkLayerMask))
        {
            MarkerInfo info =
                hit.collider.GetComponentInParent<MarkerInfo>();

            if (info != null)
            {
                Debug.Log("Selected marker: " + info.objectName);

                if (markerPopup != null)
                    markerPopup.Show(info);
            }
            else
            {
                Debug.Log(
                    "Ray hit object without MarkerInfo: " + hit.collider.name);
            }
        }
        else
        {
            Debug.Log("Raycast hit nothing.");
        }
    }

    private void SubscribeToGameManager()
    {
        ResolveReferences();

        if (gameManager == null)
            return;

        // Avoid duplicate subscriptions.
        gameManager.OnEnteredGamingMode -= HandleEnteredGamingMode;
        gameManager.OnExitedGamingMode -= HandleExitedGamingMode;

        gameManager.OnEnteredGamingMode += HandleEnteredGamingMode;
        gameManager.OnExitedGamingMode += HandleExitedGamingMode;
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
            if (!isGamingMode)
                SaveLandmarkDisplayState();

            isGamingMode = true;

            // Gaming Mode always uses the landmark display mode.
            if (landmarkMarkerGenerator != null)
                landmarkMarkerGenerator.SetMarkersVisible(true);

            SetLandmarkRayVisible(true);

            if (orientation != null)
                orientation.SetActive(true);
        }
        else
        {
            bool wasGamingMode = isGamingMode;
            isGamingMode = false;

            if (wasGamingMode)
                RestoreLandmarkDisplayState();

            if (scanningVolume != null)
                scanningVolume.StopScanning();

            scanningVolumeInputActive = false;
        }
    }

    private void SaveLandmarkDisplayState()
    {
        previousLandmarkMarkersVisible =
            landmarkMarkerGenerator != null &&
            landmarkMarkerGenerator.markersRoot != null &&
            landmarkMarkerGenerator.markersRoot.activeSelf;

        previousLandmarksModeActive = landmarksModeActive;
        previousOrientationActive =
            orientation != null && orientation.activeSelf;

        landmarkDisplayStateSaved = true;
    }

    private void RestoreLandmarkDisplayState()
    {
        if (!landmarkDisplayStateSaved)
            return;

        if (landmarkMarkerGenerator != null)
            landmarkMarkerGenerator.SetMarkersVisible(previousLandmarkMarkersVisible);

        SetLandmarkRayVisible(previousLandmarksModeActive);

        if (orientation != null)
            orientation.SetActive(previousOrientationActive);

        landmarkDisplayStateSaved = false;
    }

    public void SetLandmarkRayVisible(bool visible)
    {
        // Prevent other callers from disabling the landmark ray during Gaming Mode.
        if (isGamingMode && !visible)
            return;

        landmarksModeActive = visible;

        if (rayModeInitialized)
            SetRightLandmarkRayMode(visible);
    }
}
