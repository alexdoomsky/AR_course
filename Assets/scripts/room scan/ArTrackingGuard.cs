using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

/// <summary>
/// Keeps the AR world continuous when ARCore re-creates its coordinate frame.
///
/// Field logs show that ARCore regularly "jumps": after a VIO failure it starts a new map / world
/// and the camera pose changes by 0.3-5 m and tens of degrees within a single frame, while
/// ARSession.state still reports Tracking. Everything placed in world space (room, markers)
/// then ends up in the wrong place relative to the camera.
///
/// Compensation: when the camera pose makes a physically impossible jump between two frames,
/// the XR Origin is moved (yaw + translation, including height) so that the camera pose stays
/// continuous. The user did not really teleport, so the pose before the jump is the best
/// estimate of the pose after it. The room and the markers are never touched.
///
/// While measuring (SignalMeasuring) the guard additionally:
///  - pauses measuring after a jump or a tracking loss until tracking is stable again;
///  - resets markers that were measured shortly before the problem;
///  - shows a message through RoomScanController (optionally with a confirm button);
///  - writes a CSV log to Application.persistentDataPath.
/// </summary>
public class ArTrackingGuard : MonoBehaviour
{
    private const string LogTag = "[TRACKING]";

    [Header("References")]
    [SerializeField] private RoomScanController scanController;
    [SerializeField] private MeasurementPointGenerator pointGenerator;
    [SerializeField] private Camera arCamera;
    [Tooltip("Root of the XR Origin. It is moved to cancel AR world jumps. " +
    "If empty, the root of the camera hierarchy is used.")]
    [SerializeField] private Transform xrOrigin;
    [Tooltip("Optional. Only used for logging the number of feature points.")]
    [SerializeField] private ARPointCloudManager pointCloudManager;

    [Header("Jump detection and compensation")]
    [Tooltip("If false, jumps are only detected and logged.")]
    [SerializeField] private bool compensateJumps = true;
    [Tooltip("Minimum camera displacement between two frames that counts as a jump (m).")]
    [SerializeField, Min(0.05f)] private float minJumpDistance = 0.3f;
    [Tooltip("Displacements below Speed * frameTime are never treated as jumps (m/s).")]
    [SerializeField, Min(1f)] private float maxPlausibleSpeed = 3f;
    [Tooltip("Minimum heading change between two frames that counts as a jump (degrees).")]
    [SerializeField, Min(10f)] private float minJumpYawDegrees = 40f;
    [SerializeField, Min(100f)] private float maxPlausibleTurnRate = 500f;

    [Header("Measuring pause")]
    [SerializeField, Min(0f)] private float trackingLostGraceSeconds = 0.3f;
    [Tooltip("Tracking must be stable for this long before measuring resumes.")]
    [SerializeField, Min(0f)] private float settleSeconds = 1.5f;
    [Tooltip("Markers measured within this window before a problem are reset.")]
    [SerializeField, Min(0f)] private float invalidateWindowSeconds = 4f;
    [Tooltip("If true, the user has to press the primary button to resume. " +
    "Otherwise measuring resumes automatically.")]
    [SerializeField] private bool requireConfirmation = false;

    [Header("UI Texts")]
    [SerializeField] private string hintText = "Tracking error";
    [SerializeField] private string holdStillText = "Hold still, recovering...";
    [SerializeField] private string confirmProgressText = "Turn to the center of the room";
    [SerializeField] private string recoveringButtonLabel = "Recovering...";
    [SerializeField] private string waitingButtonLabel = "Waiting for tracking...";
    [SerializeField] private string confirmButtonLabel = "Continue";

    [Header("Warning Panel (optional)")]
    [Tooltip("Shown while measuring is paused. Keep it inactive in the scene and do not put " +
    "this script on it or on its children.")]
    [SerializeField] private GameObject warningPanel;
    [SerializeField] private TMP_Text warningTitleText;
    [SerializeField] private TMP_Text warningMessageText;
    [SerializeField] private string jumpMessage = "The AR world has shifted";
    [SerializeField] private string lostMessage = "The camera lost tracking. Point it at a textured surface";
    [Tooltip("Vibrate once when measuring is paused.")]
    [SerializeField] private bool vibrateOnProblem = true;

