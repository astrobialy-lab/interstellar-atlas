using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

public class AchievementManager : MonoBehaviour
{
    private const string AchievementSaveKey = "Achievements_v1";

    private static readonly int[] Milestones =
    {
        25, 50, 75, 100
    };

    // ========================================================
    // REFERENCES
    // ========================================================

    [Header("References")]
    [SerializeField] private LandmarkManager landmarkManager;
    [SerializeField] private GameManager gameManager;

    private GameManager subscribedGameManager;
    private bool isGamingMode;
    private bool isVR;

    [Header("UI")]
    [Tooltip("The root of the Achievement Canvas. It is only active in gaming mode.")]
    [SerializeField] private RectTransform uiRoot;

    [Tooltip("The existing certificate panel. Initially disabled.")]
    [SerializeField] private RectTransform bannerRoot;

    [Tooltip("The UI object that holds the permanent achievement badge.")]
    [SerializeField] private RectTransform medalCorner;
    [SerializeField] private TMP_Text landmarkProgressText;

    [Header("Medal Corner Position")]
    [SerializeField] private Vector2 pcMedalCornerPosition = new Vector2(-30f, -30f);
    [SerializeField] private Vector2 vrMedalCornerPosition = new Vector2(-100f, -100f);

    // ========================================================
    // STAR BURST
    // ========================================================

    [Header("Star Burst")]
    [Tooltip("Full-screen UI layer for the stars.")]
    [SerializeField] private RectTransform sparkleLayer;

    [Tooltip("Four-point sparkle sprite.")]
    [SerializeField] private Sprite sparkleSprite;

    [Tooltip("Five-point star sprite.")]
    [SerializeField] private Sprite starSprite;

    [Tooltip("Number of stars created for each achievement.")]
    [SerializeField, Min(1)] private int starCount = 12;

    [Tooltip("Duration of the independent star animation.")]
    [SerializeField, Min(0.1f)] private float starAnimationDuration = 3f;

    [Tooltip("Distance from the center where stars initially spawn (UI units).")]
    [SerializeField, Min(0f)] private float sparkleStartRadius = 80f;

    [Tooltip("Additional distance stars travel beyond the banner.")]
    [SerializeField, Min(0f)] private float sparkleExtraTravel = 140f;

    [SerializeField]
    private Vector2 sparkleSizeRange = new Vector2(12f, 24f);

    private RectTransform sparkleSourceRect;

    // ========================================================
    // BANNER TEXT
    // ========================================================

    private CanvasGroup bannerCanvasGroup;
    private TMP_Text titleText;
    private TMP_Text descriptionText;

    // ========================================================
    // BADGE PREFABS
    // ========================================================

    [Header("Badge Prefabs")]
    [SerializeField] private GameObject bronzeBadgePrefab;
    [SerializeField] private GameObject silverBadgePrefab;
    [SerializeField] private GameObject goldBadgePrefab;
    [SerializeField] private GameObject goldEliteBadgePrefab;

    [Header("Badge Position")]
    [SerializeField]
    private Vector2 badgeStartAnchoredPosition = new Vector2(0f, -101f);

    // ========================================================
    // ANIMATION
    // ========================================================

    [Header("Animation")]
    [SerializeField, Min(0f)] private float popupDuration = 0.4f;
    [SerializeField, Min(0f)] private float displayDuration = 2.5f;
    [SerializeField, Min(0f)] private float transitionDuration = 0.8f;

    [Tooltip("Limits popup animation progress per rendered frame.")]
    [SerializeField, Min(0.001f)]
    private float maxPopupDeltaTime = 1f / 60f;

    [Header("Badge Scaling")]
    [SerializeField, Min(0f)] private float badgeBannerScaleMultiplier = 1f;
    [SerializeField, Min(0f)] private float badgeCornerScaleMultiplier = 0.55f;

    // ========================================================
    // STATE
    // ========================================================

    private readonly HashSet<int> unlockedAchievements = new HashSet<int>();
    private readonly Queue<int> pendingAchievements = new Queue<int>();

    private Coroutine achievementRoutine;
    private Coroutine sparkleRoutine;

    private GameObject movingBadge;
    private GameObject currentCornerBadge;

