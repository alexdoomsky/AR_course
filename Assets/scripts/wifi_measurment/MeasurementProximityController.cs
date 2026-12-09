using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class MeasurementProximityController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RoomScanController scanController;
    [SerializeField] private MeasurementPointGenerator pointGenerator;
    [SerializeField] private WifiSignalMeasurementController measurementController;
    [SerializeField] private Camera arCamera;
    [Tooltip("Optional. Pauses measuring while AR tracking is being recovered.")]
    [SerializeField] private ArTrackingGuard trackingGuard;

    [Header("Proximity")]
    [SerializeField, Min(0.05f)] private float detectionRadius = 0.4f;
    [SerializeField, Min(0.02f)] private float searchInterval = 0.1f;

    [Header("Progress")]
    [SerializeField, Range(1, 100)] private int completionThreshold = 80;

    private Coroutine measurementRoutine;

    private void Awake()
    {
        if (arCamera == null)
            arCamera = Camera.main;

        if (scanController == null ||
            pointGenerator == null ||
            measurementController == null ||
            arCamera == null)
        {
            Debug.LogError(
                "MeasurementProximityController has missing references.",
                this
            );

            enabled = false;
        }
    }

    private void OnEnable()
    {
        if (scanController != null)
            scanController.StateChanged += OnStateChanged;
    }

    private void Start()
    {
        if (scanController != null)
            OnStateChanged(scanController.CurrentState);
    }

    private void OnDisable()
    {
        if (scanController != null)
            scanController.StateChanged -= OnStateChanged;

        StopMeasurementRoutine();
    }

    private void OnStateChanged(RoomScanState state)
    {
        if (state == RoomScanState.SignalMeasuring)
        {
            StartMeasurementRoutine();
        }
        else
        {
            StopMeasurementRoutine();
        }
    }

    private void StartMeasurementRoutine()
    {
        if (measurementRoutine != null)
            return;

        measurementRoutine = StartCoroutine(
            MeasurementLoop()
        );
    }

    private void StopMeasurementRoutine()
    {
        if (measurementRoutine == null)
            return;

        StopCoroutine(measurementRoutine);
        measurementRoutine = null;

        ResetMeasuringMarkers();
    }

    private IEnumerator MeasurementLoop()
    {
        while (scanController.CurrentState ==
            RoomScanState.SignalMeasuring)
        {
            if (trackingGuard != null &&
                !trackingGuard.IsMeasurementAllowed)
            {
                yield return new WaitForSecondsRealtime(searchInterval);
                continue;
            }

            MeasurementPointMarker marker =
            FindNearestAvailableMarker();

            if (marker == null)
            {
                UpdateProgress();
                yield return new WaitForSecondsRealtime(searchInterval);
                continue;
            }

            marker.SetState(MeasurementPointState.Measuring);

            bool completed = false;
            bool success = false;

            int averageRssi = 0;
            int validSamples = 0;
            string error = null;

            yield return StartCoroutine(
                measurementController.Measure(
                    (result, average, samples, message) =>
                    {
                        success = result;
                        averageRssi = average;
                        validSamples = samples;
                        error = message;
                        completed = true;
                    }
                )
            );

            // Tracking was lost while measuring: discard the result.
            if (trackingGuard != null &&
                !trackingGuard.IsMeasurementAllowed)
            {
                marker.SetState(MeasurementPointState.NotMeasured);
                continue;
            }

            if (!completed)
            {
                marker.SetState(MeasurementPointState.NotMeasured);
                continue;
            }

            if (success)
            {
                marker.SetMeasurementResult(
                    averageRssi,
                    validSamples
                );

                Debug.Log(
                    $"Measurement completed: {averageRssi} dBm ({validSamples} samples)",
                          marker
                );
            }
            else
            {
                marker.SetInvalid();

                Debug.LogWarning(
                    $"Measurement failed: {error}",
                    marker
                );
            }

            UpdateProgress();
        }

        measurementRoutine = null;
    }

    private MeasurementPointMarker FindNearestAvailableMarker()
    {
        IReadOnlyList<MeasurementPointMarker> markers =
        pointGenerator.GeneratedMarkers;

        MeasurementPointMarker nearestMarker = null;

        float nearestDistance = detectionRadius;

        Vector3 cameraPosition = arCamera.transform.position;

        foreach (MeasurementPointMarker marker in markers)
        {
            if (marker == null)
                continue;

            if (marker.CurrentState !=
                MeasurementPointState.NotMeasured)
                continue;

            float distance = Vector3.Distance(
                cameraPosition,
                marker.transform.position
            );

            if (distance > nearestDistance)
                continue;

            nearestDistance = distance;
            nearestMarker = marker;
        }

        return nearestMarker;
    }

    private void UpdateProgress()
    {
        IReadOnlyList<MeasurementPointMarker> markers =
        pointGenerator.GeneratedMarkers;

        int totalCount = markers.Count;
        int measuredCount = 0;

        foreach (MeasurementPointMarker marker in markers)
        {
            if (marker == null)
                continue;

            if (marker.CurrentState ==
                MeasurementPointState.Measured)
            {
                measuredCount++;
            }
        }

        scanController.UpdateSignalMeasurementProgress(
            measuredCount,
            totalCount,
            completionThreshold
        );
    }

    private void ResetMeasuringMarkers()
    {
        IReadOnlyList<MeasurementPointMarker> markers =
        pointGenerator.GeneratedMarkers;

        foreach (MeasurementPointMarker marker in markers)
        {
            if (marker == null)
                continue;

            if (marker.CurrentState ==
                MeasurementPointState.Measuring)
            {
                marker.SetState(
                    MeasurementPointState.NotMeasured
                );
            }
        }
    }
}
