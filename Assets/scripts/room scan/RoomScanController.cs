
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public enum RoomScanStage
{
    FloorScanning,
    WallScanning,
    AdditionalWallsQuestion,
    RoomPreviewConfirmation,
    FurnitureScanning
}

public enum RoomScanState
{
    Uninitialized,

    FloorScanning,
    FloorScanWaiting,
    FloorSelection,

    WallScanning,
    WallScanWaiting,
    WallSelection,

    AdditionalWallsQuestion,
    RoomPreviewConfirmation,

    FurnitureScanning,
    MeasurementPointPreview,
    SignalMeasuring,
    HeatmapPreview,

    Completed
}

public enum RoomPlaneScanMode
{
    None,
    Floor,
    Wall
}

public class RoomScanController : MonoBehaviour
{
    [Header("Configuration")]
    [SerializeField] private RoomScanConfig config;

    [Header("References")]
    [SerializeField] private MeasurementPointGenerator measurementPointGenerator;

    [Header("Main UI")]
    [SerializeField] private TMP_Text instructionText;
    [SerializeField] private TMP_Text progressText;
    [SerializeField] private TMP_Text primaryButtonText;

    [SerializeField] private Button primaryButton;
    [SerializeField] private Button backButton;

    [Header("Plane Selection UI")]
    [SerializeField] private GameObject planeSelectionPanel;
    [SerializeField] private Button confirmPlaneSelectionButton;
    [SerializeField] private Transform planeOptionsContent;
    [SerializeField] private Button planeOptionButtonPrefab;

    [Header("Additional Walls UI")]
    [SerializeField] private GameObject additionalWallsPanel;
    [SerializeField] private Button additionalWallsYesButton;
    [SerializeField] private Button additionalWallsNoButton;

    [Header("Room Preview")]
    [SerializeField] private GameObject roomPreviewRoot;
    [SerializeField] private RoomPreviewUI roomPreviewInstance;
    [SerializeField] private TMP_Text roomGeometryErrorText;

    [Header("Signal Measurement")]
    [SerializeField, Range(1, 100)]
    private int measurementCompletionThreshold = 80;

    private readonly List<Button> spawnedPlaneOptionButtons = new();

    private RoomScanData scanData = new();

    private RoomScanState currentState =
    RoomScanState.Uninitialized;

    private RoomScanStage? lastNotifiedStage;

    private int currentWallIndex;

    private PlaneSnapshot pendingPlane;
    private PlaneSnapshot selectedPlane;

    private RoomPolygon currentPolygon;

    private bool measurementPointsGenerated;

    // Tracking recovery override (see ArTrackingGuard).
    private bool trackingOverrideActive;
    private string trackingOverrideHint;
    private string trackingOverrideProgress;
    private string trackingOverrideButtonLabel;
    private bool trackingOverrideButtonInteractable;
    private System.Action trackingOverrideConfirm;

    private int measuredPointCount;
    private int totalMeasurementPointCount;

    private bool CanCompleteSignalMeasuring =>
    totalMeasurementPointCount > 0 &&
    measuredPointCount * 100f / totalMeasurementPointCount >=
    measurementCompletionThreshold;

    public RoomScanState CurrentState => currentState;

    public RoomScanStage CurrentStage =>
    GetLegacyStage(currentState);

    public RoomPlaneScanMode CurrentPlaneScanMode =>
    GetPlaneScanMode(currentState);

    public RoomScanData ScanData => scanData;

    public RoomPolygon CurrentPolygon => currentPolygon;

    public int CurrentWallIndex => currentWallIndex;

    public PlaneSnapshot SelectedPlane => selectedPlane;

    public PlaneSnapshot PendingPlane => pendingPlane;

    public bool IsSelectingPlane =>
    currentState == RoomScanState.FloorSelection ||
    currentState == RoomScanState.WallSelection;

    public bool IsWaitingForScanResult =>
    currentState == RoomScanState.FloorScanWaiting ||
    currentState == RoomScanState.WallScanWaiting;

    public event Action<RoomScanState> StateChanged;

    // Совместимость с предыдущими интеграциями.
    public event Action<RoomScanStage> ScanFinishRequested;
    public event Action<RoomScanStage> StageChanged;

    public event Action<PlaneSnapshot> PlanePreviewChanged;
    public event Action<PlaneSnapshot> SelectedPlaneChanged;

