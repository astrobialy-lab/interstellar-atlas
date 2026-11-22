using System.IO;
using UnityEngine;

public static class DataPath
{
    public static readonly string Root = Resolve();

    public static string Resolve()
    {
#if UNITY_EDITOR
        return Path.GetFullPath(
            Path.Combine(Application.dataPath, "..", "Data")
        );
#elif UNITY_ANDROID && !UNITY_EDITOR
        // DataInstaller extracts the Store-delivered TAR files into this
        // directory before the main simulation scene is loaded.
        return Path.Combine(GetApplicationObbDirectory(), "Data");
#elif UNITY_STANDALONE_OSX || UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX
        return Application.streamingAssetsPath;
#else
        return Path.Combine(Application.persistentDataPath, "Data");
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private static string GetApplicationObbDirectory()
    {
        using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
        using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
        using (AndroidJavaObject obbDirectory = activity.Call<AndroidJavaObject>("getObbDir"))
        {
            if (obbDirectory == null)
                throw new IOException("Android Context.getObbDir() returned null.");

            string path = obbDirectory.Call<string>("getAbsolutePath");
            if (string.IsNullOrEmpty(path))
                throw new IOException("Android Context.getObbDir() returned an empty path.");

            return path;
        }
    }
#endif
}
