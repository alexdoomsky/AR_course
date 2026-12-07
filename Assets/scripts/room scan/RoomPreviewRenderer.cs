using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Точка-маркер на плане комнаты (координаты в системе полигона = пол, x/z).</summary>
public struct PreviewMarkerDot
{
    public Vector2 position;
    public Color color;
}

/// <summary>
/// Сетка тепловой карты для плана: ячейки в системе координат полигона.
/// Ячейки вне комнаты имеют alpha = 0.
/// </summary>
public sealed class PreviewHeatmapGrid
{
    public Vector2 origin;
    public Vector2 cellSize;
    public int resX;
    public int resZ;
    public Color[] colors;
}

[RequireComponent(typeof(RectTransform))]
public class RoomPreviewRenderer : Graphic
{
    [Header("Appearance")]
    [SerializeField] private Color fillColor =
    new Color(0.2f, 0.65f, 1f, 0.25f);

    [SerializeField] private Color outlineColor =
    new Color(0.2f, 0.75f, 1f, 1f);

    [Min(0f)]
    [SerializeField] private float outlineThickness = 3f;

    [Header("Layout")]
    [Min(0f)]
    [SerializeField] private float padding = 20f;

    [Header("Overlay (маркеры и тепловая карта)")]
    [Tooltip("Выключи для миникарты: подписи стен и площади там только мешают.")]
    [SerializeField] private bool showMeasurementLabels = true;

    [Min(1f)]
    [SerializeField] private float markerRadius = 5f;

    [SerializeField] private Color markerOutlineColor =
    new Color(0f, 0f, 0f, 0.85f);

    [Range(0f, 1f)]
    [SerializeField] private float heatmapOpacity = 0.85f;

    [Header("Measurements")]
    [SerializeField] private TMP_FontAsset labelFontAsset;

    [SerializeField] private Color measurementTextColor = Color.white;

    [Min(1f)]
    [SerializeField] private float wallLabelFontSize = 14f;

    [Min(1f)]
    [SerializeField] private float areaLabelFontSize = 17f;

    [Min(0f)]
    [SerializeField] private float wallLabelOffset = 14f;

    [SerializeField] private Vector2 wallLabelSize =
    new Vector2(90f, 28f);

    [SerializeField] private Vector2 areaLabelSize =
    new Vector2(130f, 34f);

    private readonly List<Vector2> sourceVertices = new();
    private readonly List<Vector2> displayVertices = new();

    private readonly List<TextMeshProUGUI> wallLengthLabels = new();

    private readonly List<PreviewMarkerDot> markerDots = new();
    private PreviewHeatmapGrid heatmapGrid;

    // Параметры преобразования "координаты комнаты -> координаты на экране".
    private float transformCos = 1f;
    private float transformSin;
    private float transformScale = 1f;
    private Vector2 transformBoundsCenter;
    private Vector2 transformRectCenter;

    private Vector2 baselineDirection;

    private TextMeshProUGUI areaLabel;

    private float sourceArea;

    private bool hasPolygon;
    private bool warnedMissingFont;

    public bool HasPolygon => hasPolygon;

    public void SetPolygon(RoomPolygon polygon)
    {
        if (polygon == null || !polygon.IsValid)
        {
            ClearPolygon();
            return;
        }

        SetPolygon(
            polygon.vertices,
            polygon.firstWallDirection,
            polygon.Area
        );
    }

    /// <summary>
    /// Оставлено для совместимости с предыдущими вызовами.
    /// </summary>
    public void SetPolygon(
        IReadOnlyList<Vector2> vertices,
        Vector2 direction)
    {
        SetPolygon(
            vertices,
            direction,
            CalculateArea(vertices)
        );
    }

    private void SetPolygon(
        IReadOnlyList<Vector2> vertices,
        Vector2 direction,
        float area)
    {
        sourceVertices.Clear();
        displayVertices.Clear();

        hasPolygon = false;

        if (vertices == null || vertices.Count < 3)
        {
            HideMeasurementLabels();
            SetVerticesDirty();
            return;
        }

        if (direction.sqrMagnitude < 0.0001f)
        {
            Debug.LogWarning(
                "RoomPreviewRenderer: invalid baseline direction.",
                this
            );

            HideMeasurementLabels();
            SetVerticesDirty();
            return;
        }

        foreach (Vector2 vertex in vertices)
            sourceVertices.Add(vertex);

        // Удаляем повторяющуюся последнюю вершину,
        // если контур передан явно замкнутым.
        if (sourceVertices.Count > 3 &&
            Vector2.Distance(
                sourceVertices[0],
                sourceVertices[sourceVertices.Count - 1]
            ) < 0.0001f)
        {
            sourceVertices.RemoveAt(sourceVertices.Count - 1);
        }

        if (sourceVertices.Count < 3)
        {
            HideMeasurementLabels();
            SetVerticesDirty();
            return;
        }

        baselineDirection = direction.normalized;
        sourceArea = area;

        hasPolygon = true;

        EnsureWallLabelCount();

        UpdateWallLabelTexts();

        if (areaLabel != null)
            areaLabel.gameObject.SetActive(true);

        if (!showMeasurementLabels)
            HideMeasurementLabels();

        SetVerticesDirty();
    }