    public event Action<
    IReadOnlyList<PlaneSnapshot>,
    RoomScanStage
    > PlaneCandidatesReady;

    private void Awake()
    {
        if (primaryButton != null)
            primaryButton.onClick.AddListener(OnPrimaryButtonClicked);

        if (backButton != null)
            backButton.onClick.AddListener(OnBackButtonClicked);

        if (confirmPlaneSelectionButton != null)
        {
            confirmPlaneSelectionButton.onClick.AddListener(
                OnConfirmPlaneSelectionClicked
            );
        }

        if (additionalWallsYesButton != null)
        {
            additionalWallsYesButton.onClick.AddListener(
                OnAdditionalWallsYesClicked
            );
        }

        if (additionalWallsNoButton != null)
        {
            additionalWallsNoButton.onClick.AddListener(
                OnAdditionalWallsNoClicked
            );
        }
    }

    private void Start()
    {
        if (config == null)
        {
            Debug.LogError(
                "RoomScanConfig is not assigned!",
                this
            );

            enabled = false;
            return;
        }

        if (roomPreviewInstance != null)
        {
            roomPreviewInstance.Confirmed += OnRoomPreviewConfirmed;

            roomPreviewInstance.ClearPolygon();
            roomPreviewInstance.SetConfirmationVisible(false);
        }

        SetPanelVisibility(planeSelectionPanel, false);
        SetPanelVisibility(additionalWallsPanel, false);
        SetPanelVisibility(roomPreviewRoot, false);

        if (roomGeometryErrorText != null)
            roomGeometryErrorText.text = string.Empty;

        ClearPlaneOptionButtons();

        TransitionTo(RoomScanState.FloorScanning);
    }

    private void OnDestroy()
    {
        ClearPlaneOptionButtons();

        if (roomPreviewInstance != null)
            roomPreviewInstance.Confirmed -= OnRoomPreviewConfirmed;

        if (primaryButton != null)
            primaryButton.onClick.RemoveListener(OnPrimaryButtonClicked);

        if (backButton != null)
            backButton.onClick.RemoveListener(OnBackButtonClicked);

        if (confirmPlaneSelectionButton != null)
        {
            confirmPlaneSelectionButton.onClick.RemoveListener(
                OnConfirmPlaneSelectionClicked
            );
        }

        if (additionalWallsYesButton != null)
        {
            additionalWallsYesButton.onClick.RemoveListener(
                OnAdditionalWallsYesClicked
            );
        }

        if (additionalWallsNoButton != null)
        {
            additionalWallsNoButton.onClick.RemoveListener(
                OnAdditionalWallsNoClicked
            );
        }
    }

    // ==================================================
    // FSM
    // ==================================================

    private void TransitionTo(
        RoomScanState nextState,
        bool force = false)
    {
        if (currentState == nextState && !force)
            return;

        RoomScanState previousState = currentState;

        ExitState(previousState, nextState);

        currentState = nextState;

        EnterState(currentState);

        UpdateUI();

        StateChanged?.Invoke(currentState);

        RoomScanStage newLegacyStage =
        GetLegacyStage(currentState);

        if (lastNotifiedStage != newLegacyStage)
        {
            lastNotifiedStage = newLegacyStage;
            StageChanged?.Invoke(newLegacyStage);
        }
    }

    private void ExitState(
        RoomScanState previousState,
        RoomScanState nextState)
    {
        if (previousState == RoomScanState.FloorSelection ||
            previousState == RoomScanState.WallSelection)
        {
            SetPanelVisibility(planeSelectionPanel, false);

            ClearPlaneOptionButtons();

            pendingPlane = null;

            PlanePreviewChanged?.Invoke(null);
        }

        if (previousState == RoomScanState.AdditionalWallsQuestion)
            SetPanelVisibility(additionalWallsPanel, false);

        if (previousState == RoomScanState.RoomPreviewConfirmation &&
            nextState != RoomScanState.RoomPreviewConfirmation)
        {
            SetPanelVisibility(roomPreviewRoot, false);
        }
    }

    private void EnterState(RoomScanState state)
    {
        switch (state)
        {
            case RoomScanState.FloorSelection:
            case RoomScanState.WallSelection:
                SetPanelVisibility(planeSelectionPanel, true);
                break;

            case RoomScanState.AdditionalWallsQuestion:
                SetPanelVisibility(additionalWallsPanel, true);
                break;

            case RoomScanState.RoomPreviewConfirmation:
                OpenRoomPreview();
                break;

            case RoomScanState.SignalMeasuring:
                ResetSignalMeasurementProgress();
                break;
        }
    }

