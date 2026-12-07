using System;
using System.Collections;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Собирает замеры с маркеров, интерполирует их (IDW) в 3D-текстуру
/// и управляет материалом с raymarching-шейдером WifiMapping/HeatmapVolume.
///
/// Вешается на Cube с MeshRenderer (Cube должен лежать в корне сцены, без родителя со scale).
/// Работает только в состоянии RoomScanState.HeatmapPreview.
///
/// Все вычисления идут в системе координат пола (floor.position / floor.rotation),
/// той же, в которой строится полигон комнаты и генерируются маркеры.
/// </summary>
public class WifiHeatmapVolume : MonoBehaviour
{
    private const string LogTag = "[HEATMAP]";

    private static readonly int VolumeId = Shader.PropertyToID("_Volume");
    private static readonly int RampId = Shader.PropertyToID("_Ramp");
    private static readonly int DensityId = Shader.PropertyToID("_Density");
    private static readonly int StepsId = Shader.PropertyToID("_Steps");
    private static readonly int ValueMinId = Shader.PropertyToID("_ValueMin");
    private static readonly int ClipHeightId = Shader.PropertyToID("_ClipHeight");
    private static readonly int SliceModeId = Shader.PropertyToID("_SliceMode");
    private static readonly int ContourCountId = Shader.PropertyToID("_ContourCount");

    [Header("References")]
    [SerializeField] private RoomScanController scanController;
    [SerializeField] private MeasurementPointGenerator pointGenerator;
    [Tooltip("Renderer куба с материалом на шейдере WifiMapping/HeatmapVolume. " +
    "Если не указан, берётся с этого объекта.")]
    [SerializeField] private Renderer volumeRenderer;
    [SerializeField] private TMP_Text legendText;

    [Header("Volume")]
    [Tooltip("Размер вокселя в метрах.")]
    [SerializeField, Min(0.05f)] private float voxelSize = 0.1f;
    [SerializeField, Range(16, 128)] private int maxResolution = 64;
    [Tooltip("Высота объёма от пола, м.")]
    [SerializeField, Min(0.5f)] private float roomHeight = 2.5f;
    [SerializeField, Min(0f)] private float boundsPadding = 0.05f;

    [Header("Interpolation (IDW)")]
    [SerializeField, Range(1f, 4f)] private float power = 2f;
    [Tooltip("Максимальный радиус влияния замера, м. 0 = без ограничения. " +
    "Если рядом нет замеров, берётся ближайший.")]
    [SerializeField, Min(0f)] private float maxRadius = 2.5f;
    [Tooltip("Диапазон цветов берётся из реальных замеров (контрастнее), " +
    "иначе используются Min/Max Dbm ниже.")]
    [SerializeField] private bool autoRange = true;
    [SerializeField] private float minDbm = -90f;
    [SerializeField] private float maxDbm = -30f;
    [SerializeField, Min(1f)] private float minAutoRangeSpan = 10f;
    [Tooltip("Сколько миллисекунд за кадр можно тратить на расчёт сетки.")]
    [SerializeField, Min(1f)] private float timeBudgetMs = 8f;

    [Header("Appearance")]
    [SerializeField] private Gradient gradient = CreateDefaultGradient();
    [SerializeField, Range(0.1f, 20f)] private float density = 5f;
    [SerializeField, Range(8, 96)] private int steps = 40;
    [SerializeField, Range(0, 20)] private int contourCount = 0;

    private Texture3D volumeTexture;
    private Texture2D rampTexture;
    private Material volumeMaterial;
    private Coroutine buildRoutine;

    // Замеры в локальных координатах пола.
    private Vector3[] samplePos = Array.Empty<Vector3>();
    private float[] sampleDbm = Array.Empty<float>();
    private int sampleCount;
    private bool flatMode;

    private float usedMinDbm = -90f;
    private float usedMaxDbm = -30f;
    private float volumeHeight = 2.5f;

    private float showFromNorm;
    private float clip01 = 1f;
    private bool sliceMode;

    public event Action Rebuilt;
    public event Action<bool> VisibilityChanged;

    public bool IsVisible => volumeRenderer != null && volumeRenderer.enabled;
    public bool IsBuilding => buildRoutine != null;
    public bool HasData => volumeTexture != null && sampleCount > 0;

    public float MinDbm => usedMinDbm;
    public float MaxDbm => usedMaxDbm;
    public float VolumeHeight => volumeHeight;
    public bool SliceMode => sliceMode;