    [Header("Diagnostics")]
    [Tooltip("Only logged (event OUTSIDE), no action is taken.")]
    [SerializeField, Min(0f)] private float outsideToleranceMeters = 0.4f;
    [SerializeField, Min(0f)] private float outsideHoldSeconds = 1f;
    [SerializeField] private bool writeCsvLog = true;
    [SerializeField, Min(0.05f)] private float logInterval = 0.2f;

    private readonly Dictionary<MeasurementPointMarker, float> measuredAt = new();
    private readonly List<MeasurementPointMarker> tempMarkers = new();

    private bool measuringSession;
    private float sessionStartTime;

    private bool isPaused;
    private string pauseReason = string.Empty;
    private float settleUntil;
    private bool lastCanConfirm;

    private float trackingSince = -1f;
    private float lostSince = -1f;
    private float outsideSince = -1f;
    private bool outsideReported;

    private bool hasPrevPose;
    private Vector3 prevPosition;
    private float prevYaw;

    private float lastPollTime = -100f;
    private float lastLogTime = -100f;
    private int jumpCount;

    private float lastSpeed;
    private float lastSignedDistance = float.NaN;
    private Vector3 lastRoomPosition;
    private Vector3 lastWorldPosition;
    private float lastYaw;

    private StreamWriter csv;

    /// <summary>False while measuring is paused because of a jump or a tracking loss.</summary>
    public bool IsMeasurementAllowed => !isPaused;

    public bool IsPaused => isPaused;
    public int JumpCount => jumpCount;

    // ==================================================
    // LIFECYCLE
    // ==================================================

    private void Awake()
    {
        if (arCamera == null)
            arCamera = Camera.main;

        if (scanController == null ||
            pointGenerator == null ||
            arCamera == null)
        {
            Debug.LogError($"{LogTag} Missing references.", this);
            enabled = false;
            return;
        }

        if (xrOrigin == null && arCamera.transform.parent != null)
            xrOrigin = arCamera.transform.root;

        if (xrOrigin == null)
        {
            Debug.LogWarning(
                $"{LogTag} XR Origin is not assigned. Jumps are detected but cannot be compensated.",
                this
            );
        }

        if (warningPanel != null)
            warningPanel.SetActive(false);
    }

    private void OnEnable()
    {
        scanController.StateChanged += OnStateChanged;
    }

    private void Start()
    {
        OnStateChanged(scanController.CurrentState);
    }

    private void OnDisable()
    {
        if (scanController != null)
            scanController.StateChanged -= OnStateChanged;

        EndMeasuringSession();
    }

    private void OnApplicationPause(bool paused)
    {
        // The AR session restarts after a pause: do not treat that as a jump.
        if (paused)
            hasPrevPose = false;
    }

    private void OnApplicationQuit()
    {
        CloseCsv();
    }

    private void OnStateChanged(RoomScanState state)
    {
        if (state == RoomScanState.SignalMeasuring)
            BeginMeasuringSession();
        else
            EndMeasuringSession();
    }

    private void BeginMeasuringSession()
    {
        if (measuringSession)
            return;

        measuringSession = true;
        sessionStartTime = Time.unscaledTime;

        isPaused = false;
        pauseReason = string.Empty;
        lastCanConfirm = false;
        outsideSince = -1f;
        outsideReported = false;
        lastPollTime = -100f;
        lastLogTime = -100f;
        jumpCount = 0;

        measuredAt.Clear();

        OpenCsv();
        WriteLogRow("SESSION_START");
    }