    private readonly List<GameObject> activeSparkles = new List<GameObject>();

    private Vector3 originalBannerScale;
    private bool uiInitialized;

    [Serializable]
    private class AchievementSaveData
    {
        public List<int> unlockedMilestones = new List<int>();
    }

    // ========================================================
    // LIFECYCLE
    // ========================================================

    private void Awake()
    {
        if (landmarkManager == null)
            landmarkManager = FindAnyObjectByType<LandmarkManager>();

        LoadAchievements();

        isVR = XRSettings.isDeviceActive;
        UpdateMedalCornerPosition();

        if (bannerRoot != null)
        {
            originalBannerScale = bannerRoot.localScale;

            bannerCanvasGroup = bannerRoot.GetComponent<CanvasGroup>();

            if (bannerCanvasGroup == null)
                bannerCanvasGroup = bannerRoot.gameObject.AddComponent<CanvasGroup>();

            bannerCanvasGroup.interactable = false;
            bannerCanvasGroup.blocksRaycasts = false;
            bannerCanvasGroup.alpha = 1f;

            FindBannerText();

            sparkleSourceRect = FindSparkleSourceRect();

            bannerRoot.gameObject.SetActive(false);
        }

        if (sparkleLayer != null)
            ConfigureSparkleLayer();

        // The Achievement Canvas is controlled by the current game mode.
        if (uiRoot != null)
            uiRoot.gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        ResolveGameManager();

        SetGamingMode(
            gameManager != null && gameManager.IsGamingMode
        );
    }

    private IEnumerator Start()
    {
        // Resolve again in case the manager was not available during OnEnable.
        ResolveGameManager();

        SetGamingMode(
            gameManager != null && gameManager.IsGamingMode
        );

        if (landmarkManager == null)
        {
            Debug.LogError("AchievementManager: LandmarkManager not found.");
            yield break;
        }

        while (!landmarkManager.IsInitialized)
            yield return null;

        if (!ValidateReferences())
            yield break;

        uiInitialized = true;

        landmarkManager.OnProgressChanged += HandleProgressChanged;
        landmarkManager.OnProgressReset += HandleProgressReset;

        UpdateLandmarkProgressText(
            landmarkManager.UnlockedCount,
            landmarkManager.TotalLandmarkCount
        );

        RestoreLatestBadge();

        CheckProgress(
            landmarkManager.UnlockedCount,
            landmarkManager.TotalLandmarkCount
        );
    }

    private void Update()
    {
        // XR can become active after Awake, so keep the corner position in sync.
        bool detectedVR = XRSettings.isDeviceActive;

        if (detectedVR == isVR)
            return;

        isVR = detectedVR;
        UpdateMedalCornerPosition();
    }

    private void OnDisable()
    {
        UnsubscribeFromGameManager();
        SetGamingMode(false);
    }

    private void OnDestroy()
    {
        UnsubscribeFromGameManager();

        if (landmarkManager != null)
        {
            landmarkManager.OnProgressChanged -= HandleProgressChanged;
            landmarkManager.OnProgressReset -= HandleProgressReset;
        }

        if (sparkleRoutine != null)
            StopCoroutine(sparkleRoutine);

        ClearSparkles();
    }

    // ========================================================
    // GAME MODE
    // ========================================================

    private void ResolveGameManager()
    {
        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        if (gameManager == subscribedGameManager)
            return;

        UnsubscribeFromGameManager();

        if (gameManager == null)
            return;

        subscribedGameManager = gameManager;

        subscribedGameManager.OnEnteredGamingMode += HandleEnteredGamingMode;
        subscribedGameManager.OnExitedGamingMode += HandleExitedGamingMode;
    }

    private void UnsubscribeFromGameManager()
    {
        if (subscribedGameManager != null)
        {
            subscribedGameManager.OnEnteredGamingMode -= HandleEnteredGamingMode;
            subscribedGameManager.OnExitedGamingMode -= HandleExitedGamingMode;
        }

        subscribedGameManager = null;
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
        UpdateMedalCornerPosition();

        if (uiRoot != null && uiRoot.gameObject.activeSelf != active)
            uiRoot.gameObject.SetActive(active);

        // Achievements earned outside gaming mode remain queued until it is entered.
        if (active &&
            uiInitialized &&
            pendingAchievements.Count > 0 &&
            achievementRoutine == null)
        {
            achievementRoutine = StartCoroutine(PlayQueuedAchievements());
        }
    }

