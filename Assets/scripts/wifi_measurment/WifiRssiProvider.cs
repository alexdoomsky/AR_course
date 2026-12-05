using UnityEngine;

#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

public class WifiRssiProvider : MonoBehaviour
{
    private const int InvalidRssi = -127;

    public bool IsSupported =>
    Application.platform == RuntimePlatform.Android;

    public bool HasPermission
    {
        get
        {
            #if UNITY_ANDROID && !UNITY_EDITOR
            return Permission.HasUserAuthorizedPermission(
                Permission.FineLocation
            );
            #else
            return false;
            #endif
        }
    }

    public void RequestPermission()
    {
        #if UNITY_ANDROID && !UNITY_EDITOR
        if (!HasPermission)
        {
            Permission.RequestUserPermission(
                Permission.FineLocation
            );
        }
        #else
        Debug.LogWarning(
            "Wi-Fi RSSI is available only on Android.",
            this
        );
        #endif
    }

    public bool TryGetRssi(
        out int rssi,
        out string error)
    {
        rssi = InvalidRssi;
        error = null;

        if (!IsSupported)
        {
            error = "Wi-Fi RSSI is available only on Android.";
            return false;
        }

        #if UNITY_ANDROID && !UNITY_EDITOR

        if (!HasPermission)
        {
            error = "Location permission has not been granted.";
            return false;
        }

        try
        {
            using (AndroidJavaClass unityPlayer =
            new AndroidJavaClass(
                "com.unity3d.player.UnityPlayer"))
            {
                using (AndroidJavaObject activity =
                unityPlayer.GetStatic<AndroidJavaObject>(
                    "currentActivity"))
                {
                    using (AndroidJavaObject wifiManager =
                    activity.Call<AndroidJavaObject>(
                        "getSystemService",
                        "wifi"))
                    {
                        if (wifiManager == null)
                        {
                            error = "WifiManager is unavailable.";
                            return false;
                        }

                        using (AndroidJavaObject wifiInfo =
                        wifiManager.Call<AndroidJavaObject>(
                            "getConnectionInfo"))
                        {
                            if (wifiInfo == null)
                            {
                                error = "Wi-Fi connection information is unavailable.";
                                return false;
                            }

                            int value =
                            wifiInfo.Call<int>("getRssi");

                            if (value <= InvalidRssi || value > 0)
                            {
                                error = $"Invalid RSSI value: {value}";
                                return false;
                            }

                            rssi = value;
                            return true;
                        }
                    }
                }
            }
        }
        catch (System.Exception exception)
        {
            error = exception.Message;

            Debug.LogError(
                $"Failed to read Wi-Fi RSSI: {exception}",
                this
            );

            return false;
        }

        #else
        error = "Android implementation is not available in this build.";
        return false;
        #endif
    }

    public void LogCurrentRssi()
    {
        if (TryGetRssi(out int rssi, out string error))
        {
            Debug.Log($"Current Wi-Fi RSSI: {rssi} dBm", this);
        }
        else
        {
            Debug.LogWarning(
                $"Failed to read Wi-Fi RSSI: {error}",
                this
            );
        }
    }
}
