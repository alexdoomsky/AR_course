using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class MeasurementPointSettingsUI : MonoBehaviour
{
    private const int MaxLayers = 3;
    private const int SettingRowsCount = 8;

    private const int RectangularRoomRow = 0;
    private const int WallCountRow = 1;
    private const int SkipFurnitureRow = 2;
    private const int GridSpacingRow = 3;
    private const int LayersCountRow = 4;
    private const int FirstLayerRow = 5;

    [Header("Configuration")]
    [SerializeField] private MeasurementPointConfig pointConfig;
    [SerializeField] private RoomScanConfig roomConfig;

    [Header("Room Settings")]
    [SerializeField] private Toggle rectangularRoomToggle;
    [SerializeField] private Button wallCountMinusButton;
    [SerializeField] private Button wallCountPlusButton;
    [SerializeField] private TMP_Text wallCountValueText;

    [Header("General Settings")]
    [SerializeField] private Toggle skipFurnitureToggle;
    [SerializeField] private TMP_InputField gridSpacingInput;

    [Header("Layer Count")]
    [SerializeField] private Button layersCountMinusButton;
    [SerializeField] private Button layersCountPlusButton;
    [SerializeField] private TMP_Text layersCountValueText;

    [Header("Layer Settings")]
    [SerializeField] private GameObject[] layerRows = new GameObject[MaxLayers];
    [SerializeField] private TMP_InputField[] layerHeightInputs =
        new TMP_InputField[MaxLayers];

    [Header("Actions")]
    [SerializeField] private Button resetButton;

    [Header("Row Backgrounds")]
    [Tooltip("Order: rectangular, wall count, skip furniture, grid spacing, layers count, layer 1-5.")]
    [SerializeField] private Image[] rowBackgrounds =
        new Image[SettingRowsCount];

    [SerializeField] private Sprite defaultPanelSprite;
    [SerializeField] private Sprite modifiedPanelSprite;

    [Header("Checkbox Sprites")]
    [SerializeField] private Sprite checkboxOffSprite;
    [SerializeField] private Sprite checkboxOnSprite;

    private MeasurementPointSettingsData settings;
    private MeasurementPointSettingsData defaults;

    private bool initialized;

    private UnityAction<string> gridSpacingEndEditListener;
    private UnityAction<string>[] layerEndEditListeners =
        new UnityAction<string>[MaxLayers];

    private void Start()
    {
        Initialize();
    }

    private void OnDestroy()
    {
        RemoveListeners();
    }

    private void Initialize()
    {
        if (!ValidateReferences())
        {
            enabled = false;
            return;
        }

        settings = MeasurementPointSettingsStorage.Load(
            pointConfig,
            roomConfig
        );

        defaults = MeasurementPointSettingsStorage.CreateDefaults(
            pointConfig,
            roomConfig
        );

        SetupInputs();

        rectangularRoomToggle.SetIsOnWithoutNotify(settings.rectangularRoom);
        skipFurnitureToggle.SetIsOnWithoutNotify(settings.skipFurniture);

        gridSpacingInput.SetTextWithoutNotify(FormatFloat(settings.gridSpacing));

        UpdateWallCountUI();
        UpdateLayersCountUI();

        for (int i = 0; i < MaxLayers; i++)
        {
            bool layerExists = i < settings.layersCount;
            layerRows[i].SetActive(layerExists);

            float height = i < settings.measurementHeights.Length
                ? settings.measurementHeights[i]
                : 1.0f;

            layerHeightInputs[i].SetTextWithoutNotify(FormatFloat(height));
        }

        MeasurementPointSettingsStorage.ApplyToRoomScanConfig(
            settings,
            roomConfig
        );

        RegisterListeners();

        initialized = true;
        UpdateRowVisuals();
        UpdateCheckboxSprites();
        UpdateButtonStates();
    }

    private bool ValidateReferences()
    {
        if (pointConfig == null || roomConfig == null)
        {
            Debug.LogError(
                "MeasurementPointSettingsUI: configs are not assigned.",
                this
            );
            return false;
        }

        if (rectangularRoomToggle == null ||
            wallCountMinusButton == null ||
            wallCountPlusButton == null ||
            wallCountValueText == null ||
            skipFurnitureToggle == null ||
            gridSpacingInput == null ||
            layersCountMinusButton == null ||
            layersCountPlusButton == null ||
            layersCountValueText == null)
        {
            Debug.LogError(
                "MeasurementPointSettingsUI: one or more settings controls are not assigned.",
                this
            );
            return false;
        }

        if (layerRows == null || layerRows.Length != MaxLayers ||
            layerHeightInputs == null || layerHeightInputs.Length != MaxLayers)
        {
            Debug.LogError(
                "MeasurementPointSettingsUI: exactly five layer rows and inputs are required.",
                this
            );
            return false;
        }

        if (rowBackgrounds == null || rowBackgrounds.Length != SettingRowsCount)
        {
            Debug.LogError(
                "MeasurementPointSettingsUI: exactly ten row backgrounds are required.",
                this
            );
            return false;
        }

        for (int i = 0; i < MaxLayers; i++)
        {
            if (layerRows[i] == null || layerHeightInputs[i] == null)
            {
                Debug.LogError(
                    $"MeasurementPointSettingsUI: layer {i + 1} references are missing.",
                    this
                );
                return false;
            }
        }

        for (int i = 0; i < SettingRowsCount; i++)
        {
            if (rowBackgrounds[i] == null)
            {
                Debug.LogError(
                    $"MeasurementPointSettingsUI: row background {i} is not assigned.",
                    this
                );
                return false;
            }
        }

        if (defaultPanelSprite == null || modifiedPanelSprite == null)
        {
            Debug.LogError(
                "MeasurementPointSettingsUI: default/modified panel sprites are not assigned.",
                this
            );
            return false;
        }

        return true;
    }

    private void SetupInputs()
    {
        ConfigureDecimalInput(gridSpacingInput);

        for (int i = 0; i < MaxLayers; i++)
            ConfigureDecimalInput(layerHeightInputs[i]);

        // The checkbox artwork is supplied by the two sprites, not Unity's
        // default checkmark graphic.
        rectangularRoomToggle.graphic = null;
        skipFurnitureToggle.graphic = null;
    }

    private static void ConfigureDecimalInput(TMP_InputField input)
    {
        input.contentType = TMP_InputField.ContentType.Custom;
        input.keyboardType = TouchScreenKeyboardType.DecimalPad;
        input.characterValidation = TMP_InputField.CharacterValidation.None;
    }

    private void RegisterListeners()
    {
        rectangularRoomToggle.onValueChanged.AddListener(OnRectangularRoomChanged);
        skipFurnitureToggle.onValueChanged.AddListener(OnSkipFurnitureChanged);

        wallCountMinusButton.onClick.AddListener(DecreaseWallCount);
        wallCountPlusButton.onClick.AddListener(IncreaseWallCount);

        layersCountMinusButton.onClick.AddListener(DecreaseLayersCount);
        layersCountPlusButton.onClick.AddListener(IncreaseLayersCount);

        if (resetButton != null)
            resetButton.onClick.AddListener(ResetToDefaults);

        gridSpacingEndEditListener = OnGridSpacingEndEdit;
        gridSpacingInput.onEndEdit.AddListener(gridSpacingEndEditListener);

        for (int i = 0; i < MaxLayers; i++)
        {
            int index = i;
            layerEndEditListeners[i] = value => OnLayerHeightEndEdit(index, value);
            layerHeightInputs[i].onEndEdit.AddListener(layerEndEditListeners[i]);
        }
    }

    private void RemoveListeners()
    {
        if (rectangularRoomToggle != null)
            rectangularRoomToggle.onValueChanged.RemoveListener(OnRectangularRoomChanged);

        if (skipFurnitureToggle != null)
            skipFurnitureToggle.onValueChanged.RemoveListener(OnSkipFurnitureChanged);

        if (wallCountMinusButton != null)
            wallCountMinusButton.onClick.RemoveListener(DecreaseWallCount);

        if (wallCountPlusButton != null)
            wallCountPlusButton.onClick.RemoveListener(IncreaseWallCount);

        if (layersCountMinusButton != null)
            layersCountMinusButton.onClick.RemoveListener(DecreaseLayersCount);

        if (layersCountPlusButton != null)
            layersCountPlusButton.onClick.RemoveListener(IncreaseLayersCount);

        if (resetButton != null)
            resetButton.onClick.RemoveListener(ResetToDefaults);

        if (gridSpacingInput != null && gridSpacingEndEditListener != null)
            gridSpacingInput.onEndEdit.RemoveListener(gridSpacingEndEditListener);

        if (layerHeightInputs == null)
            return;

        for (int i = 0; i < MaxLayers; i++)
        {
            if (layerHeightInputs[i] != null && layerEndEditListeners[i] != null)
                layerHeightInputs[i].onEndEdit.RemoveListener(layerEndEditListeners[i]);
        }
    }

    private void OnRectangularRoomChanged(bool value)
    {
        if (!initialized)
            return;

        settings.rectangularRoom = value;

        if (value)
            settings.wallCount = 4;

        UpdateWallCountUI();
        SaveAndRefresh();
    }

    private void OnSkipFurnitureChanged(bool value)
    {
        if (!initialized)
            return;

        settings.skipFurniture = value;
        SaveAndRefresh();
    }

    private void IncreaseWallCount()
    {
        ChangeWallCount(settings.wallCount + 1);
    }

    private void DecreaseWallCount()
    {
        ChangeWallCount(settings.wallCount - 1);
    }

    private void ChangeWallCount(int count)
    {
        if (!initialized || settings.rectangularRoom)
            return;

        settings.wallCount = Mathf.Clamp(
            count,
            MeasurementPointSettingsStorage.MinWallCount,
            MeasurementPointSettingsStorage.MaxWallCount
        );

        // A non-rectangular room can have more than four walls. Crossing
        // above four automatically switches the shape checkbox off.
        if (settings.wallCount > 4)
        {
            settings.rectangularRoom = false;
            rectangularRoomToggle.SetIsOnWithoutNotify(false);
        }

        UpdateWallCountUI();
        SaveAndRefresh();
    }

    private void UpdateWallCountUI()
    {
        if (wallCountValueText != null)
            wallCountValueText.text = settings.wallCount.ToString();

        if (wallCountMinusButton != null)
            wallCountMinusButton.interactable =
                !settings.rectangularRoom &&
                settings.wallCount > MeasurementPointSettingsStorage.MinWallCount;

        if (wallCountPlusButton != null)
            wallCountPlusButton.interactable =
                !settings.rectangularRoom &&
                settings.wallCount < MeasurementPointSettingsStorage.MaxWallCount;
    }

    private void OnGridSpacingEndEdit(string value)
    {
        if (!TryParseFloat(value, out float parsed))
            parsed = settings.gridSpacing;

        parsed = Mathf.Clamp(
            parsed,
            MeasurementPointSettingsStorage.MinGridSpacing,
            MeasurementPointSettingsStorage.MaxGridSpacing
        );

        settings.gridSpacing = parsed;
        gridSpacingInput.SetTextWithoutNotify(FormatFloat(parsed));
        SaveAndRefresh();
    }

    private void IncreaseLayersCount()
    {
        ChangeLayersCount(settings.layersCount + 1);
    }

    private void DecreaseLayersCount()
    {
        ChangeLayersCount(settings.layersCount - 1);
    }

    private void ChangeLayersCount(int count)
    {
        count = Mathf.Clamp(
            count,
            MeasurementPointSettingsStorage.MinLayersCount,
            MeasurementPointSettingsStorage.MaxLayersCount
        );

        if (count == settings.layersCount)
            return;

        float[] newHeights = new float[count];

        for (int i = 0; i < count; i++)
        {
            newHeights[i] = i < settings.measurementHeights.Length
                ? settings.measurementHeights[i]
                : 1.0f;
        }

        settings.layersCount = count;
        settings.measurementHeights = newHeights;

        for (int i = 0; i < MaxLayers; i++)
        {
            bool visible = i < count;
            layerRows[i].SetActive(visible);

            if (visible)
            {
                layerHeightInputs[i].SetTextWithoutNotify(
                    FormatFloat(settings.measurementHeights[i])
                );
            }
        }

        UpdateLayersCountUI();
        SaveAndRefresh();
    }

    private void UpdateLayersCountUI()
    {
        if (layersCountValueText != null)
            layersCountValueText.text = settings.layersCount.ToString();

        if (layersCountMinusButton != null)
            layersCountMinusButton.interactable =
                settings.layersCount > MeasurementPointSettingsStorage.MinLayersCount;

        if (layersCountPlusButton != null)
            layersCountPlusButton.interactable =
                settings.layersCount < MeasurementPointSettingsStorage.MaxLayersCount;
    }

    private void OnLayerHeightEndEdit(int index, string value)
    {
        if (index >= settings.layersCount)
            return;

        if (!TryParseFloat(value, out float parsed))
            parsed = settings.measurementHeights[index];

        parsed = Mathf.Clamp(
            parsed,
            MeasurementPointSettingsStorage.MinLayerHeight,
            MeasurementPointSettingsStorage.MaxLayerHeight
        );

        settings.measurementHeights[index] = parsed;
        layerHeightInputs[index].SetTextWithoutNotify(FormatFloat(parsed));
        SaveAndRefresh();
    }

    public void ResetToDefaults()
    {
        if (!initialized)
            return;

        settings = MeasurementPointSettingsStorage.CreateDefaults(
            pointConfig,
            roomConfig
        );

        rectangularRoomToggle.SetIsOnWithoutNotify(settings.rectangularRoom);
        skipFurnitureToggle.SetIsOnWithoutNotify(settings.skipFurniture);

        gridSpacingInput.SetTextWithoutNotify(FormatFloat(settings.gridSpacing));

        for (int i = 0; i < MaxLayers; i++)
        {
            bool visible = i < settings.layersCount;
            layerRows[i].SetActive(visible);

            float height = i < settings.measurementHeights.Length
                ? settings.measurementHeights[i]
                : 1.0f;

            layerHeightInputs[i].SetTextWithoutNotify(FormatFloat(height));
        }

        UpdateWallCountUI();
        UpdateLayersCountUI();

        MeasurementPointSettingsStorage.ApplyToRoomScanConfig(
            settings,
            roomConfig
        );

        SaveAndRefresh();
    }

    private void SaveAndRefresh()
    {
        if (!initialized)
            return;

        MeasurementPointSettingsStorage.ApplyToRoomScanConfig(
            settings,
            roomConfig
        );

        MeasurementPointSettingsStorage.Save(settings);

        UpdateRowVisuals();
        UpdateCheckboxSprites();
        UpdateButtonStates();
    }

    private void UpdateRowVisuals()
    {
        SetRowModified(
            RectangularRoomRow,
            settings.rectangularRoom != defaults.rectangularRoom
        );

        SetRowModified(
            WallCountRow,
            settings.wallCount != defaults.wallCount
        );

        SetRowModified(
            SkipFurnitureRow,
            settings.skipFurniture != defaults.skipFurniture
        );

        SetRowModified(
            GridSpacingRow,
            !Mathf.Approximately(settings.gridSpacing, defaults.gridSpacing)
        );

        SetRowModified(
            LayersCountRow,
            settings.layersCount != defaults.layersCount
        );

        for (int i = 0; i < MaxLayers; i++)
        {
            bool modified = false;

            if (i < settings.layersCount)
            {
                modified = i >= defaults.measurementHeights.Length ||
                    !Mathf.Approximately(
                        settings.measurementHeights[i],
                        defaults.measurementHeights[i]
                    );
            }

            SetRowModified(FirstLayerRow + i, modified);
        }
    }

    private void SetRowModified(int index, bool modified)
    {
        Image image = rowBackgrounds[index];
        if (image == null)
            return;

        image.sprite = modified ? modifiedPanelSprite : defaultPanelSprite;
    }

    private void UpdateCheckboxSprites()
    {
        SetCheckboxSprite(rectangularRoomToggle, settings.rectangularRoom);
        SetCheckboxSprite(skipFurnitureToggle, settings.skipFurniture);
    }

    private void SetCheckboxSprite(Toggle toggle, bool isOn)
    {
        if (toggle == null || !(toggle.targetGraphic is Image image))
            return;

        Sprite sprite = isOn ? checkboxOnSprite : checkboxOffSprite;
        if (sprite != null)
            image.sprite = sprite;
    }

    private void UpdateButtonStates()
    {
        UpdateWallCountUI();
        UpdateLayersCountUI();
    }

    private static bool TryParseFloat(string value, out float result)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result = 0f;
            return false;
        }

        value = value.Trim().Replace(',', '.');

        return float.TryParse(
            value,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out result
        );
    }

    private static string FormatFloat(float value)
    {
        return value.ToString("0.0##", CultureInfo.InvariantCulture);
    }
}