    // ==================================================
    // OVERLAY API
    // ==================================================

    public void SetMarkers(IReadOnlyList<PreviewMarkerDot> dots)
    {
        markerDots.Clear();

        if (dots != null)
        {
            for (int i = 0; i < dots.Count; i++)
                markerDots.Add(dots[i]);
        }

        SetVerticesDirty();
    }

    public void ClearMarkers()
    {
        if (markerDots.Count == 0)
            return;

        markerDots.Clear();
        SetVerticesDirty();
    }

    public void SetHeatmapGrid(PreviewHeatmapGrid grid)
    {
        heatmapGrid = grid;
        SetVerticesDirty();
    }

    public void ClearHeatmap()
    {
        if (heatmapGrid == null)
            return;

        heatmapGrid = null;
        SetVerticesDirty();
    }

    public void ClearPolygon()
    {
        sourceVertices.Clear();
        displayVertices.Clear();

        markerDots.Clear();
        heatmapGrid = null;

        sourceArea = 0f;
        hasPolygon = false;

        HideMeasurementLabels();

        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        if (!hasPolygon)
            return;

        if (rectTransform.rect.width <= 0f ||
            rectTransform.rect.height <= 0f)
            return;

        PrepareDisplayVertices();

        if (displayVertices.Count < 3)
            return;

        UpdateMeasurementLabelPositions();

        List<int> triangles = Triangulate(displayVertices);

        if (triangles.Count < 3)
            return;

        DrawFill(vh, triangles);
        DrawHeatmap(vh);
        DrawOutline(vh);
        DrawMarkers(vh);
    }

    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();

