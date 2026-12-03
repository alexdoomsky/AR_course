
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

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

    private readonly List<Vector2> sourceVertices = new();
    private readonly List<Vector2> displayVertices = new();

    private Vector2 baselineDirection;

    private bool hasPolygon;

    public bool HasPolygon => hasPolygon;

    /// <summary>
    /// Передаёт геометрию комнаты для отображения.
    /// vertices — вершины полигона в локальных координатах пола.
    /// direction — направление первой отсканированной стены
    /// в тех же координатах.
    /// </summary>
    public void SetPolygon(
        IReadOnlyList<Vector2> vertices,
        Vector2 direction)
    {
        sourceVertices.Clear();
        displayVertices.Clear();

        hasPolygon = false;

        if (vertices == null || vertices.Count < 3)
        {
            SetVerticesDirty();
            return;
        }

        if (direction.sqrMagnitude < 0.0001f)
        {
            Debug.LogWarning(
                "RoomPreviewRenderer: invalid baseline direction.",
                this
            );

            SetVerticesDirty();
            return;
        }

        foreach (Vector2 vertex in vertices)
            sourceVertices.Add(vertex);

        // Удаляем повторяющуюся последнюю вершину,
        // если полигон передан с явно замкнутым контуром.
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
            SetVerticesDirty();
            return;
        }

        baselineDirection = direction.normalized;

        hasPolygon = true;

        SetVerticesDirty();
    }

    public void ClearPolygon()
    {
        sourceVertices.Clear();
        displayVertices.Clear();

        hasPolygon = false;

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

        List<int> triangles = Triangulate(displayVertices);

        if (triangles.Count < 3)
            return;

        DrawFill(vh, triangles);
        DrawOutline(vh);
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

        // Единый масштаб по обеим осям:
        // пропорции комнаты не искажаются.
        float scale = Mathf.Min(
            availableWidth / boundsSize.x,
            availableHeight / boundsSize.y
        );

        Vector2 rectCenter = rect.center;

        for (int i = 0; i < displayVertices.Count; i++)
        {
            displayVertices[i] =
            (displayVertices[i] - boundsCenter) * scale
            + rectCenter;
        }
    }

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

    // Ear Clipping: триангуляция простого полигона,
    // в том числе вогнутого.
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

        // Знак площади определяет направление обхода.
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

                // Вершина должна быть выпуклой.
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

    private static float SignedArea(List<Vector2> polygon)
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
