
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
        yield return null;

        markerGenerator.SetMarkersVisible(true);

        compassUI.SetActive(!gameManager.IsGamingMode);

        ApplyCurrentMode();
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
        markerGenerator.SetMarkersVisible(true);
        compassUI.SetActive(false);
        ApplyCurrentMode();
    }

    private void HandleExitedGamingMode()
    {
        markerGenerator.SetMarkersVisible(false);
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

    public void ResetProgress()
    {
        unlockedLandmarks.Clear();

        PlayerPrefs.DeleteKey(UnlockedLandmarksKey);
        PlayerPrefs.Save();

        // Ensure the markers parent is active.
        if (markerGenerator != null)
            markerGenerator.SetMarkersVisible(true);

        // Update visibility according to the current game mode.
        ApplyCurrentMode();

        Debug.Log("LandmarkManager: Gaming progress reset.");
    }
}