    /// <summary>
    /// Горизонтальный срез карты для плана комнаты (миникарта). null, пока карта не построена.
    /// </summary>
    public PreviewHeatmapGrid PreviewGrid { get; private set; }

    /// <summary>Ошибки leave-one-out: убираем замер, предсказываем его по остальным.</summary>
    public float LooMae { get; private set; } = float.NaN;
    public float LooRmse { get; private set; } = float.NaN;
    public int LooCount { get; private set; }

    // ==================================================
    // LIFECYCLE
    // ==================================================

    private void Awake()
    {
        if (volumeRenderer == null)
            volumeRenderer = GetComponent<Renderer>();

        if (scanController == null ||
            pointGenerator == null ||
            volumeRenderer == null)
        {
            Debug.LogError(
                $"{LogTag} Missing references.",
                this
            );

            enabled = false;
            return;
        }

        volumeMaterial = volumeRenderer.material;
        volumeHeight = roomHeight;

        BuildRampTexture();
        ApplyAppearance();

        volumeRenderer.enabled = false;
    }

    private void OnEnable()
    {
        if (scanController != null)
            scanController.StateChanged += OnStateChanged;
    }

    private void Start()
    {
        if (scanController != null)
            OnStateChanged(scanController.CurrentState);
    }

    private void OnDisable()
    {
        if (scanController != null)
            scanController.StateChanged -= OnStateChanged;

        StopBuild();
    }

    private void OnDestroy()
    {
        if (volumeTexture != null)
            Destroy(volumeTexture);

        if (rampTexture != null)
            Destroy(rampTexture);

        if (volumeMaterial != null)
            Destroy(volumeMaterial);
    }

    private void OnStateChanged(RoomScanState state)
    {
        if (state == RoomScanState.HeatmapPreview)
        {
            Debug.Log($"{LogTag} HeatmapPreview entered, building...", this);

            Rebuild();
        }
        else
        {
            StopBuild();
            PreviewGrid = null;
            SetVisible(false);
        }
    }

    // ==================================================
    // PUBLIC API (для UI)
    // ==================================================

    public void Rebuild()
    {
        StopBuild();

        PreviewGrid = null;
        buildRoutine = StartCoroutine(BuildRoutine());
    }

    /// <summary>Показывать только значения не хуже указанного (dBm).</summary>
    public void SetShowFromDbm(float dbm)
    {
        showFromNorm = Mathf.InverseLerp(usedMinDbm, usedMaxDbm, dbm);
        ApplyAppearance();
    }

    /// <summary>Высота, выше которой объём отсекается (в слайсе: высота среза), м.</summary>
    public void SetClipHeightMeters(float meters)
    {
        clip01 = volumeHeight > 0.01f
        ? Mathf.Clamp(meters / volumeHeight, 0.02f, 1f)
        : 1f;

        ApplyAppearance();
    }

    public float GetClipHeightMeters()
    {
        return clip01 * volumeHeight;
    }

    public void SetSliceMode(bool enabledSlice)
    {
        sliceMode = enabledSlice;
        ApplyAppearance();
    }

    public void SetContourCount(int count)
    {
        contourCount = Mathf.Clamp(count, 0, 20);
        ApplyAppearance();
    }

    // ==================================================
    // BUILD
    // ==================================================

    private void StopBuild()
    {
        if (buildRoutine == null)
            return;

        StopCoroutine(buildRoutine);
        buildRoutine = null;
    }