    private void EndMeasuringSession()
    {
        if (!measuringSession)
            return;

        WriteLogRow("SESSION_END");

        measuringSession = false;

        if (isPaused)
        {
            isPaused = false;

            if (scanController != null)
                scanController.ClearTrackingOverride();
        }

        SetWarningVisible(false);

        CloseCsv();
    }

    // ==================================================
    // MAIN LOOP
    // ==================================================

    // LateUpdate: the camera pose of this frame is already applied.
    private void LateUpdate()
    {
        float now = Time.unscaledTime;
        float dt = Mathf.Max(Time.unscaledDeltaTime, 0.001f);

        bool tracking = ARSession.state == ARSessionState.SessionTracking;

        UpdateTrackingTimers(tracking, now);

        Vector3 position = arCamera.transform.position;
        float yaw = GetHeadingYaw(arCamera.transform);

        bool jumped = false;
        float jumpDistance = 0f;
        float jumpHeight = 0f;
        float jumpYaw = 0f;
        bool compensated = false;

        if (tracking)
        {
            if (hasPrevPose)
            {
                jumpDistance = Vector3.Distance(prevPosition, position);
                jumpHeight = position.y - prevPosition.y;
                jumpYaw = Mathf.DeltaAngle(prevYaw, yaw);

                bool positionJump =
                jumpDistance > Mathf.Max(minJumpDistance, maxPlausibleSpeed * dt);

                bool yawJump =
                Mathf.Abs(jumpYaw) > Mathf.Max(minJumpYawDegrees, maxPlausibleTurnRate * dt);

                jumped = positionJump || yawJump;
            }

            if (jumped)
            {
                compensated = TryCompensate(prevPosition, prevYaw, position, yaw);

                if (compensated)
                {
                    position = arCamera.transform.position;
                    yaw = GetHeadingYaw(arCamera.transform);
                }

                jumpCount++;
            }

            lastSpeed = !hasPrevPose
            ? 0f
            : (jumped ? jumpDistance / dt : Vector3.Distance(prevPosition, position) / dt);

            prevPosition = position;
            prevYaw = yaw;
            hasPrevPose = true;
        }

        lastWorldPosition = position;
        lastYaw = yaw;

        UpdateRoomMetrics(position);

        if (jumped)
        {
            Debug.LogWarning(
                $"{LogTag} AR pose jump: {jumpDistance:F2} m (dy {jumpHeight:F2}), " +
                $"{jumpYaw:F1} deg, compensated: {compensated}.",
                this
            );
        }

        if (!measuringSession)
            return;

        PollMeasuredMarkers(now);

        string eventName = string.Empty;

        if (jumped)
        {
            int reset = EnterPause("JUMP", now);

            eventName =
            $"JUMP_d={jumpDistance:F2}_dy={jumpHeight:F2}_dyaw={jumpYaw:F1}" +
            $"_comp={(compensated ? 1 : 0)}_reset={reset}";
        }
        else if (!isPaused &&
            !tracking &&
            lostSince >= 0f &&
            now - lostSince >= trackingLostGraceSeconds)
        {
            int reset = EnterPause("LOST", now);
            eventName = $"LOST_reset={reset}";
        }
        else if (isPaused)
        {
            string pauseEvent = UpdatePause(tracking, now);

            if (!string.IsNullOrEmpty(pauseEvent))
                eventName = pauseEvent;
        }

        string outsideEvent = UpdateOutsideDiagnostics(now);

        if (!string.IsNullOrEmpty(outsideEvent))
        {
            eventName = string.IsNullOrEmpty(eventName)
            ? outsideEvent
            : eventName + "|" + outsideEvent;
        }

        if (!string.IsNullOrEmpty(eventName))
        {
            WriteLogRow(eventName);
            lastLogTime = now;
        }
        else if (now - lastLogTime >= logInterval)
        {
            lastLogTime = now;
            WriteLogRow(string.Empty);
        }
    }

