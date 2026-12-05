using System;
using System.Collections;
using UnityEngine;

public class WifiSignalMeasurementController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private WifiRssiProvider rssiProvider;

    [Header("Measurement")]
    [SerializeField, Min(1)] private int sampleCount = 5;
    [SerializeField, Min(0f)] private float sampleInterval = 0.2f;
    [SerializeField, Min(1)] private int minimumValidSamples = 3;

    public int SampleCount => sampleCount;
    public float SampleInterval => sampleInterval;

    public IEnumerator Measure(
        Action<bool, int, int, string> onCompleted)
    {
        if (rssiProvider == null)
        {
            onCompleted?.Invoke(
                false,
                0,
                0,
                "WifiRssiProvider is not assigned."
            );

            yield break;
        }

        if (!rssiProvider.HasPermission)
        {
            onCompleted?.Invoke(
                false,
                0,
                0,
                "Location permission is not granted."
            );

            yield break;
        }

        int totalRssi = 0;
        int validSamples = 0;

        string lastError = null;

        for (int i = 0; i < sampleCount; i++)
        {
            if (rssiProvider.TryGetRssi(
                out int currentRssi,
                out string error))
            {
                totalRssi += currentRssi;
                validSamples++;
            }
            else
            {
                lastError = error;
            }

            if (i < sampleCount - 1 && sampleInterval > 0f)
                yield return new WaitForSecondsRealtime(sampleInterval);
        }

        if (validSamples < minimumValidSamples)
        {
            onCompleted?.Invoke(
                false,
                0,
                validSamples,
                $"Not enough valid RSSI samples: {validSamples}/{sampleCount}. {lastError}"
            );

            yield break;
        }

        int averageRssi = Mathf.RoundToInt(
            (float)totalRssi / validSamples
        );

        onCompleted?.Invoke(
            true,
            averageRssi,
            validSamples,
            null
        );
    }
}
