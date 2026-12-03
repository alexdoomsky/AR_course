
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

public class RoomScanController : MonoBehaviour
{
    [Header("Configuration")]
    [SerializeField] private RoomScanConfig config;

    [Header("Main UI")]
    [SerializeField] private TMP_Text instructionText;
    [SerializeField] private TMP_Text progressText;
    [SerializeField] private TMP_Text primaryButtonText;

    [SerializeField] private Button primaryButton;
    [SerializeField] private Button backButton;

    [Header("Primary Button")]
    [SerializeField] private string finishPlaneScanButtonLabel =
    "Завершить сканирование";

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
    [SerializeField] private GameObject roomPreviewPrefab;
    [SerializeField] private Transform roomPreviewParent;
    [SerializeField] private TMP_Text roomGeometryErrorText;

    private readonly List<Button> spawnedPlaneOptionButtons = new();

    private RoomScanData scanData = new();

    private RoomScanStage currentStage =
    RoomScanStage.FloorScanning;

    private int currentWallIndex;

    private PlaneSnapshot pendingPlane;
    private PlaneSnapshot selectedPlane;

    private bool isWaitingForScanResult;
    private bool isSelectingPlane;
    private bool hasCompletedPlaneSelection;

    private RoomPreviewUI roomPreviewInstance;

    public RoomScanStage CurrentStage => currentStage;
    public RoomScanData ScanData => scanData;
    public int CurrentWallIndex => currentWallIndex;

    public PlaneSnapshot SelectedPlane => selectedPlane;
    public PlaneSnapshot PendingPlane => pendingPlane;

    public bool IsSelectingPlane => isSelectingPlane;
    public bool IsWaitingForScanResult => isWaitingForScanResult;

    public event Action<RoomScanStage> ScanFinishRequested;
    public event Action<RoomScanStage> StageChanged;

    public event Action<PlaneSnapshot> PlanePreviewChanged;
    public event Action<PlaneSnapshot> SelectedPlaneChanged;

    public event Action<IReadOnlyList<PlaneSnapshot>, RoomScanStage>
    PlaneCandidatesReady;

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

        SetPanelVisibility(planeSelectionPanel, false);
        SetPanelVisibility(additionalWallsPanel, false);

        if (roomGeometryErrorText != null)
            roomGeometryErrorText.text = string.Empty;

        ClearPlaneOptionButtons();

        UpdateUI();

