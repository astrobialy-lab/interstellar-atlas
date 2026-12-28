using TMPro;
using UnityEngine;
using UnityEngine.XR.Management;

[DisallowMultipleComponent]
public class CanvasModeSwitcher : MonoBehaviour
{
    public enum VRCanvasMode
    {
        WorldSpace,
        ScreenSpaceCamera
    }

    [Header("VR Settings")]
    [SerializeField] private VRCanvasMode vrCanvasMode = VRCanvasMode.WorldSpace;

    [Range(0.1f, 1f)]
    [SerializeField] private float vrScale = 0.4f;

    private Canvas canvas;
    private bool isVR;
    private bool initialized;

    private const float WorldSpaceDistance = 5f;
    private const float WorldSpaceScale = WorldSpaceDistance / 500f;

    private void Start()
    {
        canvas = GetComponent<Canvas>();

        isVR = XRGeneralSettings.Instance != null &&
               XRGeneralSettings.Instance.Manager != null &&
               XRGeneralSettings.Instance.Manager.activeLoader != null;

        if (isVR)
        {
            canvas.worldCamera = Camera.main;

            if (vrCanvasMode == VRCanvasMode.WorldSpace)
            {
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.transform.localScale = Vector3.one * WorldSpaceScale;

                RectTransform rectTransform = canvas.GetComponent<RectTransform>();
                rectTransform.sizeDelta = new Vector2(950f, 520f);

                PositionInFrontOfPlayer();
            }
            else
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.planeDistance = WorldSpaceDistance;

                for (int i = 0; i < transform.childCount; i++)
                {
                    Transform child = transform.GetChild(i);
                    child.localScale *= vrScale;
                }
            }
        }
        else
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        }

        initialized = true;
        RefreshCanvas();
    }

    private void OnEnable()
    {
        if (!initialized)
            return;

        if (isVR && vrCanvasMode == VRCanvasMode.WorldSpace)
            PositionInFrontOfPlayer();

        RefreshCanvas();
    }

    private void PositionInFrontOfPlayer()
    {
        Camera cam = canvas.worldCamera;

        if (cam == null)
        {
            cam = Camera.main;
            canvas.worldCamera = cam;
        }

        if (cam == null)
        {
            Debug.LogWarning("CanvasModeSwitcher: No camera assigned.", this);
            return;
        }

        canvas.transform.position =
            cam.transform.position + cam.transform.forward * WorldSpaceDistance;

        canvas.transform.rotation = cam.transform.rotation;
    }

    private void RefreshCanvas()
    {
        Canvas.ForceUpdateCanvases();

        TMP_Text[] texts = GetComponentsInChildren<TMP_Text>(true);

        foreach (TMP_Text text in texts)
            text.ForceMeshUpdate(true, true);

        Canvas.ForceUpdateCanvases();
    }
}