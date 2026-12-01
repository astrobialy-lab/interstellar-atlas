using UnityEngine;

[RequireComponent(typeof(SpriteRenderer))]
public class DistanceBasedSprite : MonoBehaviour
{
    [Header("Player")]
    [SerializeField]
    private Transform playerCamera;

    [Header("Sprites")]
    [SerializeField]
    private Sprite closeSprite;

    [SerializeField]
    private Sprite midSprite;

    [SerializeField]
    private Sprite farSprite;

    [Header("Distance Thresholds")]
    [SerializeField]
    private float closeDistance = 100f;

    [SerializeField]
    private float midDistance = 500f;

    private SpriteRenderer spriteRenderer;
    private int currentStage = -1;

    public void SetPlayerCamera(Transform cameraTransform)
    {
        playerCamera = cameraTransform;
    }

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
    }

    private void LateUpdate()
    {
        if (playerCamera == null)
        {
            Camera mainCamera = Camera.main;

            if (mainCamera == null)
                return;

            playerCamera = mainCamera.transform;
        }

        float sqrDistance =
            (playerCamera.position - transform.position).sqrMagnitude;

        int newStage;

        if (sqrDistance < closeDistance * closeDistance)
            newStage = 0;
        else if (sqrDistance < midDistance * midDistance)
            newStage = 1;
        else
            newStage = 2;

        // Only update the sprite when the stage changes.
        if (newStage == currentStage)
            return;

        currentStage = newStage;

        switch (currentStage)
        {
            case 0:
                spriteRenderer.sprite = closeSprite;
                break;

            case 1:
                spriteRenderer.sprite = midSprite;
                break;

            case 2:
                spriteRenderer.sprite = farSprite;
                break;
        }
    }
}