    private static RoomPlaneScanMode GetPlaneScanMode(
        RoomScanState state)
    {
        switch (state)
        {
            case RoomScanState.FloorScanning:
            case RoomScanState.FloorScanWaiting:
            case RoomScanState.FloorSelection:
                return RoomPlaneScanMode.Floor;

            case RoomScanState.WallScanning:
            case RoomScanState.WallScanWaiting:
            case RoomScanState.WallSelection:
                return RoomPlaneScanMode.Wall;

            default:
                return RoomPlaneScanMode.None;
        }
    }

    private static RoomScanStage GetLegacyStage(
        RoomScanState state)
    {
        switch (state)
        {
            case RoomScanState.FloorScanning:
            case RoomScanState.FloorScanWaiting:
            case RoomScanState.FloorSelection:
                return RoomScanStage.FloorScanning;

            case RoomScanState.WallScanning:
            case RoomScanState.WallScanWaiting:
            case RoomScanState.WallSelection:
                return RoomScanStage.WallScanning;

            case RoomScanState.AdditionalWallsQuestion:
                return RoomScanStage.AdditionalWallsQuestion;

            case RoomScanState.RoomPreviewConfirmation:
                return RoomScanStage.RoomPreviewConfirmation;

            default:
                return RoomScanStage.FurnitureScanning;
        }
    }

    // ==================================================
    // PLANE CANDIDATES
    // ==================================================

    public void BeginPlaneSelection(
        IReadOnlyList<PlaneSnapshot> candidates)
    {
        if (!IsWaitingForScanResult)
        {
            Debug.LogWarning(
                "Plane candidates received without a pending scan request.",
                this
            );

            return;
        }

        RoomPlaneScanMode mode = CurrentPlaneScanMode;

        RoomScanState scanningState =
        mode == RoomPlaneScanMode.Floor
        ? RoomScanState.FloorScanning
        : RoomScanState.WallScanning;

        if (candidates == null || candidates.Count == 0)
        {
            Debug.LogWarning(
                "No suitable planes were found. Scan again.",
                this
            );

            TransitionTo(scanningState);
            return;
        }

        if (!PopulatePlaneOptionButtons(candidates))
        {
            TransitionTo(scanningState);
            return;
        }

        pendingPlane = null;

        RoomScanState selectionState =
        mode == RoomPlaneScanMode.Floor
        ? RoomScanState.FloorSelection
        : RoomScanState.WallSelection;

        TransitionTo(selectionState);

        PlaneCandidatesReady?.Invoke(
            candidates,
            CurrentStage
        );
    }

    private bool PopulatePlaneOptionButtons(
        IReadOnlyList<PlaneSnapshot> candidates)
    {
        if (planeOptionsContent == null ||
            planeOptionButtonPrefab == null)
        {
            Debug.LogError(
                "Plane Options Content or Plane Option Button Prefab is not assigned!",
                this
            );

            return false;
        }

        ClearPlaneOptionButtons();

        int optionNumber = 0;

        for (int i = 0; i < candidates.Count; i++)
        {
            PlaneSnapshot candidate = candidates[i];

            if (candidate == null || !candidate.IsValid())
                continue;

            Button optionButton = Instantiate(
                planeOptionButtonPrefab,
                planeOptionsContent
            );

            optionButton.gameObject.SetActive(true);

            TMP_Text optionText =
            optionButton.GetComponentInChildren<TMP_Text>(true);

            if (optionText != null)
                optionText.text = $"Plane {optionNumber + 1}";

            PlaneSnapshot capturedCandidate = candidate;

            optionButton.onClick.AddListener(
                () => SetPendingPlane(capturedCandidate)
            );

            spawnedPlaneOptionButtons.Add(optionButton);

            optionNumber++;
        }

        return spawnedPlaneOptionButtons.Count > 0;
    }

    private void ClearPlaneOptionButtons()
    {
        foreach (Button button in spawnedPlaneOptionButtons)
        {
            if (button != null)
                Destroy(button.gameObject);
        }

        spawnedPlaneOptionButtons.Clear();
    }