    private void UpdateMedalCornerPosition()
    {
        if (medalCorner == null)
            return;

        medalCorner.anchoredPosition =
            isVR ? vrMedalCornerPosition : pcMedalCornerPosition;
    }

    // ========================================================
    // VALIDATION
    // ========================================================

    private bool ValidateReferences()
    {
        bool valid = true;

        if (uiRoot == null)
        {
            Debug.LogError("AchievementManager: UI Root is missing.");
            valid = false;
        }

        if (bannerRoot == null)
        {
            Debug.LogError("AchievementManager: Banner Root is missing.");
            valid = false;
        }

        if (medalCorner == null)
        {
            Debug.LogError("AchievementManager: Medal Corner is missing.");
            valid = false;
        }

        if (sparkleLayer == null)
        {
            Debug.LogError("AchievementManager: Sparkle Layer is missing.");
            valid = false;
        }

        if (sparkleSprite == null || starSprite == null)
        {
            Debug.LogError("AchievementManager: Assign both Sparkle Sprite and Star Sprite.");
            valid = false;
        }

        if (titleText == null || descriptionText == null)
        {
            Debug.LogError(
                "AchievementManager: Banner must contain TMP objects " +
                "named 'Title' and 'Description'."
            );

            valid = false;
        }

        return valid;
    }

    private void FindBannerText()
    {
        titleText = null;
        descriptionText = null;

        if (bannerRoot == null)
            return;

        TMP_Text[] texts = bannerRoot.GetComponentsInChildren<TMP_Text>(true);

        foreach (TMP_Text text in texts)
        {
            if (text.gameObject.name == "Title")
                titleText = text;
            else if (text.gameObject.name == "Description")
                descriptionText = text;
        }
    }

    // ========================================================
    // PROGRESS
    // ========================================================

    private void UpdateLandmarkProgressText(int unlocked, int total)
    {
        if (landmarkProgressText == null)
            return;

        landmarkProgressText.text = $"{unlocked} / {total}";
    }

    private void HandleProgressChanged(int unlocked, int total)
    {
        UpdateLandmarkProgressText(unlocked, total);
        CheckProgress(unlocked, total);
    }

    private void CheckProgress(int unlocked, int total)
    {
        if (total <= 0)
            return;

        float percentage = (float)unlocked / total * 100f;
        bool changed = false;

        foreach (int milestone in Milestones)
        {
            if (percentage < milestone)
                continue;

            if (!unlockedAchievements.Add(milestone))
                continue;

            pendingAchievements.Enqueue(milestone);
            changed = true;
        }

        if (!changed)
            return;

        SaveAchievements();

        if (isGamingMode && achievementRoutine == null && uiInitialized)
            achievementRoutine = StartCoroutine(PlayQueuedAchievements());
    }

    // ========================================================
    // ACHIEVEMENT QUEUE
    // ========================================================

    private IEnumerator PlayQueuedAchievements()
    {
        while (pendingAchievements.Count > 0)
        {
            // Do not consume queued achievements while the canvas is hidden.
            while (!isGamingMode)
                yield return null;

            int milestone = pendingAchievements.Dequeue();

            yield return ShowAchievement(milestone);

            yield return new WaitForSecondsRealtime(0.2f);
        }

        achievementRoutine = null;
    }

    // ========================================================
    // ACHIEVEMENT PRESENTATION
    // ========================================================

