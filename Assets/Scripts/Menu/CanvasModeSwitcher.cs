using UnityEngine;
using UnityEngine.XR.Management;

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
    private float WorldSpaceScale => WorldSpaceDistance / 500f;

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

                canvas.GetComponent<RectTransform>().sizeDelta =
                    new Vector2(950f, 520f);

                PositionInFrontOfPlayer();
            }
            else
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.planeDistance = WorldSpaceDistance;

                // Scale every direct child of the Canvas.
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
    }

    private void OnEnable()
    {
        if (initialized && isVR &&
            vrCanvasMode == VRCanvasMode.WorldSpace)
        {
            PositionInFrontOfPlayer();
        }
    }

    private void PositionInFrontOfPlayer()
    {
        Camera cam = canvas.worldCamera;

        if (cam == null)
        {
            Debug.LogWarning("CanvasModeSwitcher: No camera assigned.");
            return;
        }

        canvas.transform.position =
            cam.transform.position + cam.transform.forward * WorldSpaceDistance;

        canvas.transform.rotation = cam.transform.rotation;
    }
}