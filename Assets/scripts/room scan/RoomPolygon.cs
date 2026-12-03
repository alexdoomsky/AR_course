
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
}