    // ==================================================
    // PLANE SELECTION
    // ==================================================

    public void SetPendingPlane(PlaneSnapshot snapshot)
    {
        if (!IsSelectingPlane)
            return;

        if (snapshot == null || !snapshot.IsValid())
            return;

        pendingPlane = snapshot;

        if (confirmPlaneSelectionButton != null)
            confirmPlaneSelectionButton.interactable = true;

        PlanePreviewChanged?.Invoke(pendingPlane);

        UpdateUI();
    }

    public void ClosePlaneSelectionPanel()
    {
        if (!IsSelectingPlane)
            return;

        TransitionTo(
            CurrentPlaneScanMode == RoomPlaneScanMode.Floor
            ? RoomScanState.FloorScanning
            : RoomScanState.WallScanning
        );
    }

    private void OnConfirmPlaneSelectionClicked()
    {
        if (!IsSelectingPlane)
            return;

        if (pendingPlane == null || !pendingPlane.IsValid())
            return;

        selectedPlane = pendingPlane;
        pendingPlane = null;

        PlanePreviewChanged?.Invoke(null);
        SelectedPlaneChanged?.Invoke(selectedPlane);

        TransitionTo(
            CurrentPlaneScanMode == RoomPlaneScanMode.Floor
            ? RoomScanState.FloorScanning
            : RoomScanState.WallScanning
        );
    }

    // ==================================================
    // PRIMARY BUTTON
    // ==================================================

    private void OnPrimaryButtonClicked()
    {
        if (trackingOverrideActive &&
            currentState == RoomScanState.SignalMeasuring)
        {
            trackingOverrideConfirm?.Invoke();
            return;
        }

        switch (currentState)
        {
            case RoomScanState.FloorScanning:
            case RoomScanState.WallScanning:

                if (selectedPlane != null &&
                    selectedPlane.IsValid())
                {
                    ConfirmCurrentPlane();
                }
                else
                {
                    RequestScanFinish();
                }

                break;

            case RoomScanState.FurnitureScanning:
                CompleteFurnitureScanning();
                break;

            case RoomScanState.MeasurementPointPreview:
                ContinueAfterPointPreview();
                break;

            case RoomScanState.SignalMeasuring:
                CompleteSignalMeasuring();
                break;

            case RoomScanState.HeatmapPreview:
                CompleteHeatmapPreview();
                break;
        }
    }

    private void RequestScanFinish()
    {
        if (IsWaitingForScanResult || IsSelectingPlane)
            return;

        if (ScanFinishRequested == null)
        {
            Debug.LogError(
                "No ARPlaneScanner is subscribed to ScanFinishRequested!",
                this
            );

            return;
        }

        RoomPlaneScanMode mode = CurrentPlaneScanMode;

        if (mode == RoomPlaneScanMode.None)
            return;

        TransitionTo(
            mode == RoomPlaneScanMode.Floor
            ? RoomScanState.FloorScanWaiting
            : RoomScanState.WallScanWaiting
        );

        ScanFinishRequested.Invoke(CurrentStage);
    }

    private void ConfirmCurrentPlane()
    {
        if (selectedPlane == null || !selectedPlane.IsValid())
            return;

        switch (currentState)
        {
            case RoomScanState.FloorScanning:
                ConfirmFloor();
                break;

            case RoomScanState.WallScanning:
                ConfirmWall();
                break;
        }
    }

    // ==================================================
    // FLOOR
    // ==================================================

    private void ConfirmFloor()
    {
        bool floorChanged =
        scanData.floor == null ||
        !string.Equals(
            scanData.floor.id,
            selectedPlane.id,
            StringComparison.Ordinal
        );

        scanData.SetFloor(selectedPlane);

        if (floorChanged)
        {
            scanData.walls.Clear();

            currentPolygon = null;

            measurementPointsGenerated = false;

            ResetSignalMeasurementProgress();

            if (measurementPointGenerator != null)
                measurementPointGenerator.ClearMarkers();
        }

        currentWallIndex = 0;

        pendingPlane = null;

        if (scanData.WallCount > 0)
        {
            selectedPlane = scanData.GetWall(0);
        }
        else
        {
            selectedPlane = null;
        }

        SelectedPlaneChanged?.Invoke(selectedPlane);

        TransitionTo(RoomScanState.WallScanning);
    }

    // ==================================================
    // WALLS
    // ==================================================