    private IEnumerator ShowAchievement(int milestone)
    {
        if (!uiInitialized || !isGamingMode)
            yield break;

        GameObject badgePrefab = GetBadgePrefab(milestone);

        if (badgePrefab == null)
        {
            Debug.LogError($"AchievementManager: Badge prefab missing for {milestone}%.");
            yield break;
        }

        titleText.text = "STELLAR CARTOGRAPHER";
        titleText.color = GetAchievementColor(milestone);
        descriptionText.text = "Discover " + milestone + "% of the astronomical landmarks";

        bannerCanvasGroup.alpha = 1f;
        bannerRoot.localScale = Vector3.zero;
        bannerRoot.gameObject.SetActive(true);

        // Create the badge inside the certificate.
        movingBadge = Instantiate(badgePrefab, bannerRoot, false);

        RectTransform badgeRect = movingBadge.GetComponent<RectTransform>();

        if (badgeRect == null)
        {
            Debug.LogError("AchievementManager: Badge prefab needs a RectTransform.");

            Destroy(movingBadge);
            movingBadge = null;

            bannerRoot.gameObject.SetActive(false);
            yield break;
        }

        // Preserve the badge prefab's original scale.
        Vector3 prefabScale = badgeRect.localScale;
        Vector3 bannerBadgeScale = prefabScale * badgeBannerScaleMultiplier;

        badgeRect.anchoredPosition = badgeStartAnchoredPosition;
        badgeRect.localScale = bannerBadgeScale;
        badgeRect.SetAsLastSibling();

        // Keep the banner at zero scale for one rendered frame.
        yield return null;

        // ----------------------------------------------------
        // PHASE 1: BANNER POPUP + INDEPENDENT STAR BURST
        // ----------------------------------------------------

        if (sparkleRoutine != null)
        {
            StopCoroutine(sparkleRoutine);
            sparkleRoutine = null;
            ClearSparkles();
        }

        sparkleRoutine = StartCoroutine(PlaySparkles(titleText.color));

        float elapsed = 0f;

        while (elapsed < popupDuration)
        {
            elapsed += Mathf.Min(
                Time.unscaledDeltaTime,
                maxPopupDeltaTime
            );

            float t = popupDuration > 0f
                ? Mathf.Clamp01(elapsed / popupDuration)
                : 1f;

            float eased = EaseOutBack(t);

            bannerRoot.localScale = Vector3.LerpUnclamped(
                Vector3.zero,
                originalBannerScale,
                eased
            );

            yield return null;
        }

        bannerRoot.localScale = originalBannerScale;
        bannerCanvasGroup.alpha = 1f;

        // ----------------------------------------------------
        // PHASE 2: DISPLAY
        // ----------------------------------------------------

        yield return new WaitForSecondsRealtime(displayDuration);

        // ----------------------------------------------------
        // PHASE 3: BADGE TRAVELS TO HUD CORNER
        // ----------------------------------------------------

        Vector3 startPosition = badgeRect.position;
        Quaternion startRotation = badgeRect.rotation;

        badgeRect.SetParent(uiRoot, true);

        Vector3 startScale = badgeRect.localScale;
        Vector3 targetScale = prefabScale * badgeCornerScaleMultiplier;

        Vector3 targetPosition = medalCorner.position;
        Quaternion targetRotation = medalCorner.rotation;

        elapsed = 0f;

        while (elapsed < transitionDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            float t = transitionDuration > 0f
                ? Mathf.Clamp01(elapsed / transitionDuration)
                : 1f;

            float eased = Mathf.SmoothStep(0f, 1f, t);

            bannerCanvasGroup.alpha = 1f - eased;

            bannerRoot.localScale = Vector3.Lerp(
                originalBannerScale,
                originalBannerScale * 0.96f,
                eased
            );

            badgeRect.position = Vector3.Lerp(
                startPosition,
                targetPosition,
                eased
            );

            badgeRect.localScale = Vector3.Lerp(
                startScale,
                targetScale,
                eased
            );

            badgeRect.rotation = Quaternion.Lerp(
                startRotation,
                targetRotation,
                eased
            );

            yield return null;
        }

        // ----------------------------------------------------
        // FINISH
        // ----------------------------------------------------

        badgeRect.position = targetPosition;
        badgeRect.localScale = targetScale;
        badgeRect.rotation = targetRotation;

        // The badge has reached the MedalCorner. Make it a child of that object.
        badgeRect.SetParent(medalCorner, true);

        if (currentCornerBadge != null)
            Destroy(currentCornerBadge);

        currentCornerBadge = movingBadge;
        movingBadge = null;

        bannerRoot.gameObject.SetActive(false);
        bannerCanvasGroup.alpha = 1f;
        bannerRoot.localScale = originalBannerScale;
    }

