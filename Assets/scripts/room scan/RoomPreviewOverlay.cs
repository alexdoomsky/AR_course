using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Пассивно наполняет превью комнаты (миникарту и полноэкранный план):
/// - маркеры измерений (цвет зависит от состояния);
/// - после построения тепловой карты ее горизонтальный срез.
///
/// Ничего не управляет, только слушает состояние сканирования и данные.
/// Вешать на любой всегда активный объект (не на панель превью).
/// </summary>
public class RoomPreviewOverlay : MonoBehaviour
{
    private const string LogTag = "[PREVIEW OVERLAY]";

    [Header("References")]
    [SerializeField] private RoomScanController scanController;
    [SerializeField] private MeasurementPointGenerator pointGenerator;
    [SerializeField] private RoomPreviewUI previewUI;
    [Tooltip("Optional. Without it markers are shown but the plan heatmap is not.")]
    [SerializeField] private WifiHeatmapVolume heatmap;

    [Header("Debug")]
    [SerializeField] private bool verboseLogs = true;

    [Header("Refresh")]
    [SerializeField, Min(0.05f)] private float refreshInterval = 0.25f;

    [Header("Marker Colors")]
    [SerializeField] private Color notMeasuredColor =
    new Color(0.85f, 0.85f, 0.85f, 1f);

    [SerializeField] private Color measuringColor =
    new Color(1f, 0.85f, 0.1f, 1f);

    [SerializeField] private Color measuredColor =
    new Color(0.2f, 0.9f, 0.4f, 1f);

    [SerializeField] private Color invalidColor =
    new Color(0.95f, 0.2f, 0.2f, 1f);

    [Tooltip("Color of measured points while the heatmap is shown on the plan.")]
    [SerializeField] private Color measuredOnHeatmapColor = Color.white;

    private struct ColumnInfo
    {
        public Vector2 position;
        public int total;
        public int measured;
        public bool measuring;
        public bool invalid;
    }

    private readonly List<ColumnInfo> columns = new();
    private readonly Dictionary<long, int> columnIndexByKey = new();
    private readonly List<PreviewMarkerDot> dots = new();

    private bool markersActive;
    private bool heatmapActive;
    private float nextRefreshTime;
    private int lastSignature = int.MinValue;

    private void Awake()
    {
        if (scanController == null ||
            pointGenerator == null ||
            previewUI == null)
        {
            Debug.LogError(
                $"{LogTag} Missing references.",
                this
            );

            enabled = false;
            return;
        }

        Log(
            $"Initialized. Heatmap assigned: {heatmap != null}."
        );
    }

    private void Log(string message)
    {
        if (verboseLogs)
            Debug.Log($"{LogTag} {message}", this);
    }

    private void OnEnable()
    {
        scanController.StateChanged += OnStateChanged;

        if (heatmap != null)
            heatmap.Rebuilt += OnHeatmapRebuilt;
    }

    private void Start()
    {
        OnStateChanged(scanController.CurrentState);
    }

    private void OnDisable()
    {
        scanController.StateChanged -= OnStateChanged;

        if (heatmap != null)
            heatmap.Rebuilt -= OnHeatmapRebuilt;
    }

    private void Update()
    {
        if (!markersActive || Time.unscaledTime < nextRefreshTime)
            return;

        nextRefreshTime = Time.unscaledTime + refreshInterval;

        RefreshMarkers();
    }

