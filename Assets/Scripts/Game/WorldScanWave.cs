
using UnityEngine;
using UnityEngine.InputSystem;

public class WorldScanWave : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform scanOrigin;
    [SerializeField] private Transform waveSphere;
    [SerializeField] private Renderer waveRenderer;

    [Header("Scan Settings")]
    [SerializeField] private float maxRangePc = 100f;
    [SerializeField] private float duration = 3f;

    [Header("Appearance")]
    [SerializeField] private float maxOpacity = 0.08f;
    [SerializeField] private float fadeInEnd = 0.05f;
    [SerializeField] private float fadeOutStart = 0.85f;

    private static readonly int TintId =
        Shader.PropertyToID("_Tint");

    private MaterialPropertyBlock propertyBlock;

    private float elapsed;

    public bool IsScanning { get; private set; }
    public float CurrentRadius { get; private set; }
    public float MaxRange => maxRangePc;

    private void Awake()
    {
        if (scanOrigin == null ||
            waveSphere == null ||
            waveRenderer == null)
        {
            Debug.LogError("WorldScanWave: Missing references.", this);
            enabled = false;
            return;
        }

        propertyBlock = new MaterialPropertyBlock();

        waveSphere.gameObject.SetActive(false);
    }

    private void Update()
    {
        // Start a scan with left mouse click.
        if (!IsScanning &&
            Mouse.current != null &&
            Mouse.current.leftButton.wasPressedThisFrame)
        {
            StartScan();
        }

        if (!IsScanning)
            return;

        elapsed += Time.deltaTime;

        float progress = Mathf.Clamp01(
            elapsed / Mathf.Max(duration, 0.01f)
        );

        CurrentRadius = maxRangePc * progress;

        // Unity's built-in sphere has a radius of 0.5 units.
        waveSphere.localScale =
            Vector3.one * (CurrentRadius * 2f);

        // Fade in at the beginning.
        float fadeIn = Mathf.SmoothStep(
            0f, 1f,
            Mathf.InverseLerp(0f, fadeInEnd, progress)
        );

        // Fade out near the end.
        float fadeOut = 1f - Mathf.SmoothStep(
            0f, 1f,
            Mathf.InverseLerp(fadeOutStart, 1f, progress)
        );

        SetOpacity(maxOpacity * fadeIn * fadeOut);

        if (progress >= 1f)
        {
            IsScanning = false;
            waveSphere.gameObject.SetActive(false);
        }
    }

    public void StartScan()
    {
        if (scanOrigin == null || IsScanning)
            return;

        // Snapshot the player's position.
        transform.position = scanOrigin.position;
        transform.rotation = Quaternion.identity;

        elapsed = 0f;
        CurrentRadius = 0f;

        waveSphere.localPosition = Vector3.zero;
        waveSphere.localScale = Vector3.one * 0.001f;

        SetOpacity(0f);

        waveSphere.gameObject.SetActive(true);
        IsScanning = true;
    }

    private void SetOpacity(float opacity)
    {
        waveRenderer.GetPropertyBlock(propertyBlock);

        Color tint = Color.white;
        tint.a = opacity;

        propertyBlock.SetColor(TintId, tint);
        waveRenderer.SetPropertyBlock(propertyBlock);
    }
}