        StageChanged?.Invoke(currentStage);
    }

    private void OnDestroy()
    {
        ClearPlaneOptionButtons();

        if (roomPreviewInstance != null)
        {
            roomPreviewInstance.Confirmed -= OnRoomPreviewConfirmed;
            Destroy(roomPreviewInstance.gameObject);
        }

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
    // PLANE CANDIDATES
    // ==================================================

    public void BeginPlaneSelection(
        IReadOnlyList<PlaneSnapshot> candidates)
    {
        if (!isWaitingForScanResult)
        {
            Debug.LogWarning(
                "Plane candidates received without a pending scan request.",
                this
            );

            return;
        }

        isWaitingForScanResult = false;

        if (currentStage != RoomScanStage.FloorScanning &&
            currentStage != RoomScanStage.WallScanning)
        {
            Debug.LogWarning(
                "Plane candidates received outside a plane scanning stage.",
                this
            );

            UpdateUI();
            return;
        }

        if (candidates == null || candidates.Count == 0)
        {
            Debug.LogWarning(
                "No suitable planes were found. Scan again.",
                this
            );

            UpdateUI();
            return;
        }

        if (!PopulatePlaneOptionButtons(candidates))
        {
            UpdateUI();
            return;
        }

        isSelectingPlane = true;
        hasCompletedPlaneSelection = false;
        pendingPlane = null;

        if (confirmPlaneSelectionButton != null)
            confirmPlaneSelectionButton.interactable = false;

        PlanePreviewChanged?.Invoke(null);

        // Сообщаем визуализатору, что появились новые кандидаты.
        PlaneCandidatesReady?.Invoke(candidates, currentStage);

        SetPanelVisibility(planeSelectionPanel, true);

        UpdateUI();
    }

    private bool PopulatePlaneOptionButtons(
        IReadOnlyList<PlaneSnapshot> candidates)
    {
        if (planeOptionsContent == null ||
            planeOptionButtonPrefab == null)
        {
            Debug.LogError(
                "Plane Options Content or Plane Option Button Prefab " +
                "is not assigned!",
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
                optionText.text = $"Плоскость {optionNumber + 1}";

            PlaneSnapshot capturedCandidate = candidate;

            optionButton.onClick.AddListener(
                () => SetPendingPlane(capturedCandidate)
            );

            spawnedPlaneOptionButtons.Add(optionButton);

            optionNumber++;
        }

        if (spawnedPlaneOptionButtons.Count == 0)
        {
            Debug.LogWarning(
                "No valid plane snapshots were provided.",
                this
            );

            return false;
        }

        return true;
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
        if (!isSelectingPlane)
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
        SetPanelVisibility(planeSelectionPanel, false);

        ClearPlaneOptionButtons();

        isSelectingPlane = false;
        pendingPlane = null;

        PlanePreviewChanged?.Invoke(null);

        UpdateUI();
    }

    private void OnConfirmPlaneSelectionClicked()
    {
        if (!isSelectingPlane)
            return;

        if (pendingPlane == null || !pendingPlane.IsValid())
            return;

        selectedPlane = pendingPlane;
        pendingPlane = null;

        isSelectingPlane = false;
        hasCompletedPlaneSelection = true;

        SetPanelVisibility(planeSelectionPanel, false);

        ClearPlaneOptionButtons();

        PlanePreviewChanged?.Invoke(null);
        SelectedPlaneChanged?.Invoke(selectedPlane);

        UpdateUI();
    }

    // ==================================================
    // PRIMARY BUTTON
    // ==================================================

    private void OnPrimaryButtonClicked()
    {
        switch (currentStage)
        {
            case RoomScanStage.FloorScanning:
            case RoomScanStage.WallScanning:

                if (hasCompletedPlaneSelection)
                    ConfirmCurrentPlane();
            else
                RequestScanFinish();

            break;

            case RoomScanStage.AdditionalWallsQuestion:
                break;

            case RoomScanStage.RoomPreviewConfirmation:
                break;

            case RoomScanStage.FurnitureScanning:
                // Завершение сканирования мебели будет добавлено отдельно.
                break;
        }
    }

    private void RequestScanFinish()
    {
        if (isWaitingForScanResult || isSelectingPlane)
            return;

        if (ScanFinishRequested == null)
        {
            Debug.LogError(
                "No ARPlaneScanner is subscribed to ScanFinishRequested!",
                this
            );

            return;
        }

        isWaitingForScanResult = true;

        UpdateUI();

        ScanFinishRequested.Invoke(currentStage);
    }

    private void ConfirmCurrentPlane()
    {
        if (selectedPlane == null || !selectedPlane.IsValid())
            return;

        switch (currentStage)
        {
            case RoomScanStage.FloorScanning:
                ConfirmFloor();
                break;

            case RoomScanStage.WallScanning:
                ConfirmWall();
                break;
        }
    }

    // ==================================================
    // FLOOR
    // ==================================================

    private void ConfirmFloor()
    {
        scanData.SetFloor(selectedPlane);

        pendingPlane = null;
        currentWallIndex = 0;

        if (scanData.WallCount > 0)
        {
            selectedPlane = scanData.GetWall(0);
            hasCompletedPlaneSelection = true;
        }
        else
        {
            selectedPlane = null;
            hasCompletedPlaneSelection = false;
        }

        ChangeStage(RoomScanStage.WallScanning);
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
        hasCompletedPlaneSelection = false;

        if (currentWallIndex < scanData.WallCount)
        {
            selectedPlane = scanData.GetWall(currentWallIndex);

            hasCompletedPlaneSelection =
            selectedPlane != null && selectedPlane.IsValid();

            ChangeStage(RoomScanStage.WallScanning);
            return;
        }

        if (scanData.WallCount < config.minimumWalls)
        {
            ChangeStage(RoomScanStage.WallScanning);
            return;
        }

        ChangeStage(RoomScanStage.AdditionalWallsQuestion);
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
        hasCompletedPlaneSelection = false;

        ChangeStage(RoomScanStage.WallScanning);
    }

    private void OnAdditionalWallsNoClicked()
    {
        ClearGeometryError();

        selectedPlane = null;
        pendingPlane = null;
        hasCompletedPlaneSelection = false;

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

        if (!EnsureRoomPreviewInstance())
        {
            ShowGeometryError(
                "Не удалось создать визуализацию комнаты."
            );

            return;
        }

        roomPreviewInstance.SetPolygon(polygon);
        roomPreviewInstance.SetConfirmationVisible(true);
        roomPreviewInstance.OpenFullscreen();

        ChangeStage(RoomScanStage.RoomPreviewConfirmation);
    }

    private bool EnsureRoomPreviewInstance()
    {
        if (roomPreviewInstance != null)
            return true;

        if (roomPreviewPrefab == null)
        {
            Debug.LogError(
                "Room Preview Prefab is not assigned!",
                this
            );

            return false;
        }

        GameObject instance = Instantiate(
            roomPreviewPrefab,
            roomPreviewParent
        );

        roomPreviewInstance =
        instance.GetComponentInChildren<RoomPreviewUI>(true);

        if (roomPreviewInstance == null)
        {
            Debug.LogError(
                "RoomPreviewUI component was not found in the preview prefab.",
                instance
            );

            Destroy(instance);
            return false;
        }

        roomPreviewInstance.Confirmed += OnRoomPreviewConfirmed;

        return true;
    }

    private void OnRoomPreviewConfirmed()
    {
        if (currentStage != RoomScanStage.RoomPreviewConfirmation)
            return;

        roomPreviewInstance.SetConfirmationVisible(false);
        roomPreviewInstance.CloseFullscreen();

        ChangeStage(RoomScanStage.FurnitureScanning);
    }

    private void ShowGeometryError(string message)
    {
        Debug.LogWarning(
            $"Room geometry could not be built: {message}",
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

    // ==================================================
    // BACK NAVIGATION
    // ==================================================

    private void OnBackButtonClicked()
    {
        if (isSelectingPlane)
        {
            ClosePlaneSelectionPanel();
            return;
        }

        if (isWaitingForScanResult)
            return;

        switch (currentStage)
        {
            case RoomScanStage.FloorScanning:
                break;

            case RoomScanStage.WallScanning:
                GoBackFromWallScanning();
                break;

            case RoomScanStage.AdditionalWallsQuestion:
                GoBackToLastWall();
                break;

            case RoomScanStage.RoomPreviewConfirmation:
                roomPreviewInstance.SetConfirmationVisible(false);
                roomPreviewInstance.CloseFullscreen();

                ChangeStage(
                    RoomScanStage.AdditionalWallsQuestion
                );
                break;

            case RoomScanStage.FurnitureScanning:
                ChangeStage(
                    RoomScanStage.AdditionalWallsQuestion
                );
                break;
        }
    }

    private void GoBackFromWallScanning()
    {
        if (currentWallIndex <= 0)
        {
            selectedPlane = scanData.floor;
            pendingPlane = null;

            hasCompletedPlaneSelection =
            selectedPlane != null && selectedPlane.IsValid();

            ChangeStage(RoomScanStage.FloorScanning);
            return;
        }

        currentWallIndex--;

        selectedPlane = scanData.GetWall(currentWallIndex);
        pendingPlane = null;

        hasCompletedPlaneSelection =
        selectedPlane != null && selectedPlane.IsValid();

        ChangeStage(RoomScanStage.WallScanning);
    }

    private void GoBackToLastWall()
    {
        if (scanData.WallCount <= 0)
        {
            selectedPlane = scanData.floor;

            hasCompletedPlaneSelection =
            selectedPlane != null && selectedPlane.IsValid();

            ChangeStage(RoomScanStage.FloorScanning);
            return;
        }

        currentWallIndex = scanData.WallCount - 1;

        selectedPlane = scanData.GetWall(currentWallIndex);
        pendingPlane = null;

        hasCompletedPlaneSelection =
        selectedPlane != null && selectedPlane.IsValid();

        ChangeStage(RoomScanStage.WallScanning);
    }

    // ==================================================
    // STAGE MANAGEMENT
    // ==================================================

    private void ChangeStage(RoomScanStage newStage)
    {
        currentStage = newStage;

        isWaitingForScanResult = false;
        isSelectingPlane = false;
        pendingPlane = null;

        SetPanelVisibility(planeSelectionPanel, false);

        SetPanelVisibility(
            additionalWallsPanel,
            currentStage == RoomScanStage.AdditionalWallsQuestion
        );

        ClearPlaneOptionButtons();

        PlanePreviewChanged?.Invoke(null);
        SelectedPlaneChanged?.Invoke(selectedPlane);

        UpdateUI();

        StageChanged?.Invoke(currentStage);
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
            instructionText.text = currentStage switch
            {
                RoomScanStage.FloorScanning =>
                config.floorInstruction,

                RoomScanStage.WallScanning =>
                config.wallInstruction,

                RoomScanStage.AdditionalWallsQuestion =>
                string.Empty,

                RoomScanStage.RoomPreviewConfirmation =>
                "Проверьте геометрию комнаты и подтвердите её.",

                RoomScanStage.FurnitureScanning =>
                config.furnitureInstruction,

                _ => string.Empty
            };
        }

        if (progressText != null)
        {
            progressText.text = currentStage switch
            {
                RoomScanStage.FloorScanning =>
                string.Format(
                    config.floorProgressFormat,
                    scanData.HasFloor ? 1 : 0
                ),

                RoomScanStage.WallScanning =>
                string.Format(
                    config.wallProgressFormat,
                    scanData.WallCount,
                    config.minimumWalls
                ),

                RoomScanStage.AdditionalWallsQuestion =>
                string.Format(
                    config.wallProgressFormat,
                    scanData.WallCount,
                    config.minimumWalls
                ),

                RoomScanStage.RoomPreviewConfirmation =>
                string.Format(
                    config.wallProgressFormat,
                    scanData.WallCount,
                    config.minimumWalls
                ),

                RoomScanStage.FurnitureScanning =>
                config.furnitureProgressFormat,

                _ => string.Empty
            };
        }

        if (primaryButtonText != null)
        {
            primaryButtonText.text = currentStage switch
            {
                RoomScanStage.FloorScanning =>
                hasCompletedPlaneSelection
                ? config.confirmFloorButton
                : finishPlaneScanButtonLabel,

                RoomScanStage.WallScanning =>
                hasCompletedPlaneSelection
                ? config.confirmWallButton
                : finishPlaneScanButtonLabel,

                RoomScanStage.AdditionalWallsQuestion =>
                string.Empty,

                RoomScanStage.RoomPreviewConfirmation =>
                string.Empty,

                RoomScanStage.FurnitureScanning =>
                config.finishFurnitureButton,

                _ => string.Empty
            };
        }

        if (primaryButton != null)
        {
            bool isPlaneStage =
            currentStage == RoomScanStage.FloorScanning ||
            currentStage == RoomScanStage.WallScanning;

            bool canFinishScan =
            isPlaneStage &&
            !hasCompletedPlaneSelection &&
            !isWaitingForScanResult &&
            !isSelectingPlane;

            bool canConfirmPlane =
            isPlaneStage &&
            hasCompletedPlaneSelection &&
            selectedPlane != null &&
            selectedPlane.IsValid() &&
            !isSelectingPlane &&
            !isWaitingForScanResult;

            primaryButton.interactable =
            canFinishScan || canConfirmPlane;
        }

        if (backButton != null)
        {
            backButton.interactable =
            currentStage != RoomScanStage.FloorScanning ||
            isSelectingPlane;
        }

        if (confirmPlaneSelectionButton != null)
        {
            confirmPlaneSelectionButton.interactable =
            isSelectingPlane &&
            pendingPlane != null &&
            pendingPlane.IsValid();
        }
    }

    private void SetPanelVisibility(
        GameObject panel,
        bool visible)
    {
        if (panel != null)
            panel.SetActive(visible);
    }
}
