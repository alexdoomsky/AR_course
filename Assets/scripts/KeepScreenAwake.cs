
using UnityEngine;

public class KeepScreenAwake : MonoBehaviour
{
    private void Awake()
    {
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
    }

    private void OnApplicationPause(bool paused)
    {
        Screen.sleepTimeout = paused
        ? SleepTimeout.SystemSetting
        : SleepTimeout.NeverSleep;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        Screen.sleepTimeout = hasFocus
        ? SleepTimeout.NeverSleep
        : SleepTimeout.SystemSetting;
    }
}
