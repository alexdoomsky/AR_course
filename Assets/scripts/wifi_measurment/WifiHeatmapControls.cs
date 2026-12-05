using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Панель управления тепловой картой: порог сигнала, высота отсечения / среза,
/// переключатель "срез". Панель показывается только пока видна тепловая карта.
/// Все поля, кроме heatmap, необязательные.
/// </summary>
public class WifiHeatmapControls : MonoBehaviour
{
    [SerializeField] private WifiHeatmapVolume heatmap;

    [Header("Panel")]
    [SerializeField] private GameObject panelRoot;

    [Header("Threshold (показывать не хуже X dBm)")]
    [SerializeField] private Slider thresholdSlider;
    [SerializeField] private TMP_Text thresholdLabel;

    [Header("Height (отсечение сверху / высота среза)")]
    [SerializeField] private Slider heightSlider;
    [SerializeField] private TMP_Text heightLabel;

    [Header("Slice")]
    [SerializeField] private Toggle sliceToggle;

    private void Awake()
    {
        if (heatmap == null)
        {
            Debug.LogError(
                "WifiHeatmapControls: heatmap is not assigned.",
                this
            );

            enabled = false;
            return;
        }

        if (panelRoot != null &&
            (panelRoot == gameObject ||
            transform.IsChildOf(panelRoot.transform)))
        {
            Debug.LogError(
                "WifiHeatmapControls: this script must be on an object that " +
                "stays active (e.g. Canvas root), not on Panel Root itself " +
                "or its child. Otherwise the panel hides itself and never returns.",
                this
            );
        }

        if (thresholdSlider != null)
        {
            thresholdSlider.wholeNumbers = true;
            thresholdSlider.onValueChanged.AddListener(OnThresholdChanged);
        }

        if (heightSlider != null)
            heightSlider.onValueChanged.AddListener(OnHeightChanged);

        if (sliceToggle != null)
            sliceToggle.onValueChanged.AddListener(OnSliceChanged);
    }

    private void OnEnable()
    {
        if (heatmap == null)
            return;

        heatmap.Rebuilt += SyncFromHeatmap;
        heatmap.VisibilityChanged += OnVisibilityChanged;
    }

    private void Start()
    {
        OnVisibilityChanged(heatmap.IsVisible);

        if (heatmap.HasData)
            SyncFromHeatmap();
    }

    private void OnDisable()
    {
        if (heatmap == null)
            return;

        heatmap.Rebuilt -= SyncFromHeatmap;
        heatmap.VisibilityChanged -= OnVisibilityChanged;
    }

    private void OnDestroy()
    {
        if (thresholdSlider != null)
            thresholdSlider.onValueChanged.RemoveListener(OnThresholdChanged);

        if (heightSlider != null)
            heightSlider.onValueChanged.RemoveListener(OnHeightChanged);

        if (sliceToggle != null)
            sliceToggle.onValueChanged.RemoveListener(OnSliceChanged);
    }

    private void OnVisibilityChanged(bool visible)
    {
        if (panelRoot != null)
            panelRoot.SetActive(visible);
    }

    private void SyncFromHeatmap()
    {
        if (thresholdSlider != null)
        {
            thresholdSlider.minValue = Mathf.Floor(heatmap.MinDbm);
            thresholdSlider.maxValue = Mathf.Ceil(heatmap.MaxDbm);
            thresholdSlider.SetValueWithoutNotify(thresholdSlider.minValue);
        }

        if (heightSlider != null)
        {
            heightSlider.minValue = 0.1f;
            heightSlider.maxValue = heatmap.VolumeHeight;
            heightSlider.SetValueWithoutNotify(heatmap.VolumeHeight);
        }

        if (sliceToggle != null)
            sliceToggle.SetIsOnWithoutNotify(heatmap.SliceMode);

        UpdateLabels();
    }

    private void OnThresholdChanged(float value)
    {
        heatmap.SetShowFromDbm(value);
        UpdateLabels();
    }

    private void OnHeightChanged(float value)
    {
        heatmap.SetClipHeightMeters(value);
        UpdateLabels();
    }

    private void OnSliceChanged(bool isOn)
    {
        heatmap.SetSliceMode(isOn);
        UpdateLabels();
    }

    private void UpdateLabels()
    {
        if (thresholdLabel != null && thresholdSlider != null)
        {
            thresholdLabel.text =
            $"Показывать от {thresholdSlider.value:F0} dBm";
        }

        if (heightLabel != null && heightSlider != null)
        {
            heightLabel.text = heatmap.SliceMode
            ? $"Высота среза: {heightSlider.value:F2} м"
            : $"Отсечь выше: {heightSlider.value:F2} м";
        }
    }
}
