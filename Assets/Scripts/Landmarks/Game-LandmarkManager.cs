
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LandmarkManager : MonoBehaviour
{
    private const string UnlockedLandmarksKey = "UnlockedLandmarks_v1";

    [Header("References")]
    [SerializeField] private LandmarkMarkerGenerator markerGenerator;
    [SerializeField] private GameObject compassUI;
    [SerializeField] private GameManager gameManager;
    [SerializeField] private GameObject markersRoot;

    private readonly HashSet<string> unlockedLandmarks =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    [Serializable]
    private class LandmarkSaveData
    {
        public List<string> unlockedIds = new List<string>();
    }

    public int UnlockedCount => unlockedLandmarks.Count;
    public int TotalLandmarkCount { get; private set; }

    // Achievement system notifications.
    public event Action<int, int> OnProgressChanged;
    public event Action OnProgressReset;

    private void Awake()
    {
        if (markerGenerator == null)
            markerGenerator = FindAnyObjectByType<LandmarkMarkerGenerator>();

        if (gameManager == null)
            gameManager = FindAnyObjectByType<GameManager>();

        LoadUnlockedLandmarks();
    }

    private void OnEnable()
    {
        if (gameManager == null)
        {
            Debug.LogError("LandmarkManager: GameManager not found.");
            return;
        }

        gameManager.OnEnteredGamingMode += HandleEnteredGamingMode;
        gameManager.OnExitedGamingMode += HandleExitedGamingMode;
    }

    private IEnumerator Start()
    {
        // Allow LandmarkMarkerGenerator to generate its markers.
        yield return null;

        RefreshTotalLandmarkCount();

        if (markerGenerator != null)
            markerGenerator.SetMarkersVisible(true);

        if (compassUI != null && gameManager != null)
            compassUI.SetActive(!gameManager.IsGamingMode);

        ApplyCurrentMode();

        NotifyProgressChanged();
    }

    private void OnDisable()
    {
        if (gameManager == null)
            return;

        gameManager.OnEnteredGamingMode -= HandleEnteredGamingMode;
        gameManager.OnExitedGamingMode -= HandleExitedGamingMode;
    }

    // ========================================================
    // GAME MODE EVENTS
    // ========================================================

    private void HandleEnteredGamingMode()
    {
        if (markerGenerator != null)
            markerGenerator.SetMarkersVisible(true);

        if (compassUI != null)
            compassUI.SetActive(false);

        ApplyCurrentMode();
    }

    private void HandleExitedGamingMode()
    {
        if (markerGenerator != null)
            markerGenerator.SetMarkersVisible(false);

        if (compassUI != null)
            compassUI.SetActive(false);

        ApplyCurrentMode();
    }

    private void ApplyCurrentMode()
    {
        if (markersRoot == null || gameManager == null)
            return;

        foreach (Transform landmark in markersRoot.transform)
        {
            MarkerInfo info = landmark.GetComponent<MarkerInfo>();

            bool unlocked = info != null &&
                            IsLandmarkUnlocked(info);

            landmark.gameObject.SetActive(
                !gameManager.IsGamingMode || unlocked
            );
        }
    }

    // ========================================================
    // LANDMARK COUNT
    // ========================================================

    private void RefreshTotalLandmarkCount()
    {
        TotalLandmarkCount = 0;

        if (markersRoot == null)
            return;

        MarkerInfo[] markers =
            markersRoot.GetComponentsInChildren<MarkerInfo>(true);

        HashSet<string> uniqueIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (MarkerInfo info in markers)
        {
            if (info == null)
                continue;

            string id = GetLandmarkId(info);

            if (!string.IsNullOrEmpty(id))
                uniqueIds.Add(id);
        }

        TotalLandmarkCount = uniqueIds.Count;

        Debug.Log(
            $"LandmarkManager: {UnlockedCount}/{TotalLandmarkCount} landmarks unlocked."
        );
    }

    private void NotifyProgressChanged()
    {
        OnProgressChanged?.Invoke(
            UnlockedCount,
            TotalLandmarkCount
        );
    }

    // ========================================================
    // UNLOCKING
    // ========================================================

    public bool UnlockLandmark(MarkerInfo landmarkInfo)
    {
        if (landmarkInfo == null)
            return false;

        string id = GetLandmarkId(landmarkInfo);

        if (string.IsNullOrEmpty(id))
            return false;

        // Already unlocked.
        if (!unlockedLandmarks.Add(id))
            return false;

        // Save progress.
        SaveUnlockedLandmarks();

        // Make the landmark visible.
        landmarkInfo.gameObject.SetActive(true);

        // Notify the achievement system.
        NotifyProgressChanged();

        Debug.Log(
            $"Landmark unlocked: {landmarkInfo.objectName} " +
            $"({landmarkInfo.typeCode})"
        );

        return true;
    }

    public bool IsLandmarkUnlocked(MarkerInfo landmarkInfo)
    {
        if (landmarkInfo == null)
            return false;

        return unlockedLandmarks.Contains(
            GetLandmarkId(landmarkInfo)
        );
    }

    private string GetLandmarkId(MarkerInfo info)
    {
        if (info == null ||
            string.IsNullOrWhiteSpace(info.typeCode) ||
            string.IsNullOrWhiteSpace(info.objectName))
        {
            return string.Empty;
        }

        return $"{info.typeCode.Trim()}|{info.objectName.Trim()}";
    }

    // ========================================================
    // SAVE / LOAD
    // ========================================================

    private void SaveUnlockedLandmarks()
    {
        LandmarkSaveData data = new LandmarkSaveData
        {
            unlockedIds = new List<string>(unlockedLandmarks)
        };

        string json = JsonUtility.ToJson(data);

        PlayerPrefs.SetString(UnlockedLandmarksKey, json);
        PlayerPrefs.Save();
    }

    private void LoadUnlockedLandmarks()
    {
        unlockedLandmarks.Clear();

        if (!PlayerPrefs.HasKey(UnlockedLandmarksKey))
            return;

        string json = PlayerPrefs.GetString(UnlockedLandmarksKey);

        try
        {
            LandmarkSaveData data =
                JsonUtility.FromJson<LandmarkSaveData>(json);

            if (data == null || data.unlockedIds == null)
                return;

            foreach (string id in data.unlockedIds)
            {
                if (!string.IsNullOrEmpty(id))
                    unlockedLandmarks.Add(id);
            }

            Debug.Log(
                $"LandmarkManager: Loaded {unlockedLandmarks.Count} unlocked landmarks."
            );
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"LandmarkManager: Failed to load landmark progress: {ex.Message}"
            );
        }
    }

    // ========================================================
    // RESET PROGRESS
    // ========================================================

    public void ResetProgress()
    {
        unlockedLandmarks.Clear();

        PlayerPrefs.DeleteKey(UnlockedLandmarksKey);
        PlayerPrefs.Save();

        // Reset achievement progress too.
        OnProgressReset?.Invoke();

        // Restore marker visibility.
        if (markerGenerator != null)
            markerGenerator.SetMarkersVisible(true);

        ApplyCurrentMode();

        NotifyProgressChanged();

        Debug.Log("LandmarkManager: Gaming progress reset.");
    }
}