    private void ConfirmWall()
    {
        if (currentWallIndex < scanData.WallCount)
        {
            scanData.ReplaceWall(
                currentWallIndex,
                selectedPlane
            );
        }
        else
        {
            scanData.AddWall(selectedPlane);
        }

        currentWallIndex++;

        pendingPlane = null;
        selectedPlane = null;

        if (currentWallIndex < scanData.WallCount)
        {
            selectedPlane = scanData.GetWall(currentWallIndex);

            SelectedPlaneChanged?.Invoke(selectedPlane);

            TransitionTo(
                RoomScanState.WallScanning,
                true
            );

            return;
        }

        if (scanData.WallCount < config.minimumWalls)
        {
            TransitionTo(
                RoomScanState.WallScanning,
                true
            );

            return;
        }

        TransitionTo(RoomScanState.AdditionalWallsQuestion);
    }

    // ==================================================
    // ADDITIONAL WALLS
    // ==================================================

    private void OnAdditionalWallsYesClicked()
    {
        ClearGeometryError();

        currentWallIndex = scanData.WallCount;

        selectedPlane = null;
        pendingPlane = null;

        TransitionTo(RoomScanState.WallScanning);
    }

    private void OnAdditionalWallsNoClicked()
    {
        ClearGeometryError();

        selectedPlane = null;
        pendingPlane = null;

        BuildAndShowRoomPreview();
    }

    // ==================================================
    // ROOM PREVIEW
    // ==================================================

    private void BuildAndShowRoomPreview()
    {
        if (!RoomGeometryBuilder.TryBuild(
            scanData,
            out RoomPolygon polygon,
            out string error))
        {
            ShowGeometryError(error);
            return;
        }

        currentPolygon = polygon;

        measurementPointsGenerated = false;

        ResetSignalMeasurementProgress();

        if (measurementPointGenerator != null)
            measurementPointGenerator.ClearMarkers();

        if (roomPreviewRoot == null ||
            roomPreviewInstance == null)
        {
            ShowGeometryError(
                "Failed to open the room preview."
            );

            return;
        }

        roomPreviewInstance.SetPolygon(currentPolygon);

        TransitionTo(RoomScanState.RoomPreviewConfirmation);
    }

    private void OpenRoomPreview()
    {
        if (roomPreviewRoot == null ||
            roomPreviewInstance == null)
        {
            Debug.LogError(
                "Room preview references are not assigned!",
                this
            );

            return;
        }

        roomPreviewRoot.SetActive(true);

        if (currentPolygon != null)
            roomPreviewInstance.SetPolygon(currentPolygon);

        roomPreviewInstance.SetConfirmationVisible(true);
        roomPreviewInstance.OpenFullscreen();
    }

    private void OnRoomPreviewConfirmed()
    {
        if (currentState != RoomScanState.RoomPreviewConfirmation)
            return;

        roomPreviewInstance.SetConfirmationVisible(false);
        roomPreviewInstance.CloseFullscreen();

        if (config.enableFurnitureScanning)
        {
            TransitionTo(RoomScanState.FurnitureScanning);
        }
        else
        {
            ContinueAfterFurniture();
        }
    }

    // ==================================================
    // FURNITURE
    // ==================================================

    public void CompleteFurnitureScanning()
    {
        if (currentState != RoomScanState.FurnitureScanning)
            return;

        ContinueAfterFurniture();
    }

    private void ContinueAfterFurniture()
    {
        EnsureMeasurementPointsGenerated();

        if (config.enableMeasurementPointPreview)
        {
            TransitionTo(
                RoomScanState.MeasurementPointPreview
            );
        }
        else
        {
            ContinueAfterPointPreview();
        }
    }

    // ==================================================
    // MEASUREMENT POINTS
    // ==================================================

    private void EnsureMeasurementPointsGenerated()
    {
        if (measurementPointsGenerated)
            return;

        if (measurementPointGenerator == null)
        {
            Debug.LogError(
                "MeasurementPointGenerator is not assigned!",
                this
            );

            measurementPointsGenerated = true;
            return;
        }

        if (currentPolygon == null || !currentPolygon.IsValid)
        {
            Debug.LogError(
                "Cannot generate measurement points: room polygon is invalid.",
                this
            );

            measurementPointsGenerated = true;
            return;
        }

        if (!scanData.HasFloor)
        {
            Debug.LogError(
                "Cannot generate measurement points: floor is invalid.",
                this
            );

            measurementPointsGenerated = true;
            return;
        }

        int generatedCount = measurementPointGenerator.Generate(
            currentPolygon,
            scanData.floor
        );

        measurementPointsGenerated = true;

        if (generatedCount == 0)
        {
            Debug.LogWarning(
                "No measurement points were generated.",
                this
            );
        }
    }