    // ========================================================
    // STAR BURST
    // ========================================================

    private void ConfigureSparkleLayer()
    {
        if (sparkleLayer == null)
            return;

        sparkleLayer.anchorMin = Vector2.zero;
        sparkleLayer.anchorMax = Vector2.one;
        sparkleLayer.pivot = new Vector2(0.5f, 0.5f);
        sparkleLayer.offsetMin = Vector2.zero;
        sparkleLayer.offsetMax = Vector2.zero;
    }

    private IEnumerator PlaySparkles(Color sparkleColor)
    {
        if (sparkleLayer == null ||
            sparkleSprite == null ||
            starSprite == null ||
            !sparkleLayer.gameObject.activeInHierarchy)
        {
            sparkleRoutine = null;
            yield break;
        }

        ConfigureSparkleLayer();

        Canvas sparkleCanvas = sparkleLayer.GetComponentInParent<Canvas>();
        Canvas bannerCanvas = bannerRoot.GetComponentInParent<Canvas>();

        if (sparkleCanvas == null ||
            bannerCanvas == null ||
            sparkleCanvas != bannerCanvas)
        {
            Debug.LogError(
                "AchievementManager: Banner and Sparkle Layer must use the same Canvas."
            );

            sparkleRoutine = null;
            yield break;
        }

        // Temporarily use the banner's full size to calculate star paths.
        Vector3 animatedBannerScale = bannerRoot.localScale;
        bannerRoot.localScale = originalBannerScale;

        RectTransform sourceRect = sparkleSourceRect != null
            ? sparkleSourceRect
            : bannerRoot;

        Rect visualBounds = GetRectInSparkleLayerSpace(sourceRect);

        bannerRoot.localScale = animatedBannerScale;

        int count = Mathf.Max(1, starCount);
        List<StarParticle> particles = new List<StarParticle>(count);

        // ----------------------------------------------------
        // CREATE STARS
        // ----------------------------------------------------

        for (int i = 0; i < count; i++)
        {
            Vector2 direction = UnityEngine.Random.insideUnitCircle.normalized;

            if (direction.sqrMagnitude < 0.001f)
                direction = Vector2.up;

            Vector2 startPosition = direction * sparkleStartRadius;

            // Calculate where this star exits the banner.
            float distanceToVerticalEdge =
                Mathf.Abs(direction.x) > 0.0001f
                    ? (direction.x > 0f
                        ? (visualBounds.xMax - startPosition.x) / direction.x
                        : (visualBounds.xMin - startPosition.x) / direction.x)
                    : float.PositiveInfinity;

            float distanceToHorizontalEdge =
                Mathf.Abs(direction.y) > 0.0001f
                    ? (direction.y > 0f
                        ? (visualBounds.yMax - startPosition.y) / direction.y
                        : (visualBounds.yMin - startPosition.y) / direction.y)
                    : float.PositiveInfinity;

            float distanceToEdge = Mathf.Max(
                0f,
                Mathf.Min(
                    distanceToVerticalEdge,
                    distanceToHorizontalEdge
                )
            );

            Vector2 edgePosition = startPosition + direction * distanceToEdge;

            float extraTravel = sparkleExtraTravel *
                UnityEngine.Random.Range(0.75f, 1.25f);

            Vector2 endPosition = edgePosition + direction * extraTravel;

            // Create the UI star.
            GameObject starObject = new GameObject(
                "AchievementStar",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image)
            );

            starObject.transform.SetParent(sparkleLayer, false);
            activeSparkles.Add(starObject);

            RectTransform starRect = starObject.GetComponent<RectTransform>();

            starRect.anchorMin = new Vector2(0.5f, 0.5f);
            starRect.anchorMax = new Vector2(0.5f, 0.5f);
            starRect.pivot = new Vector2(0.5f, 0.5f);
            starRect.anchoredPosition = startPosition;

            float size = UnityEngine.Random.Range(
                Mathf.Min(sparkleSizeRange.x, sparkleSizeRange.y),
                Mathf.Max(sparkleSizeRange.x, sparkleSizeRange.y)
            );

            starRect.sizeDelta = new Vector2(size, size);

            float initialRotation = UnityEngine.Random.Range(0f, 360f);

            starRect.localRotation = Quaternion.Euler(
                0f,
                0f,
                initialRotation
            );

            Image image = starObject.GetComponent<Image>();
            image.sprite = UnityEngine.Random.value < 0.5f
                ? sparkleSprite
                : starSprite;

            image.type = Image.Type.Simple;
            image.color = sparkleColor;
            image.raycastTarget = false;
            image.maskable = false;
            image.preserveAspect = true;

            particles.Add(new StarParticle
            {
                rect = starRect,
                image = image,
                startPosition = startPosition,
                endPosition = endPosition,
                initialRotation = initialRotation,
                rotationSpeed = UnityEngine.Random.Range(-220f, 220f),
                color = sparkleColor
            });
        }