    private void UpdateTrackingTimers(bool tracking, float now)
    {
        if (tracking)
        {
            if (trackingSince < 0f)
                trackingSince = now;

            lostSince = -1f;
        }
        else
        {
            trackingSince = -1f;

            if (lostSince < 0f)
                lostSince = now;
        }
    }

    // ==================================================
    // JUMP COMPENSATION
    // ==================================================

    /// <summary>
    /// Moves the XR Origin so that the camera pose after the jump equals the pose before it
    /// (heading and position, including height).
    /// </summary>
    private bool TryCompensate(
        Vector3 positionBefore,
        float yawBefore,
        Vector3 positionAfter,
        float yawAfter)
    {
        if (!compensateJumps || xrOrigin == null)
            return false;

        Quaternion rotation = Quaternion.AngleAxis(
            Mathf.DeltaAngle(yawAfter, yawBefore),
                                                   Vector3.up
        );

        xrOrigin.position =
        rotation * (xrOrigin.position - positionAfter) + positionBefore;

        xrOrigin.rotation = rotation * xrOrigin.rotation;

        return true;
    }

    /// <summary>
    /// Heading of the camera around the vertical axis. Stable while the phone looks up or down.
    /// </summary>
    private static float GetHeadingYaw(Transform cameraTransform)
    {
        Vector3 heading = cameraTransform.forward;

        if (Mathf.Abs(heading.y) > 0.85f)
            heading = heading.y < 0f ? cameraTransform.up : -cameraTransform.up;

        heading.y = 0f;

        if (heading.sqrMagnitude < 1e-6f)
            return 0f;

        return Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
    }

    // ==================================================
    // MEASURING PAUSE
    // ==================================================

    private int EnterPause(string reason, float now)
    {
        settleUntil = now + settleSeconds;

        int reset = 0;

        if (!isPaused)
        {
            isPaused = true;
            pauseReason = reason;

            reset = InvalidateRecentMeasurements(now - invalidateWindowSeconds);

            lastCanConfirm = false;
            ApplyOverride(false);
            SetWarningVisible(true);

            if (vibrateOnProblem)
                Handheld.Vibrate();

            Debug.LogWarning(
                $"{LogTag} Measuring paused ({reason}). Reset {reset} recent measurements.",
                             this
            );
        }
        else
        {
            // Another jump while recovering: restart the settle timer.
            lastCanConfirm = false;

            if (requireConfirmation)
                ApplyOverride(false);
        }

        return reset;
    }

    private string UpdatePause(bool tracking, float now)
    {
        bool stable =
        tracking &&
        trackingSince >= 0f &&
        now - trackingSince >= settleSeconds &&
        now >= settleUntil;

        if (requireConfirmation)
        {
            if (stable != lastCanConfirm)
            {
                lastCanConfirm = stable;
                ApplyOverride(stable);

                return stable ? "CAN_CONFIRM" : "CANNOT_CONFIRM";
            }

            return string.Empty;
        }

        if (stable)
            return Resume("AUTO_RESUME");

        return string.Empty;
    }

    private string Resume(string eventName)
    {
        isPaused = false;
        pauseReason = string.Empty;
        lastCanConfirm = false;

        scanController.ClearTrackingOverride();
        SetWarningVisible(false);

        Debug.Log($"{LogTag} Measuring resumed ({eventName}).", this);

        return eventName;
    }

    private void OnConfirmPressed()
    {
        if (!isPaused)
            return;

        string eventName = Resume("CONFIRMED");
        WriteLogRow(eventName);
    }

    private void ApplyOverride(bool canConfirm)
    {
        string progress = requireConfirmation ? confirmProgressText : holdStillText;

        string label = requireConfirmation
        ? (canConfirm ? confirmButtonLabel : waitingButtonLabel)
        : recoveringButtonLabel;

        scanController.SetTrackingOverride(
            hintText,
            progress,
            label,
            requireConfirmation && canConfirm,
            OnConfirmPressed
        );

        UpdateWarningTexts(progress);
    }

