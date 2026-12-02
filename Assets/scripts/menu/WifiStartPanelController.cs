
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.Android;

public class WifiStartPanelController : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private TMP_Text wifiNameText;
    [SerializeField] private TMP_Text connectionStatusText;
    [SerializeField] private Button continueButton;

    [Header("Status Colors")]
    [SerializeField] private Color connectedColor = Color.green;
    [SerializeField] private Color disconnectedColor = Color.red;
    [SerializeField] private Color unknownColor = Color.yellow;

    [Header("Editor Settings")]
    [SerializeField] private bool allowContinueInEditor = true;

    private bool permissionRequestInProgress;

    private void OnEnable()
    {
        RefreshWifiInfo();

        #if UNITY_ANDROID && !UNITY_EDITOR
        RequestLocationPermission();
        #endif
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus)
        {
            RefreshWifiInfo();
        }
    }

    private void RequestLocationPermission()
    {
        if (Permission.HasUserAuthorizedPermission(
            Permission.FineLocation))
        {
            RefreshWifiInfo();
            return;
        }

        if (permissionRequestInProgress)
            return;

        permissionRequestInProgress = true;

        PermissionCallbacks callbacks = new PermissionCallbacks();

        callbacks.PermissionGranted += OnPermissionGranted;
        callbacks.PermissionDenied += OnPermissionDenied;
        callbacks.PermissionDeniedAndDontAskAgain += OnPermissionDenied;

        Permission.RequestUserPermission(
            Permission.FineLocation,
            callbacks
        );
    }

    private void OnPermissionGranted(string permissionName)
    {
        permissionRequestInProgress = false;
        RefreshWifiInfo();
    }

    private void OnPermissionDenied(string permissionName)
    {
        permissionRequestInProgress = false;
        RefreshWifiInfo();
    }

    public void RefreshWifiInfo()
    {
        #if UNITY_EDITOR
        wifiNameText.text = "Проверка доступна на Android";
        SetStatus(
            "Тестовый режим",
            unknownColor,
            allowContinueInEditor
        );
        return;
        #elif UNITY_ANDROID
        bool isConnected = IsWifiConnected();

        if (isConnected)
        {
            SetStatus(
                "Подключено",
                connectedColor,
                true
            );

            if (Permission.HasUserAuthorizedPermission(
                Permission.FineLocation))
            {
                string ssid = GetWifiSSID();

                wifiNameText.text = string.IsNullOrEmpty(ssid)
                ? "Имя сети недоступно"
                : ssid;
            }
            else
            {
                wifiNameText.text = "Нет разрешения на чтение имени сети";
            }
        }
        else
        {
            wifiNameText.text = "Нет подключённой сети";
            SetStatus(
                "Не подключено",
                disconnectedColor,
                false
            );
        }
        #else
        wifiNameText.text = "Проверка доступна на Android";
        SetStatus(
            "Платформа не поддерживается",
            unknownColor,
            false
        );
        #endif
    }

    #if UNITY_ANDROID && !UNITY_EDITOR


    private bool IsWifiConnected()
    {
        try
        {
            using (AndroidJavaObject activity =
            new AndroidJavaClass("com.unity3d.player.UnityPlayer")
            .GetStatic<AndroidJavaObject>("currentActivity"))
            {
                using (AndroidJavaObject connectivityManager =
                activity.Call<AndroidJavaObject>(
                    "getSystemService",
                    "connectivity"))
                {
                    using (AndroidJavaObject networks =
                    connectivityManager.Call<AndroidJavaObject>(
                        "getAllNetworks"))
                    {
                        int count = networks.Call<int>("length");

                        for (int i = 0; i < count; i++)
                        {
                            using (AndroidJavaObject network =
                            networks.Call<AndroidJavaObject>(
                                "get",
                                i))
                            {
                                using (AndroidJavaObject capabilities =
                                connectivityManager.Call<AndroidJavaObject>(
                                    "getNetworkCapabilities",
                                    network))
                                {
                                    if (capabilities == null)
                                        continue;

                                    // TRANSPORT_WIFI = 1
                                    if (capabilities.Call<bool>(
                                        "hasTransport",
                                        1))
                                    {
                                        return true;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
        catch (System.Exception exception)
        {
            Debug.LogError(
                "Ошибка проверки Wi-Fi: " + exception.Message
            );
        }

        return false;
    }


    private string GetWifiSSID()
    {
        try
        {
            using (AndroidJavaObject activity =
            new AndroidJavaClass("com.unity3d.player.UnityPlayer")
            .GetStatic<AndroidJavaObject>("currentActivity"))
            {
                using (AndroidJavaObject wifiManager =
                activity.Call<AndroidJavaObject>(
                    "getSystemService",
                    "wifi"))
                {
                    using (AndroidJavaObject wifiInfo =
                    wifiManager.Call<AndroidJavaObject>(
                        "getConnectionInfo"))
                    {
                        string ssid = wifiInfo.Call<string>("getSSID");

                        if (string.IsNullOrEmpty(ssid) ||
                            ssid == "<unknown ssid>")
                        {
                            return null;
                        }

                        // Android обычно возвращает SSID в кавычках.
                        return ssid.Trim('"');
                    }
                }
            }
        }
        catch (System.Exception exception)
        {
            Debug.LogError(
                "Ошибка получения SSID: " + exception.Message
            );

            return null;
        }
    }

    #endif

    private void SetStatus(
        string status,
        Color color,
        bool canContinue)
    {
        connectionStatusText.text = status;
        connectionStatusText.color = color;

        if (continueButton != null)
        {
            continueButton.interactable = canContinue;
        }
    }

    public void OpenWifiSettings()
    {
        #if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (AndroidJavaObject activity =
            new AndroidJavaClass("com.unity3d.player.UnityPlayer")
            .GetStatic<AndroidJavaObject>("currentActivity"))
            {
                using (AndroidJavaObject intent =
                new AndroidJavaObject(
                    "android.content.Intent",
                    "android.settings.panel.action.WIFI"))
                {
                    activity.Call("startActivity", intent);
                }
            }
        }
        catch (System.Exception exception)
        {
            Debug.LogWarning(
                "Не удалось открыть панель Wi-Fi: " +
                exception.Message
            );

            OpenFallbackWifiSettings();
        }
        #endif
    }

    #if UNITY_ANDROID && !UNITY_EDITOR

    private void OpenFallbackWifiSettings()
    {
        try
        {
            using (AndroidJavaObject activity =
            new AndroidJavaClass("com.unity3d.player.UnityPlayer")
            .GetStatic<AndroidJavaObject>("currentActivity"))
            {
                using (AndroidJavaObject intent =
                new AndroidJavaObject(
                    "android.content.Intent",
                    "android.settings.WIFI_SETTINGS"))
                {
                    activity.Call("startActivity", intent);
                }
            }
        }
        catch (System.Exception exception)
        {
            Debug.LogError(
                "Не удалось открыть настройки Wi-Fi: " +
                exception.Message
            );
        }
    }

    #endif
}