    private void ContinueAfterPointPreview()
    {
        if (config.enableSignalMeasuring)
        {
            TransitionTo(RoomScanState.SignalMeasuring);
        }
        else
        {
            ContinueAfterSignalMeasuring();
        }
    }

    // ==================================================
    // SIGNAL MEASUREMENT
    // ==================================================

    private void ResetSignalMeasurementProgress()
    {
        measuredPointCount = 0;

        totalMeasurementPointCount =
        measurementPointGenerator != null
        ? measurementPointGenerator.GeneratedMarkerCount
        : 0;
    }

    public void UpdateSignalMeasurementProgress(
        int measuredCount,
        int totalCount,
        int completionThreshold)
    {
        measuredPointCount = Mathf.Max(0, measuredCount);
        totalMeasurementPointCount = Mathf.Max(0, totalCount);

        measurementCompletionThreshold =
        Mathf.Clamp(completionThreshold, 1, 100);

        UpdateUI();
    }

    /// <summary>
    /// Replaces the hint text, progress text and primary button while tracking is being recovered.
    /// Only has an effect in the SignalMeasuring state.
    /// </summary>
    public void SetTrackingOverride(
        string hint,
        string progress,
        string buttonLabel,
        bool buttonInteractable,
        System.Action onConfirm)
    {
        trackingOverrideActive = true;
        trackingOverrideHint = hint;
        trackingOverrideProgress = progress;
        trackingOverrideButtonLabel = buttonLabel;
        trackingOverrideButtonInteractable = buttonInteractable;
        trackingOverrideConfirm = onConfirm;

        UpdateUI();
    }

    public void ClearTrackingOverride()
    {
        if (!trackingOverrideActive)
            return;

        trackingOverrideActive = false;
        trackingOverrideConfirm = null;

        UpdateUI();
    }

    public void CompleteSignalMeasuring()
    {
        if (currentState != RoomScanState.SignalMeasuring)
            return;

        if (!CanCompleteSignalMeasuring)
        {
            Debug.LogWarning(
                $"Measurement completion threshold not reached: " +
                $"{measuredPointCount}/{totalMeasurementPointCount}. " +
                $"Required: {measurementCompletionThreshold}%.",
                this
            );

            return;
        }

        ContinueAfterSignalMeasuring();
    }

    private void ContinueAfterSignalMeasuring()
    {
        if (config.enableHeatmapPreview)
        {
            TransitionTo(RoomScanState.HeatmapPreview);
        }
        else
        {
            TransitionTo(RoomScanState.Completed);
        }
    }

    // ==================================================
    // HEATMAP
    // ==================================================

    public void CompleteHeatmapPreview()
    {
        if (currentState != RoomScanState.HeatmapPreview)
            return;

        TransitionTo(RoomScanState.Completed);
    }

    // ==================================================
    // BACK NAVIGATION
    // ==================================================

    private void OnBackButtonClicked()
    {
        if (IsSelectingPlane)
        {
            ClosePlaneSelectionPanel();
            return;
        }

        if (IsWaitingForScanResult)
            return;

        switch (currentState)
        {
            case RoomScanState.FloorScanning:
                break;

            case RoomScanState.WallScanning:
                GoBackFromWallScanning();
                break;

            case RoomScanState.AdditionalWallsQuestion:
                GoBackToLastWall();
                break;

            case RoomScanState.RoomPreviewConfirmation:
                TransitionTo(
                    RoomScanState.AdditionalWallsQuestion
                );
                break;

            case RoomScanState.FurnitureScanning:
                TransitionTo(
                    RoomScanState.RoomPreviewConfirmation
                );
                break;

            case RoomScanState.MeasurementPointPreview:
                TransitionTo(GetStateBeforePointPreview());
                break;

            case RoomScanState.SignalMeasuring:
                TransitionTo(GetStateBeforeSignalMeasuring());
                break;

            case RoomScanState.HeatmapPreview:
            case RoomScanState.Completed:
                TransitionTo(GetStateBeforeHeatmap());
                break;
        }
    }

