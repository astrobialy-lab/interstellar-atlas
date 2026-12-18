
using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class AchievementManager : MonoBehaviour
{
    private const string AchievementSaveKey = "Achievements_v1";

    private static readonly int[] Milestones =
    {
        25, 50, 75, 100
    };

    // ========================================================
    // TESTING
    // ========================================================

    [ContextMenu("Debug/Play 25% Achievement")]
    private void DebugPlay25() => DebugPlayAchievement(25);

    [ContextMenu("Debug/Play 50% Achievement")]
    private void DebugPlay50() => DebugPlayAchievement(50);

    [ContextMenu("Debug/Play 75% Achievement")]
    private void DebugPlay75() => DebugPlayAchievement(75);

    [ContextMenu("Debug/Play 100% Achievement")]
    private void DebugPlay100() => DebugPlayAchievement(100);

    private void DebugPlayAchievement(int milestone)
    {
        if (achievementRoutine == null)
        {
            pendingAchievements.Clear();
            pendingAchievements.Enqueue(milestone);
            achievementRoutine = StartCoroutine(PlayQueuedAchievements());
        }
        else
        {
            pendingAchievements.Enqueue(milestone);
        }
    }

    // ========================================================
    // REFERENCES
    // ========================================================

    [Header("References")]
    [SerializeField] private LandmarkManager landmarkManager;

    [Header("UI")]
    [Tooltip("The permanently active Achievement Canvas.")]
    [SerializeField] private RectTransform uiRoot;

    [Tooltip("The existing certificate panel. Initially disabled.")]
    [SerializeField] private RectTransform bannerRoot;

    [Tooltip("Empty RectTransform marking the permanent medal position.")]
    [SerializeField] private RectTransform medalCornerTarget;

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
    // INITIALIZATION
    // ========================================================

    private void Awake()
    {
        if (landmarkManager == null)
            landmarkManager = FindAnyObjectByType<LandmarkManager>();

        LoadAchievements();

        if (bannerRoot == null)
            return;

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

        if (sparkleLayer != null)
            ConfigureSparkleLayer();
    }

    private IEnumerator Start()
    {
        yield return null;

        if (landmarkManager == null)
        {
            Debug.LogError("AchievementManager: LandmarkManager not found.");
            yield break;
        }

        if (!ValidateReferences())
            yield break;

        uiInitialized = true;

        landmarkManager.OnProgressChanged += HandleProgressChanged;
        landmarkManager.OnProgressReset += HandleProgressReset;

        RestoreLatestBadge();

        CheckProgress(
            landmarkManager.UnlockedCount,
            landmarkManager.TotalLandmarkCount
        );
    }

    private void OnDestroy()
    {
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

        if (medalCornerTarget == null)
        {
            Debug.LogError("AchievementManager: Medal Corner Target is missing.");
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

    private void HandleProgressChanged(int unlocked, int total)
    {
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

        if (achievementRoutine == null && uiInitialized)
            achievementRoutine = StartCoroutine(PlayQueuedAchievements());
    }

    // ========================================================
    // ACHIEVEMENT QUEUE
    // ========================================================

    private IEnumerator PlayQueuedAchievements()
    {
        while (pendingAchievements.Count > 0)
        {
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
        if (!uiInitialized)
            yield break;

        GameObject badgePrefab = GetBadgePrefab(milestone);

        if (badgePrefab == null)
        {
            Debug.LogError($"AchievementManager: Badge prefab missing for {milestone}%.");
            yield break;
        }

        titleText.text = GetAchievementTitle(milestone);
        titleText.color = GetAchievementColor(milestone);
        descriptionText.text = GetAchievementDescription(milestone);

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

        // Both animations start in this frame.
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

        Vector3 targetPosition = medalCornerTarget.position;
        Quaternion targetRotation = medalCornerTarget.rotation;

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

        // All stars start at the center of the Sparkle Layer.
        Vector2 startPosition = Vector2.zero;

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

            Vector2 edgePosition =
                startPosition + direction * distanceToEdge;

            float extraTravel = sparkleExtraTravel *
                UnityEngine.Random.Range(0.75f, 1.25f);

            Vector2 endPosition =
                edgePosition + direction * extraTravel;

            // Create the UI star.
            GameObject starObject = new GameObject(
                "AchievementStar",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image)
            );

            starObject.transform.SetParent(sparkleLayer, false);

            activeSparkles.Add(starObject);

            RectTransform starRect =
                starObject.GetComponent<RectTransform>();

            starRect.anchorMin = new Vector2(0.5f, 0.5f);
            starRect.anchorMax = new Vector2(0.5f, 0.5f);
            starRect.pivot = new Vector2(0.5f, 0.5f);

            starRect.anchoredPosition = startPosition;

            float size = UnityEngine.Random.Range(
                Mathf.Min(sparkleSizeRange.x, sparkleSizeRange.y),
                Mathf.Max(sparkleSizeRange.x, sparkleSizeRange.y)
            );

            starRect.sizeDelta = new Vector2(size, size);

            float initialRotation =
                UnityEngine.Random.Range(0f, 360f);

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

                // Move independently from the banner.
                particle.rect.anchoredPosition = Vector2.LerpUnclamped(
                    particle.startPosition,
                    particle.endPosition,
                    movement
                );

                // Rotate while flying outward.
                particle.rect.localRotation = Quaternion.Euler(
                    0f,
                    0f,
                    particle.initialRotation +
                    particle.rotationSpeed * elapsed
                );

                // Pop, bounce, and gradually shrink.
                float scale = scaleIn * bounce * scaleOut;

                particle.rect.localScale = Vector3.one * scale;

                // Fade out only at the end.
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

        Vector3 first =
            sparkleLayer.InverseTransformPoint(worldCorners[0]);

        float minX = first.x;
        float maxX = first.x;
        float minY = first.y;
        float maxY = first.y;

        for (int i = 1; i < worldCorners.Length; i++)
        {
            Vector3 local =
                sparkleLayer.InverseTransformPoint(worldCorners[i]);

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

    private string GetAchievementTitle(int milestone)
    {
        switch (milestone)
        {
            case 25: return "FIRST FOOTPRINTS";
            case 50: return "STELLAR CARTOGRAPHER";
            case 75: return "DEEP SPACE PIONEER";
            case 100: return "MASTER OF THE COSMOS";
            default: return "ACHIEVEMENT UNLOCKED";
        }
    }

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

    private string GetAchievementDescription(int milestone)
    {
        switch (milestone)
        {
            case 25:
                return "Discover a quarter of the astronomical landmarks.";

            case 50:
                return "Discover half of the known astronomical landmarks.";

            case 75:
                return "Discover three quarters of the astronomical landmarks.";

            case 100:
                return "Discover every landmark in the astronomical catalogue.";

            default:
                return string.Empty;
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

        currentCornerBadge = Instantiate(badgePrefab, uiRoot, false);

        RectTransform badgeRect =
            currentCornerBadge.GetComponent<RectTransform>();

        if (badgeRect == null)
        {
            Destroy(currentCornerBadge);
            currentCornerBadge = null;
            return;
        }

        Vector3 prefabScale = badgeRect.localScale;

        badgeRect.position = medalCornerTarget.position;
        badgeRect.rotation = medalCornerTarget.rotation;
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
