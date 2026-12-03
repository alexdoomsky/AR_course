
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

    private RoomScanStage currentStage;
    private bool isCollecting;

    private void Awake()
    {
        if (planeManager == null)
            planeManager = GetComponent<ARPlaneManager>();

        if (arCamera == null)
            arCamera = Camera.main;

        if (planeManager == null)
        {
            Debug.LogError("ARPlaneManager is not assigned or found!", this);
            enabled = false;
            return;
        }

        if (scanController == null)
        {
            Debug.LogError("RoomScanController is not assigned!", this);
            enabled = false;
            return;
        }

        if (config == null)
        {
            Debug.LogError("RoomScanConfig is not assigned!", this);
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

        scanController.ScanFinishRequested += OnScanFinishRequested;
        scanController.StageChanged += OnStageChanged;
    }

    private void Start()
    {
        if (scanController != null)
            OnStageChanged(scanController.CurrentStage);
    }

    private void Update()
    {
        HideAllTrackableRenderers();
    }

    private void OnDisable()
    {
        if (scanController != null)
        {
            scanController.ScanFinishRequested -= OnScanFinishRequested;
            scanController.StageChanged -= OnStageChanged;
        }

        if (planeManager != null)
            planeManager.requestedDetectionMode = PlaneDetectionMode.None;

        isCollecting = false;
    }

    private void OnStageChanged(RoomScanStage stage)
    {
        currentStage = stage;

        isCollecting =
        stage == RoomScanStage.FloorScanning ||
        stage == RoomScanStage.WallScanning;

        baselinePlaneIds.Clear();

        if (!isCollecting)
        {
            planeManager.requestedDetectionMode = PlaneDetectionMode.None;
            HideAllTrackableRenderers();
            return;
        }

        foreach (ARPlane plane in planeManager.trackables)
        {
            if (plane == null)
                continue;

            baselinePlaneIds.Add(plane.trackableId.ToString());
            HideTrackableRenderers(plane);
        }

        switch (stage)
        {
            case RoomScanStage.FloorScanning:
                planeManager.requestedDetectionMode =
                PlaneDetectionMode.Horizontal;
                break;

            case RoomScanStage.WallScanning:
                planeManager.requestedDetectionMode =
                PlaneDetectionMode.Vertical;
                break;
        }
    }

    private void OnScanFinishRequested(RoomScanStage requestedStage)
    {
        if (!isCollecting)
            return;

        if (requestedStage != currentStage)
        {
            Debug.LogWarning(
                "Scan finish request does not match the current stage.",
                this
            );

            return;
        }

        isCollecting = false;

        List<PlaneSnapshot> candidates = CollectPlaneSnapshots();
        candidates = FilterDuplicatePlanes(candidates);

        planeManager.requestedDetectionMode = PlaneDetectionMode.None;

        HideAllTrackableRenderers();

        scanController.BeginPlaneSelection(candidates);
    }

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
        switch (currentStage)
        {
            case RoomScanStage.FloorScanning:
                return plane.alignment == PlaneAlignment.HorizontalUp;

            case RoomScanStage.WallScanning:
                return plane.alignment == PlaneAlignment.Vertical;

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

    private List<PlaneSnapshot> FilterDuplicatePlanes(
        List<PlaneSnapshot> candidates)
    {
        List<PlaneSnapshot> filtered = new();

        float angleTolerance = config.parallelPlaneAngleTolerance;
        float distanceTolerance = config.parallelPlaneDistanceTolerance;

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
        float angle = Vector3.Angle(first.normal, second.normal);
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

    private void HideAllTrackableRenderers()
    {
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