    private void GoBackFromWallScanning()
    {
        if (currentWallIndex <= 0)
        {
            currentWallIndex = 0;

            selectedPlane = scanData.floor;
            pendingPlane = null;

            SelectedPlaneChanged?.Invoke(selectedPlane);

            TransitionTo(RoomScanState.FloorScanning);
            return;
        }

        currentWallIndex--;

        selectedPlane = scanData.GetWall(currentWallIndex);
        pendingPlane = null;

        SelectedPlaneChanged?.Invoke(selectedPlane);

        TransitionTo(RoomScanState.WallScanning);
    }

    private void GoBackToLastWall()
    {
        if (scanData.WallCount <= 0)
        {
            selectedPlane = scanData.floor;
            currentWallIndex = 0;

            SelectedPlaneChanged?.Invoke(selectedPlane);

            TransitionTo(RoomScanState.FloorScanning);
            return;
        }

        currentWallIndex = scanData.WallCount - 1;

        selectedPlane = scanData.GetWall(currentWallIndex);
        pendingPlane = null;

        SelectedPlaneChanged?.Invoke(selectedPlane);

        TransitionTo(RoomScanState.WallScanning);
    }

    private RoomScanState GetStateBeforePointPreview()
    {
        if (config.enableFurnitureScanning)
            return RoomScanState.FurnitureScanning;

        return RoomScanState.RoomPreviewConfirmation;
    }

    private RoomScanState GetStateBeforeSignalMeasuring()
    {
        if (config.enableMeasurementPointPreview)
            return RoomScanState.MeasurementPointPreview;

        return GetStateBeforePointPreview();
    }

    private RoomScanState GetStateBeforeHeatmap()
    {
        if (config.enableSignalMeasuring)
            return RoomScanState.SignalMeasuring;

        return GetStateBeforeSignalMeasuring();
    }

    // ==================================================
    // UI UPDATE
    // ==================================================