        // ----------------------------------------------------
        // ANIMATE STARS
        // ----------------------------------------------------

        float duration = Mathf.Max(0.1f, starAnimationDuration);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            // Outward movement with a quick initial burst.
            float movement = 1f - Mathf.Pow(1f - t, 3f);

            // Small pop at the beginning, followed by a gradual shrink.
            float scaleIn = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(t / 0.12f)
            );

            float bounce = 1f + 0.22f *
                Mathf.Sin(Mathf.Clamp01(t / 0.18f) * Mathf.PI);

            float scaleOut = 1f - Mathf.SmoothStep(
                0.82f,
                1f,
                t
            );

            // Stay fully opaque until the final 10% of the animation.
            float fadeOut = 1f - Mathf.SmoothStep(
                0.9f,
                1f,
                t
            );

            foreach (StarParticle particle in particles)
            {
                if (particle.rect == null || particle.image == null)
                    continue;

                particle.rect.anchoredPosition = Vector2.LerpUnclamped(
                    particle.startPosition,
                    particle.endPosition,
                    movement
                );

                particle.rect.localRotation = Quaternion.Euler(
                    0f,
                    0f,
                    particle.initialRotation + particle.rotationSpeed * elapsed
                );

                float scale = scaleIn * bounce * scaleOut;
                particle.rect.localScale = Vector3.one * scale;

                Color color = particle.color;
                color.a *= fadeOut;
                particle.image.color = color;
            }

            yield return null;
        }

        // ----------------------------------------------------
        // CLEANUP
        // ----------------------------------------------------

        ClearSparkles();
        sparkleRoutine = null;
    }

    private RectTransform FindSparkleSourceRect()
    {
        if (bannerRoot == null)
            return null;

        RectTransform[] rects =
            bannerRoot.GetComponentsInChildren<RectTransform>(true);

        foreach (RectTransform rect in rects)
        {
            if (rect != bannerRoot &&
                string.Equals(
                    rect.name,
                    "Background",
                    StringComparison.OrdinalIgnoreCase
                ))
            {
                return rect;
            }
        }

        return bannerRoot;
    }

    private Rect GetRectInSparkleLayerSpace(RectTransform source)
    {
        Vector3[] worldCorners = new Vector3[4];
        source.GetWorldCorners(worldCorners);

        Vector3 first = sparkleLayer.InverseTransformPoint(worldCorners[0]);

        float minX = first.x;
        float maxX = first.x;
        float minY = first.y;
        float maxY = first.y;

        for (int i = 1; i < worldCorners.Length; i++)
        {
            Vector3 local = sparkleLayer.InverseTransformPoint(worldCorners[i]);

            minX = Mathf.Min(minX, local.x);
            maxX = Mathf.Max(maxX, local.x);
            minY = Mathf.Min(minY, local.y);
            maxY = Mathf.Max(maxY, local.y);
        }

        return Rect.MinMaxRect(minX, minY, maxX, maxY);
    }

    private void ClearSparkles()
    {
        foreach (GameObject sparkle in activeSparkles)
        {
            if (sparkle != null)
                Destroy(sparkle);
        }

        activeSparkles.Clear();
    }

    private class StarParticle
    {
        public RectTransform rect;
        public Image image;

        public Vector2 startPosition;
        public Vector2 endPosition;

        public float initialRotation;
        public float rotationSpeed;

        public Color color;
    }

    // ========================================================
    // ACHIEVEMENT INFORMATION
    // ========================================================

    private Color GetAchievementColor(int milestone)
    {
        switch (milestone)
        {
            case 25: return new Color32(205, 127, 50, 255);
            case 50: return new Color32(215, 215, 215, 255);
            case 75:
            case 100: return new Color32(255, 215, 0, 255);
            default: return Color.white;
        }
    }

    private GameObject GetBadgePrefab(int milestone)
    {
        switch (milestone)
        {
            case 25: return bronzeBadgePrefab;
            case 50: return silverBadgePrefab;
            case 75: return goldBadgePrefab;
            case 100: return goldEliteBadgePrefab;
            default: return null;
        }
    }

    // ========================================================
    // RESTORE HIGHEST BADGE
    // ========================================================

    private void RestoreLatestBadge()
    {
        int highestMilestone = 0;

        foreach (int milestone in Milestones)
        {
            if (unlockedAchievements.Contains(milestone))
                highestMilestone = milestone;
        }

        if (highestMilestone == 0)
            return;

        GameObject badgePrefab = GetBadgePrefab(highestMilestone);

        if (badgePrefab == null)
            return;

        currentCornerBadge = Instantiate(badgePrefab, medalCorner, false);

        RectTransform badgeRect =
            currentCornerBadge.GetComponent<RectTransform>();

        if (badgeRect == null)
        {
            Destroy(currentCornerBadge);
            currentCornerBadge = null;
            return;
        }

        Vector3 prefabScale = badgeRect.localScale;

        badgeRect.position = medalCorner.position;
        badgeRect.rotation = medalCorner.rotation;
        badgeRect.localScale = prefabScale * badgeCornerScaleMultiplier;
    }

    // ========================================================
    // SAVE / LOAD
    // ========================================================

    private void SaveAchievements()
    {
        AchievementSaveData data = new AchievementSaveData
        {
            unlockedMilestones = new List<int>(unlockedAchievements)
        };

        string json = JsonUtility.ToJson(data);

        PlayerPrefs.SetString(AchievementSaveKey, json);
        PlayerPrefs.Save();
    }

    private void LoadAchievements()
    {
        unlockedAchievements.Clear();

        if (!PlayerPrefs.HasKey(AchievementSaveKey))
            return;

        try
        {
            AchievementSaveData data =
                JsonUtility.FromJson<AchievementSaveData>(
                    PlayerPrefs.GetString(AchievementSaveKey)
                );

            if (data == null || data.unlockedMilestones == null)
                return;

            foreach (int milestone in data.unlockedMilestones)
            {
                foreach (int validMilestone in Milestones)
                {
                    if (milestone == validMilestone)
                    {
                        unlockedAchievements.Add(milestone);
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"AchievementManager: Failed to load achievements: {ex.Message}"
            );
        }
    }

    // ========================================================
    // RESET
    // ========================================================

    private void HandleProgressReset()
    {
        unlockedAchievements.Clear();
        pendingAchievements.Clear();

        PlayerPrefs.DeleteKey(AchievementSaveKey);
        PlayerPrefs.Save();

        if (achievementRoutine != null)
        {
            StopCoroutine(achievementRoutine);
            achievementRoutine = null;
        }

        if (sparkleRoutine != null)
        {
            StopCoroutine(sparkleRoutine);
            sparkleRoutine = null;
        }

        ClearSparkles();

        if (movingBadge != null)
            Destroy(movingBadge);

        if (currentCornerBadge != null)
            Destroy(currentCornerBadge);

        movingBadge = null;
        currentCornerBadge = null;

        if (bannerRoot != null)
        {
            bannerRoot.gameObject.SetActive(false);

            if (bannerCanvasGroup != null)
                bannerCanvasGroup.alpha = 1f;

            bannerRoot.localScale = originalBannerScale;
        }
    }

    // ========================================================
    // EASING
    // ========================================================

    private float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;

        return 1f + c3 * Mathf.Pow(t - 1f, 3f)
                   + c1 * Mathf.Pow(t - 1f, 2f);
    }
}