        SetVerticesDirty();
    }

    private void PrepareDisplayVertices()
    {
        displayVertices.Clear();

        // Поворачиваем геометрию так, чтобы первая стена
        // располагалась горизонтально.
        float angle = Mathf.Atan2(
            baselineDirection.y,
            baselineDirection.x
        );

        float cos = Mathf.Cos(-angle);
        float sin = Mathf.Sin(-angle);

        transformCos = cos;
        transformSin = sin;

        Vector2 min = new Vector2(
            float.PositiveInfinity,
            float.PositiveInfinity
        );

        Vector2 max = new Vector2(
            float.NegativeInfinity,
            float.NegativeInfinity
        );

        foreach (Vector2 vertex in sourceVertices)
        {
            Vector2 rotated = new Vector2(
                vertex.x * cos - vertex.y * sin,
                vertex.x * sin + vertex.y * cos
            );

            displayVertices.Add(rotated);

            min = Vector2.Min(min, rotated);
            max = Vector2.Max(max, rotated);
        }

        Vector2 boundsSize = max - min;
        Vector2 boundsCenter = (min + max) * 0.5f;

        Rect rect = rectTransform.rect;

        float availableWidth = Mathf.Max(
            0f,
            rect.width - padding * 2f
        );

        float availableHeight = Mathf.Max(
            0f,
            rect.height - padding * 2f
        );

        if (boundsSize.x <= 0.0001f ||
            boundsSize.y <= 0.0001f)
        {
            displayVertices.Clear();
            return;
        }

        float scale = Mathf.Min(
            availableWidth / boundsSize.x,
            availableHeight / boundsSize.y
        );

        Vector2 rectCenter = rect.center;

        transformScale = scale;
        transformBoundsCenter = boundsCenter;
        transformRectCenter = rectCenter;

        for (int i = 0; i < displayVertices.Count; i++)
        {
            displayVertices[i] =
            (displayVertices[i] - boundsCenter) * scale
            + rectCenter;
        }
    }

    // ==================================================
    // MEASUREMENT LABELS
    // ==================================================

    private void EnsureWallLabelCount()
    {
        while (wallLengthLabels.Count < sourceVertices.Count)
        {
            int index = wallLengthLabels.Count;

            TextMeshProUGUI label = CreateLabel(
                $"WallLength_{index}",
                wallLabelFontSize,
                wallLabelSize
            );

            wallLengthLabels.Add(label);
        }

        while (wallLengthLabels.Count > sourceVertices.Count)
        {
            int lastIndex = wallLengthLabels.Count - 1;

            TextMeshProUGUI label = wallLengthLabels[lastIndex];

            if (label != null)
                Destroy(label.gameObject);

            wallLengthLabels.RemoveAt(lastIndex);
        }

        if (areaLabel == null)
        {
            areaLabel = CreateLabel(
                "RoomArea",
                areaLabelFontSize,
                areaLabelSize
            );
        }
    }

    private TextMeshProUGUI CreateLabel(
        string objectName,
        float fontSize,
        Vector2 size)
    {
        GameObject labelObject = new GameObject(
            objectName,
            typeof(RectTransform),
                                                typeof(CanvasRenderer),
                                                typeof(TextMeshProUGUI)
        );

        labelObject.transform.SetParent(transform, false);

        RectTransform labelRect =
        labelObject.GetComponent<RectTransform>();

        labelRect.anchorMin = new Vector2(0.5f, 0.5f);
        labelRect.anchorMax = new Vector2(0.5f, 0.5f);
        labelRect.pivot = new Vector2(0.5f, 0.5f);
        labelRect.sizeDelta = size;

        TextMeshProUGUI label =
        labelObject.GetComponent<TextMeshProUGUI>();

        TMP_FontAsset font = labelFontAsset != null
        ? labelFontAsset
        : TMP_Settings.defaultFontAsset;

        if (font != null)
        {
            label.font = font;
        }
        else if (!warnedMissingFont)
        {
            Debug.LogWarning(
                "RoomPreviewRenderer: TMP font asset is missing. Assign a font asset or configure TMP default font.",
                this
            );

            warnedMissingFont = true;
        }

        label.fontSize = fontSize;
        label.color = measurementTextColor;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;

        label.enableAutoSizing = true;
        label.fontSizeMin = fontSize * 0.65f;
        label.fontSizeMax = fontSize;

        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Overflow;

        label.raycastTarget = false;
        label.maskable = true;

        label.text = string.Empty;

        return label;
    }

    private void UpdateWallLabelTexts()
    {
        for (int i = 0; i < wallLengthLabels.Count; i++)
        {
            if (wallLengthLabels[i] == null)
                continue;

            float length = Vector2.Distance(
                sourceVertices[i],
                sourceVertices[(i + 1) % sourceVertices.Count]
            );

            wallLengthLabels[i].text =
            $"{FormatMeasurement(length)} м";

            wallLengthLabels[i].gameObject.SetActive(true);
        }

        if (areaLabel != null)
        {
            areaLabel.text =
            $"{FormatMeasurement(sourceArea)} м²";

            areaLabel.gameObject.SetActive(true);
        }
    }

    private void UpdateMeasurementLabelPositions()
    {
        if (displayVertices.Count != wallLengthLabels.Count)
            return;

        float orientation = Mathf.Sign(
            SignedArea(displayVertices)
        );

        for (int i = 0; i < displayVertices.Count; i++)
        {
            Vector2 start = displayVertices[i];
            Vector2 end = displayVertices[
                (i + 1) % displayVertices.Count
            ];

            Vector2 edge = end - start;

            if (edge.sqrMagnitude < 0.0001f)
                continue;

            Vector2 direction = edge.normalized;

            // Нормаль направлена внутрь полигона.
            Vector2 inwardNormal = new Vector2(
                -direction.y,
                direction.x
            ) * orientation;

            Vector2 midpoint = (start + end) * 0.5f;

            Vector2 labelPosition =
            midpoint + inwardNormal * wallLabelOffset;

            SetLabelPosition(
                wallLengthLabels[i],
                labelPosition,
                wallLabelSize
            );
        }

        Vector2 centroid = CalculateCentroid(displayVertices);

        SetLabelPosition(
            areaLabel,
            centroid,
            areaLabelSize
        );
    }

    private static void SetLabelPosition(
        TextMeshProUGUI label,
        Vector2 position,
        Vector2 size)
    {
        if (label == null)
            return;

        RectTransform labelRect = label.rectTransform;

        labelRect.anchoredPosition = position;
        labelRect.sizeDelta = size;
    }

    private void HideMeasurementLabels()
    {
        foreach (TextMeshProUGUI label in wallLengthLabels)
        {
            if (label != null)
                label.gameObject.SetActive(false);
        }

        if (areaLabel != null)
            areaLabel.gameObject.SetActive(false);
    }

    private static Vector2 CalculateCentroid(
        IReadOnlyList<Vector2> polygon)
    {
        float crossSum = 0f;
        Vector2 centroid = Vector2.zero;

        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = polygon[i];
            Vector2 b = polygon[(i + 1) % polygon.Count];

            float cross = Cross(a, b);

            crossSum += cross;
            centroid += (a + b) * cross;
        }

        if (Mathf.Abs(crossSum) < 0.0001f)
        {
            Vector2 average = Vector2.zero;

            foreach (Vector2 point in polygon)
                average += point;

            return average / polygon.Count;
        }

        return centroid / (3f * crossSum);
    }

    private static float CalculateArea(
        IReadOnlyList<Vector2> polygon)
    {
        if (polygon == null || polygon.Count < 3)
            return 0f;

        float area = 0f;

        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = polygon[i];
            Vector2 b = polygon[(i + 1) % polygon.Count];

            area += a.x * b.y - b.x * a.y;
        }

        return Mathf.Abs(area) * 0.5f;
    }

    private static string FormatMeasurement(float value)
    {
        return value.ToString(
            "0.##",
            CultureInfo.InvariantCulture
        );
    }

    // ==================================================
    // MESH
    // ==================================================

    private void DrawFill(
        VertexHelper vh,
        List<int> triangles)
    {
        int startIndex = vh.currentVertCount;

        foreach (Vector2 point in displayVertices)
        {
            UIVertex vertex = UIVertex.simpleVert;
            vertex.position = point;
            vertex.color = fillColor;

            vh.AddVert(vertex);
        }

        for (int i = 0; i < triangles.Count; i += 3)
        {
            vh.AddTriangle(
                startIndex + triangles[i],
                startIndex + triangles[i + 1],
                startIndex + triangles[i + 2]
            );
        }
    }

    private void DrawOutline(VertexHelper vh)
    {
        if (outlineThickness <= 0f)
            return;

        int count = displayVertices.Count;

        for (int i = 0; i < count; i++)
        {
            Vector2 start = displayVertices[i];
            Vector2 end = displayVertices[(i + 1) % count];

            Vector2 direction = (end - start).normalized;

            if (direction.sqrMagnitude < 0.0001f)
                continue;

            Vector2 perpendicular = new Vector2(
                -direction.y,
                direction.x
            ) * (outlineThickness * 0.5f);

            AddQuad(
                vh,
                start - perpendicular,
                start + perpendicular,
                end + perpendicular,
                end - perpendicular
            );
        }
    }

    private void AddQuad(
        VertexHelper vh,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        Vector2 d)
    {
        int startIndex = vh.currentVertCount;

        AddVertex(vh, a, outlineColor);
        AddVertex(vh, b, outlineColor);
        AddVertex(vh, c, outlineColor);
        AddVertex(vh, d, outlineColor);

        vh.AddTriangle(
            startIndex,
            startIndex + 1,
            startIndex + 2
        );

        vh.AddTriangle(
            startIndex,
            startIndex + 2,
            startIndex + 3
        );
    }

    private static void AddVertex(
        VertexHelper vh,
        Vector2 position,
        Color color)
    {
        UIVertex vertex = UIVertex.simpleVert;

        vertex.position = position;
        vertex.color = color;

        vh.AddVert(vertex);
    }

    // ==================================================
    // OVERLAY DRAWING
    // ==================================================

    /// <summary>Преобразует точку из системы координат комнаты в координаты на экране.</summary>
    private Vector2 SourceToDisplay(Vector2 point)
    {
        Vector2 rotated = new Vector2(
            point.x * transformCos - point.y * transformSin,
            point.x * transformSin + point.y * transformCos
        );

        return (rotated - transformBoundsCenter) * transformScale
        + transformRectCenter;
    }

    private void DrawHeatmap(VertexHelper vh)
    {
        PreviewHeatmapGrid grid = heatmapGrid;

        if (grid == null || grid.colors == null ||
            grid.colors.Length < grid.resX * grid.resZ)
        {
            return;
        }

        for (int z = 0; z < grid.resZ; z++)
        {
            for (int x = 0; x < grid.resX; x++)
            {
                Color color = grid.colors[x + z * grid.resX];

                if (color.a <= 0.001f)
                    continue;

                color.a *= heatmapOpacity;

                Vector2 p0 = grid.origin + new Vector2(
                    x * grid.cellSize.x,
                    z * grid.cellSize.y
                );

                Vector2 p1 = p0 + new Vector2(grid.cellSize.x, 0f);
                Vector2 p2 = p0 + grid.cellSize;
                Vector2 p3 = p0 + new Vector2(0f, grid.cellSize.y);

                AddColoredQuad(
                    vh,
                    SourceToDisplay(p0),
                               SourceToDisplay(p1),
                               SourceToDisplay(p2),
                               SourceToDisplay(p3),
                               color
                );
            }
        }
    }

    private void DrawMarkers(VertexHelper vh)
    {
        for (int i = 0; i < markerDots.Count; i++)
        {
            Vector2 center = SourceToDisplay(markerDots[i].position);

            AddDisk(vh, center, markerRadius + 1.5f, markerOutlineColor);
            AddDisk(vh, center, markerRadius, markerDots[i].color);
        }
    }

    private static void AddColoredQuad(
        VertexHelper vh,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        Vector2 d,
        Color color)
    {
        int startIndex = vh.currentVertCount;

        AddVertex(vh, a, color);
        AddVertex(vh, b, color);
        AddVertex(vh, c, color);
        AddVertex(vh, d, color);

        vh.AddTriangle(startIndex, startIndex + 1, startIndex + 2);
        vh.AddTriangle(startIndex, startIndex + 2, startIndex + 3);
    }

    private static void AddDisk(
        VertexHelper vh,
        Vector2 center,
        float radius,
        Color color)
    {
        const int segments = 12;

        int centerIndex = vh.currentVertCount;

        AddVertex(vh, center, color);

        for (int i = 0; i < segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;

            AddVertex(
                vh,
                center + new Vector2(
                    Mathf.Cos(angle),
                                     Mathf.Sin(angle)
                ) * radius,
                color
            );
        }

        for (int i = 0; i < segments; i++)
        {
            vh.AddTriangle(
                centerIndex,
                centerIndex + 1 + i,
                centerIndex + 1 + (i + 1) % segments
            );
        }
    }

    // ==================================================
    // TRIANGULATION
    // ==================================================

    private static List<int> Triangulate(
        List<Vector2> polygon)
    {
        List<int> triangles = new();

        int count = polygon.Count;

        if (count < 3)
            return triangles;

        float area = SignedArea(polygon);

        if (Mathf.Abs(area) < 0.0001f)
            return triangles;

        float orientation = Mathf.Sign(area);

        List<int> remaining = new();

        for (int i = 0; i < count; i++)
            remaining.Add(i);

        int safety = count * count;

        while (remaining.Count > 3 && safety-- > 0)
        {
            bool earFound = false;

            for (int i = 0; i < remaining.Count; i++)
            {
                int previous = remaining[
                    (i - 1 + remaining.Count) % remaining.Count
                ];

                int current = remaining[i];

                int next = remaining[
                    (i + 1) % remaining.Count
                ];

                Vector2 a = polygon[previous];
                Vector2 b = polygon[current];
                Vector2 c = polygon[next];

                float cross = Cross(b - a, c - b);

                if (cross * orientation <= 0.0001f)
                    continue;

                bool containsOtherVertex = false;

                foreach (int index in remaining)
                {
                    if (index == previous ||
                        index == current ||
                        index == next)
                        continue;

                    if (IsPointInTriangle(
                        polygon[index],
                        a,
                        b,
                        c,
                        orientation))
                    {
                        containsOtherVertex = true;
                        break;
                    }
                }

                if (containsOtherVertex)
                    continue;

                triangles.Add(previous);
                triangles.Add(current);
                triangles.Add(next);

                remaining.RemoveAt(i);

                earFound = true;
                break;
            }

            if (!earFound)
            {
                triangles.Clear();

                Debug.LogWarning(
                    "RoomPreviewRenderer: polygon triangulation failed."
                );

                return triangles;
            }
        }

        if (remaining.Count == 3)
        {
            triangles.Add(remaining[0]);
            triangles.Add(remaining[1]);
            triangles.Add(remaining[2]);
        }

        return triangles;
    }

    private static float SignedArea(
        IReadOnlyList<Vector2> polygon)
    {
        float area = 0f;

        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = polygon[i];
            Vector2 b = polygon[(i + 1) % polygon.Count];

            area += a.x * b.y - b.x * a.y;
        }

        return area * 0.5f;
    }

    private static float Cross(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
    }

    private static bool IsPointInTriangle(
        Vector2 point,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        float orientation)
    {
        float cross1 = Cross(b - a, point - a) * orientation;
        float cross2 = Cross(c - b, point - b) * orientation;
        float cross3 = Cross(a - c, point - c) * orientation;

        const float epsilon = -0.0001f;

        return cross1 >= epsilon &&
        cross2 >= epsilon &&
        cross3 >= epsilon;
    }
}