    private void OnStateChanged(RoomScanState state)
    {
        markersActive =
        state == RoomScanState.MeasurementPointPreview ||
        state == RoomScanState.SignalMeasuring ||
        state == RoomScanState.HeatmapPreview ||
        state == RoomScanState.Completed;

        heatmapActive = state == RoomScanState.HeatmapPreview;

        Log(
            $"State -> {state}. markersActive={markersActive}, " +
            $"heatmapActive={heatmapActive}, " +
            $"markers={pointGenerator.GeneratedMarkerCount}."
        );

        // Заставляем маркеры перерисоваться (цвет измеренных зависит от карты).
        lastSignature = int.MinValue;

        if (!markersActive)
            previewUI.ClearMarkers();
        else
            RefreshMarkers();

        // Карту на плане показываем только пока она актуальна.
        // Если расчет уже завершился (маленькая комната считается за один кадр),
        // подставляем сетку сразу, иначе ее подставит OnHeatmapRebuilt.
        previewUI.ClearHeatmap();

        if (heatmapActive)
            ApplyHeatmapGrid();
    }

    private void OnHeatmapRebuilt()
    {
        if (!heatmapActive)
            return;

        ApplyHeatmapGrid();

        lastSignature = int.MinValue;
        RefreshMarkers();
    }

    private void ApplyHeatmapGrid()
    {
        if (heatmap == null)
        {
            Log("Heatmap reference is not assigned, plan heatmap skipped.");
            return;
        }

        if (heatmap.PreviewGrid == null)
        {
            Log("Heatmap preview grid is not ready yet.");
            return;
        }

        Log(
            $"Applying heatmap grid " +
            $"{heatmap.PreviewGrid.resX}x{heatmap.PreviewGrid.resZ}."
        );

        previewUI.SetHeatmapGrid(heatmap.PreviewGrid);
    }

    private void RefreshMarkers()
    {
        PlaneSnapshot floor =
        scanController.ScanData != null
        ? scanController.ScanData.floor
        : null;

        if (floor == null || !floor.IsValid())
        {
            Log("Floor snapshot is not valid, markers skipped.");
            return;
        }

        var markers = pointGenerator.GeneratedMarkers;

        // Собираем маркеры по колоннам: при нескольких слоях высоты
        // они лежат друг над другом, на плане им нужна одна точка.
        columns.Clear();
        columnIndexByKey.Clear();

        Quaternion inverseRotation = Quaternion.Inverse(floor.rotation);

        int signature = markers.Count;

        for (int i = 0; i < markers.Count; i++)
        {
            MeasurementPointMarker marker = markers[i];

            if (marker == null)
                continue;

            Vector3 local = inverseRotation *
            (marker.transform.position - floor.position);

            // Ключ колонны: координаты с точностью до сантиметра.
            long key =
            ((long)Mathf.RoundToInt(local.x * 100f) << 32) ^
            (uint)Mathf.RoundToInt(local.z * 100f);

            if (!columnIndexByKey.TryGetValue(key, out int index))
            {
                index = columns.Count;
                columnIndexByKey.Add(key, index);

                columns.Add(new ColumnInfo
                {
                    position = new Vector2(local.x, local.z)
                });
            }

            ColumnInfo info = columns[index];

            info.total++;

            switch (marker.CurrentState)
            {
                case MeasurementPointState.Measured:
                    info.measured++;
                    break;

                case MeasurementPointState.Measuring:
                    info.measuring = true;
                    break;

                case MeasurementPointState.Invalid:
                    info.invalid = true;
                    break;
            }

            columns[index] = info;

            signature = signature * 31 + (int)marker.CurrentState;
        }

        signature = signature * 31 + (heatmapActive ? 1 : 0);

        if (signature == lastSignature)
            return;

        lastSignature = signature;

        dots.Clear();

        foreach (ColumnInfo info in columns)
        {
            Color color;

            if (info.measuring)
                color = measuringColor;
            else if (info.invalid)
                color = invalidColor;
            else if (info.measured == info.total)
                color = heatmapActive ? measuredOnHeatmapColor : measuredColor;
            else
                color = notMeasuredColor;

            dots.Add(new PreviewMarkerDot
            {
                position = info.position,
                color = color
            });
        }

        Log(
            $"Pushed {dots.Count} marker dots " +
            $"({markers.Count} markers) to the preview."
        );

        previewUI.SetMarkers(dots);
    }
}
