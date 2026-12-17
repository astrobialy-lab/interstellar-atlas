
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public class FirstControlsPopup : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Canvas popupCanvas;
    [SerializeField] private Toggle dontShowAgainToggle;
    [SerializeField] private Button closeButton;
    [SerializeField] private MenuController menuController;

    [Header("Settings")]
    [SerializeField, Min(0f)] private float displayDelay = 3f;

    private const string PreferenceKey = "ControlsPopup_DontShowAgain";

    private Coroutine displayCoroutine;

    public bool IsOpen =>
        popupCanvas != null && popupCanvas.enabled;

    private void Awake()
    {
        if (popupCanvas == null)
        {
            Debug.LogError(
                "ControlsPopup: Popup Canvas is not assigned.", this);

            enabled = false;
            return;
        }

        popupCanvas.enabled = false;
    }

    private void OnEnable()
    {
        if (closeButton != null)
            closeButton.onClick.AddListener(ClosePopup);
    }

    private void Start()
    {
        if (PlayerPrefs.GetInt(PreferenceKey, 0) == 1)
            return;

        displayCoroutine = StartCoroutine(ShowAfterDelay());
    }

    private IEnumerator ShowAfterDelay()
    {
        yield return new WaitForSecondsRealtime(displayDelay);

        displayCoroutine = null;

        ShowPopup();
    }

    public void ShowPopup()
    {
        if (IsOpen)
            return;

        if (dontShowAgainToggle != null)
            dontShowAgainToggle.isOn = false;

        popupCanvas.enabled = true;

        if (menuController != null)
            menuController.SetExternalPopupMode(true);
    }

    public void ClosePopup()
    {
        if (!IsOpen)
            return;

        if (dontShowAgainToggle != null &&
            dontShowAgainToggle.isOn)
        {
            PlayerPrefs.SetInt(PreferenceKey, 1);
            PlayerPrefs.Save();
        }

        popupCanvas.enabled = false;

        if (menuController != null)
            menuController.SetExternalPopupMode(false);
    }

    public void TogglePopup()
    {
        if (IsOpen)
            ClosePopup();
        else
            ShowPopup();
    }

    private void OnDisable()
    {
        if (closeButton != null)
            closeButton.onClick.RemoveListener(ClosePopup);

        if (displayCoroutine != null)
        {
            StopCoroutine(displayCoroutine);
            displayCoroutine = null;
        }
    }
}
