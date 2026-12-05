
using System.Collections.Generic;
using UnityEngine;

public class MeasurementPointGenerator : MonoBehaviour
{
    [Header("Configuration")]
    [SerializeField] private MeasurementPointConfig config;

    [Header("References")]
    [SerializeField] private MeasurementPointMarker markerPrefab;
    [SerializeField] private Transform markerContainer;

    private readonly List<MeasurementPointMarker> generatedMarkers = new();

    public IReadOnlyList<MeasurementPointMarker> GeneratedMarkers =>
    generatedMarkers;

    public int GeneratedMarkerCount => generatedMarkers.Count;

    public int Generate(
        RoomPolygon polygon,
        PlaneSnapshot floor)
    {
        ClearMarkers();

        if (!ValidateInput(polygon, floor))
            return 0;

        MeasurementPointSettingsData settings =
        MeasurementPointSettingsStorage.Load(config, null);

        float spacing = settings.gridSpacing;

        float[] heights =
        MeasurementPointSettingsStorage.GetValidatedHeights(settings);

        Vector2 direction = polygon.firstWallDirection.normalized;

        if (direction.sqrMagnitude < 0.0001f)
        {
            Debug.LogError(
                "MeasurementPointGenerator: invalid first wall direction.",
                this
            );

            return 0;
        }

        Vector2 axisX = direction;
        Vector2 axisY = new Vector2(-direction.y, direction.x);

        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;

        foreach (Vector2 vertex in polygon.vertices)
        {
            float x = Vector2.Dot(vertex, axisX);
            float y = Vector2.Dot(vertex, axisY);

            minX = Mathf.Min(minX, x);
            maxX = Mathf.Max(maxX, x);

            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
        }

        float startX = minX + spacing * 0.5f;
        float startY = minY + spacing * 0.5f;

        int horizontalPointCount = 0;

        for (float x = startX; x <= maxX; x += spacing)
        {
            for (float y = startY; y <= maxY; y += spacing)
            {
                Vector2 point = axisX * x + axisY * y;

                if (!IsPointInsidePolygon(point, polygon.vertices))
                    continue;

                if (GetDistanceToPolygonBoundary(
                    point,
                    polygon.vertices
                ) < config.WallMargin)
                {
                    continue;
                }

                horizontalPointCount++;

                foreach (float height in heights)
                {
                    if (generatedMarkers.Count >= config.MaxGeneratedPoints)
                    {
                        Debug.LogWarning(
                            "MeasurementPointGenerator: maximum marker count reached.",
                            this
                        );

                        Debug.Log(
                            $"Generated {generatedMarkers.Count} markers " +
                            $"at {horizontalPointCount} horizontal positions.",
                            this
                        );

                        return generatedMarkers.Count;
                    }

                    CreateMarker(point, height, floor);
                }
            }
        }

        Debug.Log(
            $"MeasurementPointGenerator: generated {generatedMarkers.Count} markers " +
            $"at {horizontalPointCount} horizontal positions.",
            this
        );

        return generatedMarkers.Count;
    }

    private bool ValidateInput(
        RoomPolygon polygon,
        PlaneSnapshot floor)
    {
        if (config == null)
        {
            Debug.LogError(
                "MeasurementPointGenerator: config is not assigned.",
                this
            );

            return false;
        }

        if (markerPrefab == null)
        {
            Debug.LogError(
                "MeasurementPointGenerator: marker prefab is not assigned.",
                this
            );

            return false;
        }

        if (polygon == null || !polygon.IsValid)
        {
            Debug.LogError(
                "MeasurementPointGenerator: polygon is null or invalid.",
                this
            );

            return false;
        }

        if (floor == null || !floor.IsValid())
        {
            Debug.LogError(
                "MeasurementPointGenerator: floor snapshot is invalid.",
                this
            );

            return false;
        }

        return true;
    }

    private void CreateMarker(
        Vector2 point,
        float height,
        PlaneSnapshot floor)
    {
        Vector3 localPosition = new Vector3(
            point.x,
            height,
            point.y
        );

        Vector3 worldPosition =
        floor.position + floor.rotation * localPosition;

        MeasurementPointMarker marker;

        if (markerContainer != null)
        {
            marker = Instantiate(
                markerPrefab,
                worldPosition,
                floor.rotation,
                markerContainer
            );
        }
        else
        {
            marker = Instantiate(
                markerPrefab,
                worldPosition,
                floor.rotation
            );
        }

        marker.SetState(MeasurementPointState.NotMeasured);

        generatedMarkers.Add(marker);
    }

    public void ClearMarkers()
    {
        foreach (MeasurementPointMarker marker in generatedMarkers)
        {
            if (marker != null)
                Destroy(marker.gameObject);
        }

        generatedMarkers.Clear();
    }

    // ==================================================
    // GEOMETRY
    // ==================================================

    private bool IsPointInsidePolygon(
        Vector2 point,
        IReadOnlyList<Vector2> vertices)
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

    private float GetDistanceToPolygonBoundary(
        Vector2 point,
        IReadOnlyList<Vector2> vertices)
    {
        float minDistance = float.PositiveInfinity;

        for (int i = 0; i < vertices.Count; i++)
        {
            Vector2 a = vertices[i];
            Vector2 b = vertices[(i + 1) % vertices.Count];

            float distance = DistanceToSegment(point, a, b);

            minDistance = Mathf.Min(minDistance, distance);
        }

        return minDistance;
    }

    private float DistanceToSegment(
        Vector2 point,
        Vector2 a,
        Vector2 b)
    {
        Vector2 segment = b - a;

        float lengthSquared = segment.sqrMagnitude;

        if (lengthSquared < 0.000001f)
            return Vector2.Distance(point, a);

        float t = Vector2.Dot(point - a, segment) / lengthSquared;

        t = Mathf.Clamp01(t);

        Vector2 closestPoint = a + segment * t;

        return Vector2.Distance(point, closestPoint);
    }
}