    private IEnumerator BuildRoutine()
    {
        PlaneSnapshot floor =
        scanController.ScanData != null
        ? scanController.ScanData.floor
        : null;

        RoomPolygon polygon = scanController.CurrentPolygon;

        if (floor == null || !floor.IsValid() ||
            polygon == null || !polygon.IsValid)
        {
            Debug.LogWarning(
                $"{LogTag} Floor or room polygon is not available.",
                this
            );

            SetVisible(false);
            buildRoutine = null;
            yield break;
        }

        if (!CollectSamples(floor))
        {
            Debug.LogWarning(
                $"{LogTag} No measured points. Heatmap was not built.",
                this
            );

            SetVisible(false);
            buildRoutine = null;
            yield break;
        }

        // ---------- Диапазон значений ----------
        float lo = float.PositiveInfinity;
        float hi = float.NegativeInfinity;

        for (int i = 0; i < sampleCount; i++)
        {
            lo = Mathf.Min(lo, sampleDbm[i]);
            hi = Mathf.Max(hi, sampleDbm[i]);
        }

        if (autoRange)
        {
            if (hi - lo < minAutoRangeSpan)
            {
                float mid = (lo + hi) * 0.5f;
                lo = mid - minAutoRangeSpan * 0.5f;
                hi = mid + minAutoRangeSpan * 0.5f;
            }

            usedMinDbm = lo;
            usedMaxDbm = hi;
        }
        else
        {
            usedMinDbm = minDbm;
            usedMaxDbm = Mathf.Max(maxDbm, minDbm + 1f);
        }

        float range = Mathf.Max(0.001f, usedMaxDbm - usedMinDbm);

        // ---------- Границы объёма (локальные координаты пола) ----------
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity;
        float maxZ = float.NegativeInfinity;

        foreach (Vector2 vertex in polygon.vertices)
        {
            minX = Mathf.Min(minX, vertex.x);
            maxX = Mathf.Max(maxX, vertex.x);
            minZ = Mathf.Min(minZ, vertex.y);
            maxZ = Mathf.Max(maxZ, vertex.y);
        }

        minX -= boundsPadding;
        maxX += boundsPadding;
        minZ -= boundsPadding;
        maxZ += boundsPadding;

        Vector3 size = new Vector3(
            maxX - minX,
            roomHeight,
            maxZ - minZ
        );

        int resX = Mathf.Clamp(Mathf.CeilToInt(size.x / voxelSize), 4, maxResolution);
        int resY = Mathf.Clamp(Mathf.CeilToInt(size.y / voxelSize), 4, maxResolution);
        int resZ = Mathf.Clamp(Mathf.CeilToInt(size.z / voxelSize), 4, maxResolution);

        // ---------- Один слой высоты -> считаем в 2D ----------
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;

        for (int i = 0; i < sampleCount; i++)
        {
            minY = Mathf.Min(minY, samplePos[i].y);
            maxY = Mathf.Max(maxY, samplePos[i].y);
        }

        flatMode = (maxY - minY) < 0.05f;

        // ---------- Маска комнаты по колонкам ----------
        bool[] insideColumn = new bool[resX * resZ];

        for (int z = 0; z < resZ; z++)
        {
            float pz = minZ + (z + 0.5f) * size.z / resZ;

            for (int x = 0; x < resX; x++)
            {
                float px = minX + (x + 0.5f) * size.x / resX;

                insideColumn[x + z * resX] = IsPointInsidePolygon(
                    new Vector2(px, pz),
                                                                  polygon.vertices
                );
            }
        }

        // ---------- Интерполяция ----------
        byte[] data = new byte[resX * resY * resZ * 4];
        float[] columnCache = new float[resX];

        Stopwatch stopwatch = Stopwatch.StartNew();

        for (int z = 0; z < resZ; z++)
        {
            float pz = minZ + (z + 0.5f) * size.z / resZ;

            for (int y = 0; y < resY; y++)
            {
                float py = (y + 0.5f) * size.y / resY;

                for (int x = 0; x < resX; x++)
                {
                    float px = minX + (x + 0.5f) * size.x / resX;

                    float dbm;

                    if (flatMode)
                    {
                        if (y == 0)
                        {
                            columnCache[x] = Interpolate(
                                new Vector3(px, 0f, pz),
                                                         -1
                            );
                        }

                        dbm = columnCache[x];
                    }
                    else
                    {
                        dbm = Interpolate(new Vector3(px, py, pz), -1);
                    }

                    float normalized = Mathf.Clamp01((dbm - usedMinDbm) / range);

                    int index = (x + y * resX + z * resX * resY) * 4;

                    data[index] = (byte)Mathf.RoundToInt(normalized * 255f);
                    data[index + 1] = insideColumn[x + z * resX] ? (byte)255 : (byte)0;
                    data[index + 2] = 0;
                    data[index + 3] = 255;
                }

                if (stopwatch.Elapsed.TotalMilliseconds >= timeBudgetMs)
                {
                    yield return null;
                    stopwatch.Restart();
                }
            }
        }

        // ---------- Срез для плана комнаты ----------
        PreviewGrid = BuildPreviewGrid(
            data,
            resX,
            resY,
            resZ,
            new Vector2(minX, minZ),
                                       size,
                                       insideColumn
        );

        // ---------- Оценка точности ----------
        ComputeLeaveOneOut();

        // ---------- Загрузка текстуры ----------
        if (volumeTexture == null ||
            volumeTexture.width != resX ||
            volumeTexture.height != resY ||
            volumeTexture.depth != resZ)
        {
            if (volumeTexture != null)
                Destroy(volumeTexture);

            volumeTexture = new Texture3D(
                resX,
                resY,
                resZ,
                TextureFormat.RGBA32,
                false
            );

            volumeTexture.wrapMode = TextureWrapMode.Clamp;
            volumeTexture.filterMode = FilterMode.Bilinear;
        }

        volumeTexture.SetPixelData(data, 0);
        volumeTexture.Apply(false, false);

        // ---------- Позиция и размер куба ----------
        volumeHeight = size.y;
        showFromNorm = 0f;
        clip01 = 1f;

        Vector3 centerLocal = new Vector3(
            minX + size.x * 0.5f,
            size.y * 0.5f,
            minZ + size.z * 0.5f
        );

        Transform volumeTransform = volumeRenderer.transform;

        volumeTransform.SetPositionAndRotation(
            floor.position + floor.rotation * centerLocal,
            floor.rotation
        );

        volumeTransform.localScale = size;

        volumeMaterial.SetTexture(VolumeId, volumeTexture);
        ApplyAppearance();

        UpdateLegend();
        SetVisible(true);

        Debug.Log(
            $"{LogTag} Built {resX}x{resY}x{resZ} volume from {sampleCount} samples " +
            $"({(flatMode ? "2D" : "3D")} IDW, p={power}, range {usedMinDbm:F0}..{usedMaxDbm:F0} dBm). " +
            $"LOO MAE={LooMae:F2} dB, RMSE={LooRmse:F2} dB (n={LooCount}).",
                  this
        );

        buildRoutine = null;

        Rebuilt?.Invoke();
    }

