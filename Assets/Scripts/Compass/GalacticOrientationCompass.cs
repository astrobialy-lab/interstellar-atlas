using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class GalacticOrientationCompass : MonoBehaviour
{
    [Header("References")]
    [Tooltip("XR Main Camera or PC Main Camera.")]
    public Transform viewerCamera;

    [Tooltip("Panel containing the compass UI.")]
    public RectTransform uiPanel;

    [Header("HUD Placement")]
    [Range(0f, 1f)]
    public float viewportX = 0.5f;

    [Range(0f, 1f)]
    public float viewportY = 0.5f;

    public Vector2 positionOffset = Vector2.zero;

    [Header("Compass Size")]
    public float compassScale = 1f;
    public float axisLength = 55f;
    public float axisWidth = 4f;

    [Header("Axis Labels")]
    public float labelFontSize = 24f;
    public float labelOffset = 15f;
    public Vector2 labelBoxSize = new Vector2(50f, 40f);

    [Header("Axis Colors")]
    public Color galacticXColor =
        new Color(1f, 0.2f, 0.2f, 1f);

    public Color galacticYColor =
        new Color(0.2f, 1f, 0.3f, 1f);

    public Color galacticZColor =
        new Color(0.25f, 0.55f, 1f, 1f);

    [Header("Projection")]
    [Tooltip("Hide an axis when its 2D projection is almost zero.")]
    [Range(0.001f, 0.1f)]
    public float projectionThreshold = 0.05f;

    private readonly List<Image> axisImages =
        new List<Image>();

    private readonly List<RectTransform> axisRects =
        new List<RectTransform>();

    private readonly List<TextMeshProUGUI> axisLabels =
        new List<TextMeshProUGUI>();

    private readonly List<RectTransform> labelRects =
        new List<RectTransform>();

    // Galactic axes expressed in Unity world coordinates:
    //
    // +X Galactic = +X Unity
    // +Y Galactic = +Z Unity
    // +Z Galactic = +Y Unity
    private readonly Vector3[] axisDirections =
    {
        Vector3.right,
        Vector3.forward,
        Vector3.up
    };

    // 0-2 = axis lines
    // 3-5 = axis labels
    private readonly int[] drawOrder = { 0, 1, 2, 3, 4, 5 };
    private readonly float[] drawDepths = new float[6];

    private GameObject compassAnchor;
    private RectTransform compassRect;

    private Texture2D whiteTexture;
    private Sprite whiteSprite;

    private bool isBuilding;

    private void Awake()
    {
        ResolveReferences();
        BuildCompass();
    }

    private void OnEnable()
    {
        if (compassAnchor != null)
            compassAnchor.SetActive(true);
    }

    private void OnDisable()
    {
        if (compassAnchor != null)
            compassAnchor.SetActive(false);
    }

    private void OnDestroy()
    {
        ClearCompass();

        if (whiteSprite != null)
            Destroy(whiteSprite);

        if (whiteTexture != null)
            Destroy(whiteTexture);
    }

    private void LateUpdate()
    {
        ResolveReferences();

        if (viewerCamera == null || uiPanel == null)
        {
            if (compassAnchor != null)
                compassAnchor.SetActive(false);

            return;
        }

        if (compassAnchor == null || compassRect == null)
            BuildCompass();

        if (compassAnchor == null || compassRect == null)
            return;

        UpdateCompass();
    }

    [ContextMenu("Rebuild Compass")]
    public void RebuildCompass()
    {
        ClearCompass();
        BuildCompass();
    }

    private void ResolveReferences()
    {
        if (viewerCamera == null && Camera.main != null)
            viewerCamera = Camera.main.transform;

        if (uiPanel == null)
        {
            GameObject panelObject = GameObject.Find("Panel");

            if (panelObject != null)
                uiPanel = panelObject.GetComponent<RectTransform>();
        }
    }

    private void BuildCompass()
    {
        if (isBuilding || compassAnchor != null)
            return;

        ResolveReferences();

        if (viewerCamera == null || uiPanel == null)
            return;

        isBuilding = true;

        CreateWhiteSprite();

        compassAnchor = new GameObject(
            "Galactic Orientation Compass HUD",
            typeof(RectTransform)
        );

        compassAnchor.transform.SetParent(uiPanel, false);

        compassRect =
            compassAnchor.GetComponent<RectTransform>();

        compassRect.anchorMin = new Vector2(0.5f, 0.5f);
        compassRect.anchorMax = new Vector2(0.5f, 0.5f);
        compassRect.pivot = new Vector2(0.5f, 0.5f);
        compassRect.sizeDelta = Vector2.zero;
        compassRect.localScale = Vector3.one;

        axisImages.Clear();
        axisRects.Clear();
        axisLabels.Clear();
        labelRects.Clear();

        CreateAxis("Galactic X", "X", galacticXColor);
        CreateAxis("Galactic Y", "Y", galacticYColor);
        CreateAxis("Galactic Z", "Z", galacticZColor);

        ApplyCanvasDrawOrder();

        isBuilding = false;

        UpdateCompass();
    }

    private void CreateWhiteSprite()
    {
        if (whiteSprite != null)
            return;

        whiteTexture = new Texture2D(
            1, 1, TextureFormat.RGBA32, false
        );

        whiteTexture.name = "Compass White Pixel";
        whiteTexture.SetPixel(0, 0, Color.white);
        whiteTexture.Apply();

        whiteSprite = Sprite.Create(
            whiteTexture,
            new Rect(0, 0, 1, 1),
            new Vector2(0.5f, 0.5f),
            1f
        );
    }

    private void CreateAxis(
        string axisName,
        string labelText,
        Color color)
    {
        // Axis line.
        GameObject axisObject = new GameObject(
            axisName,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );

        axisObject.transform.SetParent(
            compassAnchor.transform, false
        );

        RectTransform rect =
            axisObject.GetComponent<RectTransform>();

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);

        Image image = axisObject.GetComponent<Image>();
        image.sprite = whiteSprite;
        image.color = color;
        image.raycastTarget = false;

        axisRects.Add(rect);
        axisImages.Add(image);

        // Axis label.
        GameObject labelObject = new GameObject(
            axisName + " Label",
            typeof(RectTransform),
            typeof(TextMeshProUGUI)
        );

        labelObject.transform.SetParent(
            compassAnchor.transform, false
        );

        RectTransform labelRect =
            labelObject.GetComponent<RectTransform>();

        labelRect.anchorMin = new Vector2(0.5f, 0.5f);
        labelRect.anchorMax = new Vector2(0.5f, 0.5f);
        labelRect.pivot = new Vector2(0.5f, 0.5f);
        labelRect.sizeDelta = labelBoxSize;

        TextMeshProUGUI label =
            labelObject.GetComponent<TextMeshProUGUI>();

        label.text = labelText;
        label.fontSize = labelFontSize;
        label.fontStyle = FontStyles.Bold;
        label.color = color;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;

        labelRects.Add(labelRect);
        axisLabels.Add(label);
    }

    private void UpdateCompass()
    {
        if (compassRect == null || viewerCamera == null)
            return;

        // Position relative to the UI Panel.
        Vector2 anchor = new Vector2(
            Mathf.Clamp01(viewportX),
            Mathf.Clamp01(viewportY)
        );

        compassRect.anchorMin = anchor;
        compassRect.anchorMax = anchor;
        compassRect.anchoredPosition = positionOffset;

        float scale = Mathf.Max(0f, compassScale);

        float currentAxisLength = axisLength * scale;
        float currentAxisWidth = axisWidth * scale;
        float currentLabelOffset = labelOffset * scale;

        for (int i = 0; i < axisDirections.Length; i++)
        {
            Image image = axisImages[i];
            RectTransform rect = axisRects[i];

            TextMeshProUGUI label = axisLabels[i];
            RectTransform labelRect = labelRects[i];

            if (image == null || rect == null ||
                label == null || labelRect == null)
            {
                continue;
            }

            // Transform Galactic axis into camera-local coordinates.
            Vector3 cameraAxis =
                viewerCamera.InverseTransformDirection(
                    axisDirections[i]
                );

            // Orthographic projection onto the camera's 2D plane.
            Vector2 projectedDirection = new Vector2(
                cameraAxis.x,
                cameraAxis.y
            );

            // Determine depth for rendering order.
            // Camera-local +Z points away from the camera.
            // Larger Z = farther away.
            drawDepths[i] =
                cameraAxis.z * currentAxisLength * 0.5f;

            drawDepths[i + 3] =
                cameraAxis.z * currentAxisLength;

            // Hide axes pointing almost directly toward/away
            // from the camera.
            if (projectedDirection.sqrMagnitude <
                projectionThreshold * projectionThreshold)
            {
                image.enabled = false;
                label.enabled = false;
                continue;
            }

            image.enabled = true;
            label.enabled = true;

            // IMPORTANT:
            // Do NOT normalize this vector.
            // Its magnitude represents the actual 2D
            // projection of a constant-length 3D axis.
            Vector2 delta =
                projectedDirection * currentAxisLength;

            float projectedLength = delta.magnitude;

            float angle =
                Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;

            // Position and rotate the axis line.
            rect.anchoredPosition = delta * 0.5f;

            rect.sizeDelta = new Vector2(
                projectedLength,
                currentAxisWidth
            );

            rect.localRotation =
                Quaternion.Euler(0f, 0f, angle);

            // Label position.
            Vector2 labelDirection =
                projectedDirection.normalized;

            labelRect.anchoredPosition =
                delta + labelDirection * currentLabelOffset;

            // Keep text upright.
            labelRect.localRotation = Quaternion.identity;

            labelRect.sizeDelta = labelBoxSize * scale;
            label.fontSize = labelFontSize * scale;
        }

        // Reorder all lines and labels according to depth.
        ApplyCanvasDrawOrder();
    }

    private void ApplyCanvasDrawOrder()
    {
        // Reset order.
        for (int i = 0; i < drawOrder.Length; i++)
            drawOrder[i] = i;

        // Sort farthest first, closest last.
        // Higher sibling index is rendered on top.
        for (int i = 0; i < drawOrder.Length - 1; i++)
        {
            for (int j = i + 1; j < drawOrder.Length; j++)
            {
                if (drawDepths[drawOrder[i]] <
                    drawDepths[drawOrder[j]])
                {
                    int temp = drawOrder[i];
                    drawOrder[i] = drawOrder[j];
                    drawOrder[j] = temp;
                }
            }
        }

        // Apply Canvas sibling order.
        for (int i = 0; i < drawOrder.Length; i++)
        {
            int index = drawOrder[i];

            RectTransform rect = index < 3
                ? axisRects[index]
                : labelRects[index - 3];

            rect.SetSiblingIndex(i);
        }
    }

    private void ClearCompass()
    {
        axisImages.Clear();
        axisRects.Clear();
        axisLabels.Clear();
        labelRects.Clear();

        if (compassAnchor != null)
        {
            if (Application.isPlaying)
                Destroy(compassAnchor);
            else
                DestroyImmediate(compassAnchor);
        }

        compassAnchor = null;
        compassRect = null;
    }
}