    private void UpdateUI()
    {
        if (config == null)
            return;

        if (instructionText != null)
        {
            instructionText.text = currentState switch
            {
                RoomScanState.FloorScanning =>
                config.floorInstruction,

                RoomScanState.FloorScanWaiting =>
                "Processing detected floor planes...",

                RoomScanState.FloorSelection =>
                "Select the correct floor plane.",

                RoomScanState.WallScanning =>
                config.wallInstruction,

                RoomScanState.WallScanWaiting =>
                "Processing detected wall planes...",

                RoomScanState.WallSelection =>
                "Select the correct wall plane.",

                RoomScanState.AdditionalWallsQuestion =>
                string.Empty,

                RoomScanState.RoomPreviewConfirmation =>
                "Check the room geometry and confirm it.",

                RoomScanState.FurnitureScanning =>
                config.furnitureInstruction,

                RoomScanState.MeasurementPointPreview =>
                config.measurementPointInstruction,

                RoomScanState.SignalMeasuring =>
                config.signalMeasuringInstruction,

                RoomScanState.HeatmapPreview =>
                config.heatmapInstruction,

                RoomScanState.Completed =>
                config.completedInstruction,

                _ => string.Empty
            };
        }

        if (progressText != null)
        {
            progressText.text = currentState switch
            {
                RoomScanState.FloorScanning or
                RoomScanState.FloorScanWaiting or
                RoomScanState.FloorSelection =>
                string.Format(
                    config.floorProgressFormat,
                    scanData.HasFloor ? 1 : 0
                ),

                RoomScanState.WallScanning or
                RoomScanState.WallScanWaiting or
                RoomScanState.WallSelection or
                RoomScanState.AdditionalWallsQuestion or
                RoomScanState.RoomPreviewConfirmation =>
                string.Format(
                    config.wallProgressFormat,
                    scanData.WallCount,
                    config.minimumWalls
                ),

                RoomScanState.FurnitureScanning =>
                config.furnitureProgressFormat,

                RoomScanState.MeasurementPointPreview =>
                string.Format(
                    config.measurementPointProgressFormat,
                    measurementPointGenerator != null
                    ? measurementPointGenerator.GeneratedMarkerCount
                    : 0
                ),

                RoomScanState.SignalMeasuring =>
                totalMeasurementPointCount > 0
                ? string.Format(
                    "Measured: {0} / {1} ({2:F1}%)",
                                measuredPointCount,
                                totalMeasurementPointCount,
                                measuredPointCount * 100f /
                                totalMeasurementPointCount
                )
                : config.signalMeasuringProgressFormat,

                _ => string.Empty
            };
        }

        if (primaryButtonText != null)
        {
            primaryButtonText.text = currentState switch
            {
                RoomScanState.FloorScanning =>
                selectedPlane != null
                ? config.confirmFloorButton
                : config.finishPlaneScanButtonLabel,

                RoomScanState.WallScanning =>
                selectedPlane != null
                ? config.confirmWallButton
                : config.finishPlaneScanButtonLabel,

                RoomScanState.FloorScanWaiting or
                RoomScanState.WallScanWaiting =>
                "Waiting...",

                RoomScanState.FloorSelection or
                RoomScanState.WallSelection =>
                string.Empty,

                RoomScanState.FurnitureScanning =>
                config.finishFurnitureButton,

                RoomScanState.MeasurementPointPreview =>
                config.startSignalMeasurementButton,

                RoomScanState.SignalMeasuring =>
                config.finishSignalMeasurementButton,

                RoomScanState.HeatmapPreview =>
                config.finishHeatmapPreviewButton,

                _ => string.Empty
            };
        }

        if (primaryButton != null)
        {
            bool isPlaneScanning =
            currentState == RoomScanState.FloorScanning ||
            currentState == RoomScanState.WallScanning;

            bool hasValidSelectedPlane =
            selectedPlane != null &&
            selectedPlane.IsValid();

            bool canFinishScan =
            isPlaneScanning &&
            !hasValidSelectedPlane;

            bool canConfirmPlane =
            isPlaneScanning &&
            hasValidSelectedPlane;

            bool canCompleteWorkflow =
            currentState == RoomScanState.FurnitureScanning ||
            currentState == RoomScanState.MeasurementPointPreview ||
            (currentState == RoomScanState.SignalMeasuring &&
            CanCompleteSignalMeasuring) ||
            currentState == RoomScanState.HeatmapPreview;

            primaryButton.interactable =
            canFinishScan ||
            canConfirmPlane ||
            canCompleteWorkflow;
        }

        if (trackingOverrideActive &&
            currentState == RoomScanState.SignalMeasuring)
        {
            if (instructionText != null)
                instructionText.text = trackingOverrideHint;

            if (progressText != null)
                progressText.text = trackingOverrideProgress;

            if (primaryButtonText != null)
                primaryButtonText.text = trackingOverrideButtonLabel;

            if (primaryButton != null)
                primaryButton.interactable = trackingOverrideButtonInteractable;
        }

        if (backButton != null)
            backButton.interactable = CanGoBack();

        if (confirmPlaneSelectionButton != null)
        {
            confirmPlaneSelectionButton.interactable =
            IsSelectingPlane &&
            pendingPlane != null &&
            pendingPlane.IsValid();
        }
    }

    private bool CanGoBack()
    {
        return currentState switch
        {
            RoomScanState.FloorScanning => false,

            RoomScanState.FloorScanWaiting => false,

            RoomScanState.WallScanWaiting => false,

            RoomScanState.WallScanning => true,

            RoomScanState.FloorSelection => true,

            RoomScanState.WallSelection => true,

            RoomScanState.AdditionalWallsQuestion => true,

            RoomScanState.RoomPreviewConfirmation => true,

            RoomScanState.FurnitureScanning => true,

            RoomScanState.MeasurementPointPreview => true,

            RoomScanState.SignalMeasuring => true,

            RoomScanState.HeatmapPreview => true,

            RoomScanState.Completed => true,

            _ => false
        };
    }

    // ==================================================
    // GEOMETRY ERRORS
    // ==================================================

    private void ShowGeometryError(string message)
    {
        Debug.LogWarning(
            $"Room geometry error: {message}",
            this
        );

        if (roomGeometryErrorText != null)
            roomGeometryErrorText.text = message;
        else if (instructionText != null)
            instructionText.text = message;
    }

    private void ClearGeometryError()
    {
        if (roomGeometryErrorText != null)
            roomGeometryErrorText.text = string.Empty;
    }

    private void SetPanelVisibility(
        GameObject panel,
        bool visible)
    {
        if (panel != null)
            panel.SetActive(visible);
    }
}
