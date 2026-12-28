using System.Collections;
using UnityEngine;

public class SplashScreen : MonoBehaviour
{
    [Header("Settings")]
    [SerializeField] private float splashDuration = 3.0f;

    [Header("References")]
    [SerializeField] private MenuController menuController;

    private bool controlsLocked;

    private void Start()
    {
        // MenuController is optional.
        if (menuController == null)
            menuController = FindAnyObjectByType<MenuController>();

        if (menuController != null)
        {
            menuController.SetExternalPopupMode(true);
            controlsLocked = true;
        }

        StartCoroutine(SplashRoutine());
    }

    private IEnumerator SplashRoutine()
    {
        yield return new WaitForSecondsRealtime(splashDuration);

        Destroy(gameObject);
    }

    private void OnDisable()
    {
        ReleaseControls();
    }

    private void ReleaseControls()
    {
        if (!controlsLocked)
            return;

        if (menuController != null)
            menuController.SetExternalPopupMode(false);

        controlsLocked = false;
    }
}