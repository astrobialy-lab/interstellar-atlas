using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class MarkerPopup : MonoBehaviour
{
    [Header("Main Menu")]
    public MenuController menuController;

    [Header("Text References")]
    public TMP_Text titleText;
    public TMP_Text shortText;
    public TMP_Text paragraphText;

    private Button closeButton;

    private void Awake()
    {
        Transform closeTransform = transform.Find("Panel/Close");

        if (closeTransform == null)
        {
            Debug.LogWarning(
                "MarkerPopup: Could not find Close button at 'Panel/Close'.", this);
            return;
        }

        closeButton = closeTransform.GetComponent<Button>();

        if (closeButton == null)
        {
            Debug.LogWarning(
                "MarkerPopup: 'Panel/Close' does not have a Button component.", this);
            return;
        }

        closeButton.onClick.AddListener(Hide);
    }

    private void Start()
    {
        gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (closeButton != null)
            closeButton.onClick.RemoveListener(Hide);
    }

    public void Show(MarkerInfo info)
    {
        if (info == null)
            return;

        gameObject.SetActive(true);

        if (menuController != null)
            menuController.SetPlayerControlsEnabled(false);

        if (titleText != null)
            titleText.text = info.objectName;

        if (shortText != null)
            shortText.text = info.shortDescription;

        if (paragraphText != null)
            paragraphText.text = info.paragraphDescription;

        Canvas.ForceUpdateCanvases();
    }

    public void Hide()
    {
        gameObject.SetActive(false);

        if (menuController != null)
            menuController.SetPlayerControlsEnabled(true);
    }
}
