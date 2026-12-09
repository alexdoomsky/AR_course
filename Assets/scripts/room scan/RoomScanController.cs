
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
    FurnitureScanning,
    RoomScanning
}

public enum RoomScanState
{
    Uninitialized,

    RoomScanning,
    RoomScanWaiting,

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
    Wall,
    Room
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

    [Header("Room Setup UI")]
    [SerializeField] private GameObject roomSetupPanel;
    [SerializeField] private TMP_Text roomSetupTitleText;
    [SerializeField] private TMP_Text wallCountLabelText;
    [SerializeField] private TMP_Text roomShapeLabelText;
    [SerializeField] private TMP_Dropdown wallCountDropdown;
    [SerializeField] private TMP_Dropdown roomShapeDropdown;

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

    private int activeAutomaticWallCount = 4;
    private RoomShape activeRoomShape = RoomShape.Freeform;
    private bool hasActiveRoomSettings;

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

    public int AutomaticWallCount =>
        currentState == RoomScanState.RoomScanning || !hasActiveRoomSettings
            ? GetRequestedWallCountFromUI()
            : activeAutomaticWallCount;

    public RoomShape AutomaticRoomShape =>
        currentState == RoomScanState.RoomScanning || !hasActiveRoomSettings
            ? GetSelectedRoomShapeFromUI()
            : activeRoomShape;

    public PlaneSnapshot SelectedPlane => selectedPlane;

    public PlaneSnapshot PendingPlane => pendingPlane;

    public bool IsSelectingPlane =>
    currentState == RoomScanState.FloorSelection ||
    currentState == RoomScanState.WallSelection;

    public bool IsWaitingForScanResult =>
    currentState == RoomScanState.RoomScanWaiting ||
    currentState == RoomScanState.FloorScanWaiting ||
    currentState == RoomScanState.WallScanWaiting;

    public event Action<RoomScanState> StateChanged;

    // Backward compatibility with previous integrations.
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

        SetupRoomSetupControls();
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

        SetPanelVisibility(roomSetupPanel, false);
        SetPanelVisibility(planeSelectionPanel, false);
        SetPanelVisibility(additionalWallsPanel, false);
        SetPanelVisibility(roomPreviewRoot, false);

        if (roomGeometryErrorText != null)
            roomGeometryErrorText.text = string.Empty;

        ClearPlaneOptionButtons();

        TransitionTo(RoomScanState.RoomScanning);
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

        if (roomShapeDropdown != null)
            roomShapeDropdown.onValueChanged.RemoveListener(OnRoomShapeDropdownChanged);