    private PreviewHeatmapGrid BuildPreviewGrid(
        byte[] data,
        int resX,
        int resY,
        int resZ,
        Vector2 origin,
        Vector3 size,
        bool[] insideColumn)
    {
        // Берём слой на средней высоте замеров.
        float meanY = 0f;

        for (int i = 0; i < sampleCount; i++)
            meanY += samplePos[i].y;

        meanY /= Mathf.Max(1, sampleCount);

        int layer = flatMode
        ? 0
        : Mathf.Clamp(
            Mathf.FloorToInt(meanY / size.y * resY),
                      0,
                      resY - 1
        );

        Color[] colors = new Color[resX * resZ];

        for (int z = 0; z < resZ; z++)
        {
            for (int x = 0; x < resX; x++)
            {
                int column = x + z * resX;

                if (!insideColumn[column])
                {
                    colors[column] = Color.clear;
                    continue;
                }

                int index = (x + layer * resX + z * resX * resY) * 4;

                Color color = gradient.Evaluate(data[index] / 255f);
                color.a = 1f;

                colors[column] = color;
            }
        }

        return new PreviewHeatmapGrid
        {
            origin = origin,
            cellSize = new Vector2(size.x / resX, size.z / resZ),
            resX = resX,
            resZ = resZ,
            colors = colors
        };
    }

    private bool CollectSamples(PlaneSnapshot floor)
    {
        var markers = pointGenerator.GeneratedMarkers;

        if (samplePos.Length < markers.Count)
        {
            samplePos = new Vector3[markers.Count];
            sampleDbm = new float[markers.Count];
        }

        Quaternion inverseRotation = Quaternion.Inverse(floor.rotation);

        sampleCount = 0;

        foreach (MeasurementPointMarker marker in markers)
        {
            if (marker == null ||
                marker.CurrentState != MeasurementPointState.Measured)
            {
                continue;
            }

            samplePos[sampleCount] = inverseRotation *
            (marker.transform.position - floor.position);

            sampleDbm[sampleCount] = marker.Rssi;

            sampleCount++;
        }

        return sampleCount > 0;
    }

    // ==================================================
    // IDW
    // ==================================================

