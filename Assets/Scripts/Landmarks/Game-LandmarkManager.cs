
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Timeline;

public class LandmarkManager : MonoBehaviour
{
    private const string UnlockedLandmarksKey = "UnlockedLandmarks_v1";

    [Header("References")]
    [SerializeField] private LandmarkMarkerGenerator markerGenerator;
    [SerializeField] private GameObject compassUI;
    [SerializeField] private GameManager gameManager;

    public IReadOnlyList<MarkerInfo> GeneratedMarkers => markerGenerator != null ? markerGenerator.GeneratedMarkers : null;

    public bool IsInitialized { get; private set; }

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
        // Allow LandmarkMarkerGenerator to finish generating markers.
        yield return null;

        if (GeneratedMarkers == null)
        {
            Debug.LogError("LandmarkManager: Landmark generator is missing.");

            IsInitialized = true;
            yield break;
        }

        RefreshTotalLandmarkCount();

        // Remove old saved IDs belonging to unrelated markers.
        RemoveInvalidSavedLandmarks();

        markerGenerator.SetMarkersVisible(true);

        if (compassUI != null && gameManager != null)
            compassUI.SetActive(!gameManager.IsGamingMode);

        ApplyCurrentMode();

        IsInitialized = true;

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
        if (gameManager == null)
            return;

        IReadOnlyList<MarkerInfo> markers = GeneratedMarkers;

        if (markers == null)
            return;

        bool gamingMode = gameManager.IsGamingMode;

        foreach (MarkerInfo info in markers)
        {
            if (info == null)
                continue;

            bool unlocked = unlockedLandmarks.Contains(
                GetLandmarkId(info)
            );

            info.gameObject.SetActive(!gamingMode || unlocked);
        }
    }

    private bool IsManagedLandmark(MarkerInfo target)
    {
        if (target == null)
            return false;

        IReadOnlyList<MarkerInfo> markers = GeneratedMarkers;

        if (markers == null)
            return false;

        foreach (MarkerInfo info in markers)
        {
            if (info == target)
                return true;
        }

        return false;
    }

    // ========================================================
    // LANDMARK COUNT
    // ========================================================

    private void RefreshTotalLandmarkCount()
    {
        TotalLandmarkCount = 0;

        IReadOnlyList<MarkerInfo> markers = GeneratedMarkers;

        if (markers == null)
            return;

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

        //Debug.Log(
        //    $"LandmarkManager: {UnlockedCount}/{TotalLandmarkCount} landmarks unlocked."
        //);
    }

    private void RemoveInvalidSavedLandmarks()
    {
        IReadOnlyList<MarkerInfo> markers = GeneratedMarkers;

        if (markers == null)
            return;

        HashSet<string> validIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (MarkerInfo info in markers)
        {
            if (info == null)
                continue;

            string id = GetLandmarkId(info);

            if (!string.IsNullOrEmpty(id))
                validIds.Add(id);
        }

        int removed = unlockedLandmarks.RemoveWhere(
            id => !validIds.Contains(id)
        );

        if (removed > 0)
        {
            SaveUnlockedLandmarks();

            Debug.LogWarning(
                $"LandmarkManager: Removed {removed} invalid saved landmark IDs."
            );
        }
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

        if (!IsManagedLandmark(landmarkInfo))
        {
            Debug.LogWarning(
                $"LandmarkManager: Rejected unrelated marker '{landmarkInfo.name}'."
            );

            return false;
        }

        string id = GetLandmarkId(landmarkInfo);

        if (string.IsNullOrEmpty(id))
            return false;

        if (!unlockedLandmarks.Add(id))
        {
            return false;
        }

        SaveUnlockedLandmarks();

        landmarkInfo.gameObject.SetActive(true);

        Transform current = landmarkInfo.transform;

        while (current != null)
        {
            current = current.parent;
        }

        NotifyProgressChanged();

        return true;
    }

    public bool IsLandmarkUnlocked(MarkerInfo landmarkInfo)
    {
        if (!IsManagedLandmark(landmarkInfo))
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
                {
                    unlockedLandmarks.Add(id);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"LandmarkManager: Failed to load landmark progress: {ex.Message}"
            );
        }
    }

    public MarkerInfo GetRandomLandmark()
    {
        IReadOnlyList<MarkerInfo> markers = GeneratedMarkers;

        if (markers == null)
            return null;

        List<MarkerInfo> candidates = new List<MarkerInfo>();

        HashSet<string> seenIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (MarkerInfo info in markers)
        {
            if (info == null)
                continue;

            string id = GetLandmarkId(info);

            if (string.IsNullOrEmpty(id) ||
                !seenIds.Add(id) ||
                unlockedLandmarks.Contains(id))
            {
                continue;
            }

            candidates.Add(info);
        }

        if (candidates.Count == 0)
            return null;

        return candidates[UnityEngine.Random.Range(0, candidates.Count)];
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

        //Debug.Log("LandmarkManager: Gaming progress reset.");
    }
}
