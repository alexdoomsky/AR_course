
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

[RequireComponent(typeof(ARPlaneManager))]
public class ARPlaneScanner : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private ARPlaneManager planeManager;
    [SerializeField] private RoomScanController scanController;
    [SerializeField] private RoomScanConfig config;
    [SerializeField] private Camera arCamera;

    private readonly HashSet<string> baselinePlaneIds = new();
    private readonly HashSet<string> hiddenPlaneIds = new();

    private RoomPlaneScanMode currentMode =
    RoomPlaneScanMode.None;

    private bool isCollecting;

    private void Awake()
    {
        if (planeManager == null)
            planeManager = GetComponent<ARPlaneManager>();

        if (arCamera == null)
            arCamera = Camera.main;

        if (planeManager == null)
        {
            Debug.LogError(
                "ARPlaneManager is not assigned or found!",
                this
            );

            enabled = false;
            return;
        }

        if (scanController == null)
        {
            Debug.LogError(
                "RoomScanController is not assigned!",
                this
            );

            enabled = false;
            return;
        }

        if (config == null)
        {
            Debug.LogError(
                "RoomScanConfig is not assigned!",
                this
            );

            enabled = false;
            return;
        }

        if (arCamera == null)
        {
            Debug.LogError(
                "AR Camera is not assigned and Camera.main was not found!",
                this
            );

            enabled = false;
        }
    }

    private void OnEnable()
    {
        if (scanController == null)
            return;

        scanController.StateChanged += OnStateChanged;
        scanController.ScanFinishRequested += OnScanFinishRequested;
    }

    private void Start()
    {
        if (scanController != null)
            OnStateChanged(scanController.CurrentState);
    }

    private void Update()
    {
        HideAllTrackableRenderers();
    }

    private void OnDisable()
    {
        if (scanController != null)
        {
            scanController.StateChanged -= OnStateChanged;
            scanController.ScanFinishRequested -= OnScanFinishRequested;
        }

        StopCollecting();
    }

    // ==================================================
    // STATE MANAGEMENT
    // ==================================================

    private void OnStateChanged(RoomScanState state)
    {
        switch (state)
        {
            case RoomScanState.FloorScanning:
                StartCollecting(RoomPlaneScanMode.Floor);
                break;

            case RoomScanState.WallScanning:
                StartCollecting(RoomPlaneScanMode.Wall);
                break;

            case RoomScanState.FloorScanWaiting:
            case RoomScanState.WallScanWaiting:
                // Не выключаем сбор.
                // Контроллер уже запросил завершение,
                // но результат ещё не обработан.
                break;

            default:
                StopCollecting();
                HideAllTrackableRenderers();
                break;
        }
    }

    private void StartCollecting(RoomPlaneScanMode mode)
    {
        if (mode == RoomPlaneScanMode.None)
            return;

        currentMode = mode;
        isCollecting = true;

        baselinePlaneIds.Clear();

        foreach (ARPlane plane in planeManager.trackables)
        {
            if (plane == null)
                continue;

            baselinePlaneIds.Add(
                plane.trackableId.ToString()
            );

            HideTrackableRenderers(plane);
        }

        switch (mode)
        {
            case RoomPlaneScanMode.Floor:
                planeManager.requestedDetectionMode =
                PlaneDetectionMode.Horizontal;
                break;

            case RoomPlaneScanMode.Wall:
                planeManager.requestedDetectionMode =
                PlaneDetectionMode.Vertical;
                break;
        }
    }

    private void StopCollecting()
    {
        isCollecting = false;
        currentMode = RoomPlaneScanMode.None;

        if (planeManager != null)
        {
            planeManager.requestedDetectionMode =
            PlaneDetectionMode.None;
        }
    }

    // ==================================================
    // SCAN FINISH
    // ==================================================

    private void OnScanFinishRequested(
        RoomScanStage requestedStage)
    {
        if (!isCollecting)
            return;

        bool requestMatchesMode =
        (requestedStage == RoomScanStage.FloorScanning &&
        currentMode == RoomPlaneScanMode.Floor)
        ||
        (requestedStage == RoomScanStage.WallScanning &&
        currentMode == RoomPlaneScanMode.Wall);

        if (!requestMatchesMode)
        {
            Debug.LogWarning(
                "Scan finish request does not match the current scan mode.",
                this
            );

            return;
        }

        List<PlaneSnapshot> candidates =
        CollectPlaneSnapshots();

        candidates = FilterDuplicatePlanes(candidates);

        StopCollecting();

        HideAllTrackableRenderers();

        scanController.BeginPlaneSelection(candidates);
    }

    // ==================================================
    // PLANE COLLECTION
    // ==================================================

    private List<PlaneSnapshot> CollectPlaneSnapshots()
    {
        List<PlaneSnapshot> snapshots = new();

        foreach (ARPlane plane in planeManager.trackables)
        {
            if (plane == null)
                continue;

            if (plane.trackingState != TrackingState.Tracking)
                continue;

            string planeId = plane.trackableId.ToString();

            if (baselinePlaneIds.Contains(planeId))
                continue;

            if (!IsSuitableAlignment(plane))
                continue;

            PlaneSnapshot snapshot = CreateSnapshot(plane);

            if (snapshot == null || !snapshot.IsValid())
                continue;

            snapshots.Add(snapshot);
        }

        return snapshots;
    }

    private bool IsSuitableAlignment(ARPlane plane)
    {
        switch (currentMode)
        {
            case RoomPlaneScanMode.Floor:
                return plane.alignment ==
                PlaneAlignment.HorizontalUp;

            case RoomPlaneScanMode.Wall:
                return plane.alignment ==
                PlaneAlignment.Vertical;

            default:
                return false;
        }
    }

    private PlaneSnapshot CreateSnapshot(ARPlane plane)
    {
        Transform planeTransform = plane.transform;

        return new PlaneSnapshot(
            plane.trackableId.ToString(),
                                 planeTransform.position,
                                 planeTransform.rotation,
                                 planeTransform.up,
                                 arCamera.transform.position
        );
    }

    // ==================================================
    // DUPLICATE FILTERING
    // ==================================================

    private List<PlaneSnapshot> FilterDuplicatePlanes(
        List<PlaneSnapshot> candidates)
    {
        List<PlaneSnapshot> filtered = new();

        float angleTolerance =
        config.parallelPlaneAngleTolerance;

        float distanceTolerance =
        config.parallelPlaneDistanceTolerance;

        foreach (PlaneSnapshot candidate in candidates)
        {
            bool isDuplicate = false;

            foreach (PlaneSnapshot existing in filtered)
            {
                if (AreDuplicatePlanes(
                    existing,
                    candidate,
                    angleTolerance,
                    distanceTolerance))
                {
                    isDuplicate = true;
                    break;
                }
            }

            if (!isDuplicate)
                filtered.Add(candidate);
        }

        return filtered;
    }

    private static bool AreDuplicatePlanes(
        PlaneSnapshot first,
        PlaneSnapshot second,
        float angleTolerance,
        float distanceTolerance)
    {
        float angle = Vector3.Angle(
            first.normal,
            second.normal
        );

        angle = Mathf.Min(angle, 180f - angle);

        if (angle > angleTolerance)
            return false;

        float distance = Mathf.Abs(
            Vector3.Dot(
                first.normal,
                second.position - first.position
            )
        );

        return distance <= distanceTolerance;
    }

    // ==================================================
    // RENDERER VISIBILITY
    // ==================================================

    private void HideAllTrackableRenderers()
    {
        if (planeManager == null)
            return;

        foreach (ARPlane plane in planeManager.trackables)
        {
            if (plane == null)
                continue;

            string id = plane.trackableId.ToString();

            if (hiddenPlaneIds.Contains(id))
                continue;

            HideTrackableRenderers(plane);

            hiddenPlaneIds.Add(id);
        }
    }

    private static void HideTrackableRenderers(ARPlane plane)
    {
        Renderer[] renderers =
        plane.GetComponentsInChildren<Renderer>(true);

        foreach (Renderer renderer in renderers)
            renderer.enabled = false;
    }
}