    /// <summary>
    /// Метод Шепарда в точке p (локальные координаты пола).
    /// skip - индекс замера, который нужно пропустить (для leave-one-out).
    /// Возвращает NaN, если замеров для расчёта нет.
    /// </summary>
    private float Interpolate(Vector3 p, int skip)
    {
        float numerator = 0f;
        float denominator = 0f;

        float nearestSqr = float.MaxValue;
        float nearestValue = float.NaN;

        float radiusSqr = maxRadius > 0f
        ? maxRadius * maxRadius
        : float.MaxValue;

        bool squarePower = Mathf.Approximately(power, 2f);
        float halfPower = power * 0.5f;

        for (int i = 0; i < sampleCount; i++)
        {
            if (i == skip)
                continue;

            Vector3 s = samplePos[i];

            float dx = s.x - p.x;
            float dz = s.z - p.z;
            float dy = flatMode ? 0f : s.y - p.y;

            float distSqr = dx * dx + dy * dy + dz * dz;

            if (distSqr < nearestSqr)
            {
                nearestSqr = distSqr;
                nearestValue = sampleDbm[i];
            }

            if (distSqr > radiusSqr)
                continue;

            if (distSqr < 1e-6f)
                return sampleDbm[i];

            float weight = squarePower
            ? 1f / distSqr
            : 1f / Mathf.Pow(distSqr, halfPower);

            numerator += weight * sampleDbm[i];
            denominator += weight;
        }

        if (denominator > 0f)
            return numerator / denominator;

        return nearestValue;
    }

    private void ComputeLeaveOneOut()
    {
        LooMae = float.NaN;
        LooRmse = float.NaN;
        LooCount = 0;

        if (sampleCount < 3)
            return;

        float absSum = 0f;
        float sqrSum = 0f;
        int count = 0;

        for (int i = 0; i < sampleCount; i++)
        {
            float predicted = Interpolate(samplePos[i], i);

            if (float.IsNaN(predicted))
                continue;

            float error = predicted - sampleDbm[i];

            absSum += Mathf.Abs(error);
            sqrSum += error * error;
            count++;
        }

        if (count == 0)
            return;

        LooCount = count;
        LooMae = absSum / count;
        LooRmse = Mathf.Sqrt(sqrSum / count);
    }

    // ==================================================
    // MATERIAL
    // ==================================================

    private void ApplyAppearance()
    {
        if (volumeMaterial == null)
            return;

        volumeMaterial.SetTexture(RampId, rampTexture);
        volumeMaterial.SetFloat(DensityId, density);
        volumeMaterial.SetFloat(StepsId, steps);
        volumeMaterial.SetFloat(ValueMinId, showFromNorm);
        volumeMaterial.SetFloat(ClipHeightId, clip01);
        volumeMaterial.SetFloat(SliceModeId, sliceMode ? 1f : 0f);
        volumeMaterial.SetFloat(ContourCountId, contourCount);
    }

    private void BuildRampTexture()
    {
        if (rampTexture == null)
        {
            rampTexture = new Texture2D(
                256,
                1,
                TextureFormat.RGBA32,
                false
            );

            rampTexture.wrapMode = TextureWrapMode.Clamp;
            rampTexture.filterMode = FilterMode.Bilinear;
        }

        Color[] pixels = new Color[256];

        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = gradient.Evaluate(i / 255f);

        rampTexture.SetPixels(pixels);
        rampTexture.Apply(false, false);
    }

    private void UpdateLegend()
    {
        if (legendText == null)
            return;

        legendText.text =
        $"{usedMinDbm:F0} … {usedMaxDbm:F0} dBm";
    }

    private void SetVisible(bool visible)
    {
        if (volumeRenderer == null || volumeRenderer.enabled == visible)
            return;

        volumeRenderer.enabled = visible;

        VisibilityChanged?.Invoke(visible);
    }

    // ==================================================
    // HELPERS
    // ==================================================

    private static bool IsPointInsidePolygon(
        Vector2 point,
        System.Collections.Generic.IReadOnlyList<Vector2> vertices)
    {
        bool inside = false;

        for (int i = 0, j = vertices.Count - 1; i < vertices.Count; j = i++)
        {
            Vector2 a = vertices[i];
            Vector2 b = vertices[j];

            bool intersects =
            (a.y > point.y) != (b.y > point.y) &&
            point.x <
            (b.x - a.x) * (point.y - a.y) /
            (b.y - a.y) + a.x;

            if (intersects)
                inside = !inside;
        }

        return inside;
    }

    private static Gradient CreateDefaultGradient()
    {
        Gradient result = new Gradient();

        result.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.85f, 0.10f, 0.10f), 0f),
                       new GradientColorKey(new Color(1.00f, 0.85f, 0.10f), 0.5f),
                       new GradientColorKey(new Color(0.10f, 0.80f, 0.25f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                       new GradientAlphaKey(1f, 1f)
            }
        );

        return result;
    }
}
