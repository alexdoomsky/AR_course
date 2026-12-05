
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class MeasurementPointSettingsUI : MonoBehaviour
{
    private const int MaxLayers = 5;
    private const int SettingRowsCount = 8;

    private const int SkipFurnitureRow = 0;
    private const int GridSpacingRow = 1;
    private const int LayersCountRow = 2;
    private const int FirstLayerRow = 3;

    [Header("Configuration")]
    [SerializeField] private MeasurementPointConfig pointConfig;
    [SerializeField] private RoomScanConfig roomConfig;

    [Header("General Settings")]
    [SerializeField] private Toggle skipFurnitureToggle;
    [SerializeField] private TMP_InputField gridSpacingInput;
    [SerializeField] private TMP_InputField layersCountInput;

    [Header("Layer Settings")]
    [SerializeField] private GameObject[] layerRows = new GameObject[MaxLayers];
    [SerializeField] private TMP_InputField[] layerHeightInputs =
    new TMP_InputField[MaxLayers];

    [Header("Row Backgrounds")]
    [SerializeField] private Image[] rowBackgrounds =
    new Image[SettingRowsCount];

    [SerializeField] private Color defaultColor = Color.white;

    [SerializeField] private Color modifiedColor =
    new Color(1f, 0.8f, 0.8f);

    private MeasurementPointSettingsData settings;
    private MeasurementPointSettingsData defaults;

    private bool initialized;

    private UnityAction<string> gridSpacingEndEditListener;
    private UnityAction<string> layersCountEndEditListener;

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

        skipFurnitureToggle.SetIsOnWithoutNotify(
            settings.skipFurniture
        );

        gridSpacingInput.SetTextWithoutNotify(
            FormatFloat(settings.gridSpacing)
        );

        layersCountInput.SetTextWithoutNotify(
            settings.layersCount.ToString()
        );

        for (int i = 0; i < MaxLayers; i++)
        {
            bool layerExists = i < settings.layersCount;

            layerRows[i].SetActive(layerExists);

            float height = i < settings.measurementHeights.Length
            ? settings.measurementHeights[i]
            : 1.0f;

            layerHeightInputs[i].SetTextWithoutNotify(
                FormatFloat(height)
            );
        }

        MeasurementPointSettingsStorage.ApplyToRoomScanConfig(
            settings,
            roomConfig
        );

        RegisterListeners();

        initialized = true;

        UpdateRowVisuals();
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

        if (skipFurnitureToggle == null ||
            gridSpacingInput == null ||
            layersCountInput == null)
        {
            Debug.LogError(
                "MeasurementPointSettingsUI: general UI references are missing.",
                this
            );

            return false;
        }

        if (layerRows == null ||
            layerRows.Length != MaxLayers ||
            layerHeightInputs == null ||
            layerHeightInputs.Length != MaxLayers)
        {
            Debug.LogError(
                "MeasurementPointSettingsUI: exactly five layer rows and inputs are required.",
                this
            );

            return false;
        }

        if (rowBackgrounds == null ||
            rowBackgrounds.Length != SettingRowsCount)
        {
            Debug.LogError(
                "MeasurementPointSettingsUI: exactly eight row backgrounds are required.",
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

        return true;
    }

    // ==================================================
    // INPUT CONFIGURATION
    // ==================================================

    private void SetupInputs()
    {
        ConfigureDecimalInput(gridSpacingInput);
        ConfigureIntegerInput(layersCountInput);

        for (int i = 0; i < MaxLayers; i++)
            ConfigureDecimalInput(layerHeightInputs[i]);
    }

    private void ConfigureDecimalInput(TMP_InputField input)
    {
        input.contentType = TMP_InputField.ContentType.Custom;
        input.keyboardType = TouchScreenKeyboardType.DecimalPad;
        input.characterValidation =
        TMP_InputField.CharacterValidation.None;
    }

    private void ConfigureIntegerInput(TMP_InputField input)
    {
        input.contentType = TMP_InputField.ContentType.IntegerNumber;
        input.keyboardType = TouchScreenKeyboardType.NumberPad;
        input.characterValidation =
        TMP_InputField.CharacterValidation.Integer;
    }

    // ==================================================
    // EVENT LISTENERS
    // ==================================================

    private void RegisterListeners()
    {
        skipFurnitureToggle.onValueChanged.AddListener(
            OnSkipFurnitureChanged
        );

        gridSpacingEndEditListener = OnGridSpacingEndEdit;
        layersCountEndEditListener = OnLayersCountEndEdit;

        gridSpacingInput.onEndEdit.AddListener(
            gridSpacingEndEditListener
        );

        layersCountInput.onEndEdit.AddListener(
            layersCountEndEditListener
        );

        for (int i = 0; i < MaxLayers; i++)
        {
            int index = i;

            layerEndEditListeners[i] =
            value => OnLayerHeightEndEdit(index, value);

            layerHeightInputs[i].onEndEdit.AddListener(
                layerEndEditListeners[i]
            );
        }
    }

    private void RemoveListeners()
    {
        if (skipFurnitureToggle != null)
        {
            skipFurnitureToggle.onValueChanged.RemoveListener(
                OnSkipFurnitureChanged
            );
        }

        if (gridSpacingInput != null &&
            gridSpacingEndEditListener != null)
        {
            gridSpacingInput.onEndEdit.RemoveListener(
                gridSpacingEndEditListener
            );
        }

        if (layersCountInput != null &&
            layersCountEndEditListener != null)
        {
            layersCountInput.onEndEdit.RemoveListener(
                layersCountEndEditListener
            );
        }

        if (layerHeightInputs == null)
            return;

        for (int i = 0; i < MaxLayers; i++)
        {
            if (layerHeightInputs[i] == null)
                continue;

            if (layerEndEditListeners[i] != null)
            {
                layerHeightInputs[i].onEndEdit.RemoveListener(
                    layerEndEditListeners[i]
                );
            }
        }
    }

    // ==================================================
    // INPUT EVENTS
    // ==================================================

    private void OnSkipFurnitureChanged(bool value)
    {
        if (!initialized)
            return;

        settings.skipFurniture = value;

        MeasurementPointSettingsStorage.ApplyToRoomScanConfig(
            settings,
            roomConfig
        );

        SaveAndRefresh();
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

        gridSpacingInput.SetTextWithoutNotify(
            FormatFloat(parsed)
        );

        SaveAndRefresh();
    }

    private void OnLayersCountEndEdit(string value)
    {
        if (!int.TryParse(value, out int parsed))
            parsed = settings.layersCount;

        parsed = Mathf.Clamp(
            parsed,
            MeasurementPointSettingsStorage.MinLayersCount,
            MeasurementPointSettingsStorage.MaxLayersCount
        );

        ChangeLayersCount(parsed);

        layersCountInput.SetTextWithoutNotify(
            parsed.ToString()
        );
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

        layerHeightInputs[index].SetTextWithoutNotify(
            FormatFloat(parsed)
        );

        SaveAndRefresh();
    }

    // ==================================================
    // LAYERS
    // ==================================================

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

        layersCountInput.SetTextWithoutNotify(
            count.ToString()
        );

        SaveAndRefresh();
    }

    // ==================================================
    // RESET
    // ==================================================

    public void ResetToDefaults()
    {
        if (!initialized)
            return;

        settings = MeasurementPointSettingsStorage.CreateDefaults(
            pointConfig,
            roomConfig
        );

        skipFurnitureToggle.SetIsOnWithoutNotify(
            settings.skipFurniture
        );

        gridSpacingInput.SetTextWithoutNotify(
            FormatFloat(settings.gridSpacing)
        );

        layersCountInput.SetTextWithoutNotify(
            settings.layersCount.ToString()
        );

        for (int i = 0; i < MaxLayers; i++)
        {
            bool visible = i < settings.layersCount;

            layerRows[i].SetActive(visible);

            if (visible)
            {
                layerHeightInputs[i].SetTextWithoutNotify(
                    FormatFloat(settings.measurementHeights[i])
                );
            }
        }

        MeasurementPointSettingsStorage.ApplyToRoomScanConfig(
            settings,
            roomConfig
        );

        SaveAndRefresh();
    }

    // ==================================================
    // VISUAL FEEDBACK
    // ==================================================

    private void SaveAndRefresh()
    {
        if (!initialized)
            return;

        MeasurementPointSettingsStorage.Save(settings);

        UpdateRowVisuals();
    }

    private void UpdateRowVisuals()
    {
        SetRowModified(
            SkipFurnitureRow,
            settings.skipFurniture != defaults.skipFurniture
        );

        SetRowModified(
            GridSpacingRow,
            !Mathf.Approximately(
                settings.gridSpacing,
                defaults.gridSpacing
            )
        );

        SetRowModified(
            LayersCountRow,
            settings.layersCount != defaults.layersCount
        );

        for (int i = 0; i < MaxLayers; i++)
        {
            bool modified = false;

            if (i < settings.layersCount &&
                i < defaults.measurementHeights.Length)
            {
                modified = !Mathf.Approximately(
                    settings.measurementHeights[i],
                    defaults.measurementHeights[i]
                );
            }
            else if (i < settings.layersCount)
            {
                modified = true;
            }

            SetRowModified(
                FirstLayerRow + i,
                modified
            );
        }
    }

    private void SetRowModified(int index, bool modified)
    {
        if (rowBackgrounds[index] == null)
            return;

        rowBackgrounds[index].color =
        modified ? modifiedColor : defaultColor;
    }

    // ==================================================
    // HELPERS
    // ==================================================

    private static bool TryParseFloat(
        string value,
        out float result)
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
        return value.ToString(
            "0.0##",
            CultureInfo.InvariantCulture
        );
    }
}
