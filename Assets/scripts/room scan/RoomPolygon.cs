
using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class RoomPolygon
{
    public List<Vector2> vertices = new();

    public Vector2 firstWallDirection;

    public RoomPolygon(
        List<Vector2> vertices,
        Vector2 firstWallDirection)
    {
        this.vertices = new List<Vector2>(vertices);
        this.firstWallDirection = firstWallDirection.normalized;
    }

    public int VertexCount =>
    vertices != null ? vertices.Count : 0;

    public bool IsValid =>
    vertices != null && vertices.Count >= 3;

    /// <summary>
    /// Площадь полигона в квадратных метрах.
    /// </summary>
    public float Area
    {
        get
        {
            if (!IsValid)
                return 0f;

            float area = 0f;

            for (int i = 0; i < vertices.Count; i++)
            {
                Vector2 a = vertices[i];
                Vector2 b = vertices[(i + 1) % vertices.Count];

                area += a.x * b.y - b.x * a.y;
            }

            return Mathf.Abs(area) * 0.5f;
        }
    }

    /// <summary>
    /// Периметр полигона в метрах.
    /// </summary>
    public float Perimeter
    {
        get
        {
            if (!IsValid)
                return 0f;

            float perimeter = 0f;

            for (int i = 0; i < vertices.Count; i++)
            {
                perimeter += GetEdgeLength(i);
            }

            return perimeter;
        }
    }

    /// <summary>
    /// Длина стороны, начинающейся с указанной вершины.
    /// </summary>
    public float GetEdgeLength(int index)
    {
        if (!IsValid || index < 0 || index >= vertices.Count)
            return 0f;

        Vector2 start = vertices[index];
        Vector2 end = vertices[(index + 1) % vertices.Count];

        return Vector2.Distance(start, end);
    }
}
