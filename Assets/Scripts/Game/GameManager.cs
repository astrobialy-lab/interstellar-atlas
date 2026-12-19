
using System;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    private const string GamingModeKey = "GamingMode";

    public bool IsGamingMode { get; private set; }

    public event Action<bool> OnGamingModeChanged;
    public event Action OnEnteredGamingMode;
    public event Action OnExitedGamingMode;

    private void Awake()
    {
        IsGamingMode = PlayerPrefs.GetInt(GamingModeKey, 0) == 1;
    }

    public void SetGamingMode(bool enabled)
    {
        if (IsGamingMode == enabled)
            return;

        IsGamingMode = enabled;

        PlayerPrefs.SetInt(GamingModeKey, enabled ? 1 : 0);
        PlayerPrefs.Save();

        // Notify general listeners.
        OnGamingModeChanged?.Invoke(enabled);

        // Notify mode-specific listeners.
        if (enabled)
            OnEnteredGamingMode?.Invoke();
        else
            OnExitedGamingMode?.Invoke();

        //Debug.Log($"Gaming Mode: {(enabled ? "Enabled" : "Disabled")}");
    }
}