    private void SetWarningVisible(bool visible)
    {
        if (warningPanel != null && warningPanel.activeSelf != visible)
            warningPanel.SetActive(visible);
    }

    private void UpdateWarningTexts(string progress)
    {
        if (warningTitleText != null)
            warningTitleText.text = hintText;

        if (warningMessageText != null)
        {
            string reasonMessage = pauseReason == "LOST" ? lostMessage : jumpMessage;
            warningMessageText.text = reasonMessage + "\n" + progress;
        }
    }

    // ==================================================
    // MEASUREMENTS
    // ==================================================

    private void PollMeasuredMarkers(float now)
    {
        if (now - lastPollTime < 0.1f)
            return;

        lastPollTime = now;

        var markers = pointGenerator.GeneratedMarkers;

        for (int i = 0; i < markers.Count; i++)
        {
            MeasurementPointMarker marker = markers[i];

            if (marker == null)
                continue;

            if (marker.CurrentState == MeasurementPointState.Measured)
            {
                if (!measuredAt.ContainsKey(marker))
                    measuredAt[marker] = now;
            }
            else
            {
                measuredAt.Remove(marker);
            }
        }
    }

    private int InvalidateRecentMeasurements(float cutoffTime)
    {
        tempMarkers.Clear();

        foreach (var pair in measuredAt)
        {
            if (pair.Key != null && pair.Value >= cutoffTime)
                tempMarkers.Add(pair.Key);
        }

        int count = 0;

        foreach (MeasurementPointMarker marker in tempMarkers)
        {
            if (marker.CurrentState != MeasurementPointState.Measured)
                continue;

            marker.SetState(MeasurementPointState.NotMeasured);
            measuredAt.Remove(marker);
            count++;
        }

        tempMarkers.Clear();

        return count;
    }

    // ==================================================
    // ROOM DIAGNOSTICS
    // ==================================================

    private void UpdateRoomMetrics(Vector3 cameraPosition)
    {
        PlaneSnapshot floor = scanController.ScanData != null
        ? scanController.ScanData.floor
        : null;

        RoomPolygon polygon = scanController.CurrentPolygon;

        if (floor == null || !floor.IsValid() ||
            polygon == null || !polygon.IsValid)
        {
            lastSignedDistance = float.NaN;
            lastRoomPosition = default;
            return;
        }

        lastRoomPosition = Quaternion.Inverse(floor.rotation) *
        (cameraPosition - floor.position);

        lastSignedDistance = SignedDistanceToPolygon(
            new Vector2(lastRoomPosition.x, lastRoomPosition.z),
                                                     polygon.vertices
        );
    }

    private string UpdateOutsideDiagnostics(float now)
    {
        if (float.IsNaN(lastSignedDistance))
            return string.Empty;

        if (lastSignedDistance > outsideToleranceMeters)
        {
            if (outsideSince < 0f)
                outsideSince = now;

            if (!outsideReported && now - outsideSince >= outsideHoldSeconds)
            {
                outsideReported = true;
                return $"OUTSIDE_{lastSignedDistance:F2}";
            }
        }
        else
        {
            if (outsideReported)
            {
                outsideReported = false;
                outsideSince = -1f;
                return "INSIDE_AGAIN";
            }

            outsideSince = -1f;
        }

        return string.Empty;
    }