        if (wallCountDropdown != null)
            wallCountDropdown.onValueChanged.RemoveListener(OnWallCountDropdownChanged);
    }

    // ==================================================
    // ROOM SETUP
    // ==================================================

    private void SetupRoomSetupControls()
    {
        if (roomSetupTitleText != null)
            roomSetupTitleText.text = "Room Settings";

        if (wallCountLabelText != null)
            wallCountLabelText.text = "Wall count";

        if (roomShapeLabelText != null)
            roomShapeLabelText.text = "Room shape";

        if (wallCountDropdown != null)
        {
            wallCountDropdown.ClearOptions();
            wallCountDropdown.AddOptions(new List<string>
            {
                "3", "4", "5", "6", "7", "8"
            });

            int defaultWallCount = config != null
                ? Mathf.Clamp(config.defaultAutomaticWallCount, 3, 8)
                : 4;

            wallCountDropdown.SetValueWithoutNotify(defaultWallCount - 3);
            wallCountDropdown.RefreshShownValue();
            wallCountDropdown.onValueChanged.AddListener(OnWallCountDropdownChanged);
        }

        if (roomShapeDropdown != null)
        {
            roomShapeDropdown.ClearOptions();
            roomShapeDropdown.AddOptions(new List<string>
            {
                "Custom", "Rectangular"
            });

            RoomShape defaultShape = config != null
                ? config.roomShape
                : RoomShape.Freeform;

            roomShapeDropdown.SetValueWithoutNotify(
                defaultShape == RoomShape.Rectangular ? 1 : 0
            );
            roomShapeDropdown.RefreshShownValue();
            roomShapeDropdown.onValueChanged.AddListener(OnRoomShapeDropdownChanged);
        }

        UpdateWallCountDropdownState();

        if (roomSetupPanel == null || wallCountDropdown == null || roomShapeDropdown == null)
        {
            Debug.LogWarning(
                "Room setup UI is incomplete. Assign the setup panel and both TMP dropdowns. " +
                "The scan will use the default settings until they are assigned.",
                this
            );
        }
    }

    private void OnRoomShapeDropdownChanged(int value)
    {
        UpdateWallCountDropdownState();
        UpdateUI();
    }

    private void OnWallCountDropdownChanged(int value)
    {
        UpdateUI();
    }

    private void UpdateWallCountDropdownState()
    {
        bool rectangular = roomShapeDropdown != null && roomShapeDropdown.value == 1;

        if (rectangular && wallCountDropdown != null)
        {
            wallCountDropdown.SetValueWithoutNotify(1);
            wallCountDropdown.RefreshShownValue();
        }

        if (wallCountDropdown != null)
            wallCountDropdown.interactable = !rectangular;
    }

    private int GetRequestedWallCountFromUI()
    {
        if (GetSelectedRoomShapeFromUI() == RoomShape.Rectangular)
            return 4;

        if (wallCountDropdown != null)
            return Mathf.Clamp(wallCountDropdown.value + 3, 3, 8);

        return config != null
            ? Mathf.Clamp(config.defaultAutomaticWallCount, 3, 8)
            : 4;
    }

    private RoomShape GetSelectedRoomShapeFromUI()
    {
        if (roomShapeDropdown != null)
            return roomShapeDropdown.value == 1
                ? RoomShape.Rectangular
                : RoomShape.Freeform;

        return config != null ? config.roomShape : RoomShape.Freeform;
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
        if (previousState == RoomScanState.RoomScanning &&
            nextState != RoomScanState.RoomScanning)
        {
            SetPanelVisibility(roomSetupPanel, false);
        }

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
            case RoomScanState.RoomScanning:
                SetPanelVisibility(roomSetupPanel, true);
                break;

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
            case RoomScanState.RoomScanning:
            case RoomScanState.RoomScanWaiting:
                return RoomPlaneScanMode.Room;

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
            case RoomScanState.RoomScanning:
            case RoomScanState.RoomScanWaiting:
                return RoomScanStage.RoomScanning;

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
            case RoomScanState.RoomScanning:
                RequestScanFinish();
                break;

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
                "No room geometry scanner is subscribed to ScanFinishRequested!",
                this
            );

            return;
        }

        RoomPlaneScanMode mode = CurrentPlaneScanMode;

        if (mode == RoomPlaneScanMode.None)
            return;

        if (mode == RoomPlaneScanMode.Room)
        {
            activeRoomShape = GetSelectedRoomShapeFromUI();
            activeAutomaticWallCount = GetRequestedWallCountFromUI();
            hasActiveRoomSettings = true;

            Debug.Log(
                $"Room scan settings: walls={activeAutomaticWallCount}, shape={activeRoomShape}.",
                this
            );
        }

        RoomScanState waitingState = mode switch
        {
            RoomPlaneScanMode.Floor => RoomScanState.FloorScanWaiting,
            RoomPlaneScanMode.Wall => RoomScanState.WallScanWaiting,
            RoomPlaneScanMode.Room => RoomScanState.RoomScanWaiting,
            _ => currentState
        };

        TransitionTo(waitingState);

        ScanFinishRequested.Invoke(CurrentStage);
    }

    public void CompleteAutomaticRoomScan(
        PlaneSnapshot floor,
        IReadOnlyList<PlaneSnapshot> walls)
    {
        if (currentState != RoomScanState.RoomScanWaiting)
        {
            Debug.LogWarning("Automatic room scan result arrived in an unexpected state.", this);
            return;
        }

        if (floor == null || !floor.IsValid())
        {
            ShowGeometryError("Could not detect the floor. Scan the floor again and retry.");
            TransitionTo(RoomScanState.RoomScanning);
            return;
        }

        if (walls == null || walls.Count < activeAutomaticWallCount)
        {
            string error = activeRoomShape == RoomShape.Rectangular
                ? "Could not identify four distinct walls forming two opposite pairs. " +
                  "Scan all room sides while standing inside the room, then retry."
                : $"Detected {(walls != null ? walls.Count : 0)} distinct walls, " +
                  $"but {activeAutomaticWallCount} are required. Scan the room from inside and retry.";

            ShowGeometryError(error);
            TransitionTo(RoomScanState.RoomScanning);
            return;
        }

        if (activeRoomShape == RoomShape.Rectangular && walls.Count != 4)
        {
            ShowGeometryError("A rectangular room requires exactly four selected walls.");
            TransitionTo(RoomScanState.RoomScanning);
            return;
        }

        ClearGeometryError();

        scanData.SetFloor(floor);
        scanData.walls.Clear();

        for (int i = 0; i < walls.Count; i++)
        {
            PlaneSnapshot wall = walls[i];
            if (wall != null && wall.IsValid())
                scanData.AddWall(wall);
        }

        if (scanData.WallCount != activeAutomaticWallCount)
        {
            ShowGeometryError(
                $"Only {scanData.WallCount} valid wall planes remained after validation; " +
                $"{activeAutomaticWallCount} were requested. Scan again."
            );
            TransitionTo(RoomScanState.RoomScanning);
            return;
        }

        selectedPlane = null;
        pendingPlane = null;
        currentWallIndex = scanData.WallCount;
        currentPolygon = null;
        measurementPointsGenerated = false;
        ResetSignalMeasurementProgress();

        Debug.Log(
            $"Automatic room scan completed. Floor={floor.position}, walls={scanData.WallCount}.",
            this
        );

        if (scanData.WallCount < 3)
        {
            ShowGeometryError("Not enough valid wall planes were selected. Scan the room again.");
            TransitionTo(RoomScanState.RoomScanning);
            return;
        }

        BuildAndShowRoomPreview();

        // If geometry validation failed, BuildAndShowRoomPreview leaves the controller
        // in the waiting state. Resume scanning so the user can try again.
        if (currentState == RoomScanState.RoomScanWaiting)
            TransitionTo(RoomScanState.RoomScanning);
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
            activeRoomShape,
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
                // In the automatic workflow, going back means scanning the room again.
                selectedPlane = null;
                pendingPlane = null;
                TransitionTo(RoomScanState.RoomScanning);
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
                RoomScanState.RoomScanning =>
                    "Walk around the room and scan the floor, walls, and ceiling. " +
                    "Choose the wall count and room shape above, then tap Build Room.",
                RoomScanState.RoomScanWaiting =>
                    "Processing the room mesh and building the room outline...",
                RoomScanState.FloorScanning =>
                    "Scan the floor and keep the camera pointed at it.",
                RoomScanState.FloorScanWaiting =>
                    "Processing floor surfaces...",
                RoomScanState.FloorSelection =>
                    "Select the correct floor surface.",
                RoomScanState.WallScanning =>
                    "Scan the walls around the room.",
                RoomScanState.WallScanWaiting =>
                    "Processing wall surfaces...",
                RoomScanState.WallSelection =>
                    "Select the correct wall surface.",
                RoomScanState.AdditionalWallsQuestion =>
                    "Do you want to scan additional walls?",
                RoomScanState.RoomPreviewConfirmation =>
                    "Review the room outline and confirm it.",
                RoomScanState.FurnitureScanning =>
                    "Scan furniture surfaces if needed.",
                RoomScanState.MeasurementPointPreview =>
                    "Review the measurement point positions.",
                RoomScanState.SignalMeasuring =>
                    "Walk to the markers to collect Wi-Fi signal measurements.",
                RoomScanState.HeatmapPreview =>
                    "Review the generated Wi-Fi heatmap.",
                RoomScanState.Completed =>
                    "The process is complete.",
                _ => string.Empty
            };
        }

        if (progressText != null)
        {
            progressText.text = currentState switch
            {
                RoomScanState.RoomScanning or RoomScanState.RoomScanWaiting =>
                    $"Room scan | Walls: {AutomaticWallCount} | Shape: " +
                    (AutomaticRoomShape == RoomShape.Rectangular ? "Rectangular" : "Custom"),
                RoomScanState.FloorScanning or RoomScanState.FloorScanWaiting or RoomScanState.FloorSelection =>
                    $"Floor: {(scanData.HasFloor ? 1 : 0)} / 1",
                RoomScanState.WallScanning or RoomScanState.WallScanWaiting or
                RoomScanState.WallSelection or RoomScanState.AdditionalWallsQuestion or
                RoomScanState.RoomPreviewConfirmation =>
                    $"Walls confirmed: {scanData.WallCount} / {config.minimumWalls}",
                RoomScanState.FurnitureScanning =>
                    "Furniture scanning",
                RoomScanState.MeasurementPointPreview =>
                    $"Measurement points: {(measurementPointGenerator != null ? measurementPointGenerator.GeneratedMarkerCount : 0)}",
                RoomScanState.SignalMeasuring =>
                    totalMeasurementPointCount > 0
                        ? $"Measured: {measuredPointCount} / {totalMeasurementPointCount} " +
                          $"({measuredPointCount * 100f / totalMeasurementPointCount:F1}%)"
                        : "Measuring Wi-Fi signal",
                RoomScanState.HeatmapPreview =>
                    "Heatmap preview",
                RoomScanState.Completed =>
                    "Completed",
                _ => string.Empty
            };
        }

        if (primaryButtonText != null)
        {
            primaryButtonText.text = currentState switch
            {
                RoomScanState.RoomScanning => "Build Room",
                RoomScanState.RoomScanWaiting => "Building...",
                RoomScanState.FloorScanning => selectedPlane != null ? "Confirm Floor" : "Finish Scan",
                RoomScanState.WallScanning => selectedPlane != null ? "Confirm Wall" : "Finish Scan",
                RoomScanState.FloorScanWaiting or RoomScanState.WallScanWaiting => "Waiting...",
                RoomScanState.FloorSelection or RoomScanState.WallSelection => string.Empty,
                RoomScanState.FurnitureScanning => "Finish Furniture Scan",
                RoomScanState.MeasurementPointPreview => "Start Measurements",
                RoomScanState.SignalMeasuring => "Finish Measurements",
                RoomScanState.HeatmapPreview => "Finish Preview",
                _ => string.Empty
            };
        }

        if (primaryButton != null)
        {
            bool isPlaneScanning =
                currentState == RoomScanState.FloorScanning ||
                currentState == RoomScanState.WallScanning;

            bool isRoomScanning = currentState == RoomScanState.RoomScanning;
            bool hasValidSelectedPlane = selectedPlane != null && selectedPlane.IsValid();
            bool canFinishScan = (isPlaneScanning || isRoomScanning) && !hasValidSelectedPlane;
            bool canConfirmPlane = isPlaneScanning && hasValidSelectedPlane;

            bool canCompleteWorkflow =
                currentState == RoomScanState.FurnitureScanning ||
                currentState == RoomScanState.MeasurementPointPreview ||
                (currentState == RoomScanState.SignalMeasuring && CanCompleteSignalMeasuring) ||
                currentState == RoomScanState.HeatmapPreview;

            primaryButton.interactable =
                canFinishScan || canConfirmPlane || canCompleteWorkflow;
        }

        if (trackingOverrideActive && currentState == RoomScanState.SignalMeasuring)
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
                IsSelectingPlane && pendingPlane != null && pendingPlane.IsValid();
        }
    }

    private bool CanGoBack()
    {
        return currentState switch
        {
            RoomScanState.RoomScanning => false,

            RoomScanState.RoomScanWaiting => false,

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