    /// <summary>Distance to the polygon outline: negative inside, positive outside.</summary>
    private static float SignedDistanceToPolygon(
        Vector2 point,
        IReadOnlyList<Vector2> vertices)
    {
        bool inside = false;
        float minDistance = float.MaxValue;

        for (int i = 0, j = vertices.Count - 1; i < vertices.Count; j = i++)
        {
            Vector2 a = vertices[i];
            Vector2 b = vertices[j];

            if ((a.y > point.y) != (b.y > point.y) &&
                point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
            {
                inside = !inside;
            }

            Vector2 ab = b - a;

            float t = Mathf.Clamp01(
                Vector2.Dot(point - a, ab) /
                Mathf.Max(ab.sqrMagnitude, 1e-8f)
            );

            float distance = Vector2.Distance(point, a + ab * t);

            if (distance < minDistance)
                minDistance = distance;
        }

        return inside ? -minDistance : minDistance;
    }

    // ==================================================
    // CSV LOG
    // ==================================================

    private void OpenCsv()
    {
        if (!writeCsvLog)
            return;

        try
        {
            string path = Path.Combine(
                Application.persistentDataPath,
                $"tracking_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
            );

            csv = new StreamWriter(path, false, new UTF8Encoding(false))
            {
                AutoFlush = true
            };

            csv.WriteLine(
                "time_s,session_state,not_tracking_reason,guard," +
                "world_x,world_y,world_z,cam_yaw_deg," +
                "room_x,room_y,room_z,dist_to_walls_m,speed_mps," +
                "origin_x,origin_y,origin_z,origin_yaw_deg," +
                "point_count,measured_count,event"
            );

            Debug.Log($"{LogTag} CSV log: {path}", this);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                $"{LogTag} Cannot open CSV log: {exception.Message}",
                this
            );

            csv = null;
        }
    }

    private void CloseCsv()
    {
        if (csv == null)
            return;

        try
        {
            csv.Flush();
            csv.Close();
        }
        catch (Exception)
        {
            // Nothing useful to do here.
        }

        csv = null;
    }

    private void WriteLogRow(string eventName)
    {
        if (csv == null)
            return;

        Vector3 originPosition = xrOrigin != null ? xrOrigin.position : Vector3.zero;
        float originYaw = xrOrigin != null ? xrOrigin.eulerAngles.y : 0f;

        string guardState = isPaused ? $"PAUSED_{pauseReason}" : "OK";

        var sb = new StringBuilder(200);

        sb.Append(F(Time.unscaledTime - sessionStartTime)).Append(',');
        sb.Append(ARSession.state).Append(',');
        sb.Append(ARSession.notTrackingReason).Append(',');
        sb.Append(guardState).Append(',');
        sb.Append(F(lastWorldPosition.x)).Append(',');
        sb.Append(F(lastWorldPosition.y)).Append(',');
        sb.Append(F(lastWorldPosition.z)).Append(',');
        sb.Append(F(lastYaw)).Append(',');
        sb.Append(F(lastRoomPosition.x)).Append(',');
        sb.Append(F(lastRoomPosition.y)).Append(',');
        sb.Append(F(lastRoomPosition.z)).Append(',');
        sb.Append(F(lastSignedDistance)).Append(',');
        sb.Append(F(lastSpeed)).Append(',');
        sb.Append(F(originPosition.x)).Append(',');
        sb.Append(F(originPosition.y)).Append(',');
        sb.Append(F(originPosition.z)).Append(',');
        sb.Append(F(originYaw)).Append(',');
        sb.Append(CountFeaturePoints()).Append(',');
        sb.Append(CountMeasuredMarkers()).Append(',');
        sb.Append(eventName);

        try
        {
            csv.WriteLine(sb.ToString());
        }
        catch (Exception)
        {
            csv = null;
        }
    }

    private int CountFeaturePoints()
    {
        if (pointCloudManager == null)
            return -1;

        int count = 0;

        foreach (ARPointCloud cloud in pointCloudManager.trackables)
        {
            if (cloud.positions.HasValue)
                count += cloud.positions.Value.Length;
        }

        return count;
    }

    private int CountMeasuredMarkers()
    {
        var markers = pointGenerator.GeneratedMarkers;
        int count = 0;

        for (int i = 0; i < markers.Count; i++)
        {
            if (markers[i] != null &&
                markers[i].CurrentState == MeasurementPointState.Measured)
            {
                count++;
            }
        }

        return count;
    }

    private static string F(float value)
    {
        return float.IsNaN(value)
        ? string.Empty
        : value.ToString("F3", CultureInfo.InvariantCulture);
    }
}
