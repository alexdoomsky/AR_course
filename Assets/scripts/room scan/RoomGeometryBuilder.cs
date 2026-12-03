
using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class RoomGeometryBuilder
{
    private const float Epsilon = 0.0001f;
    private const float InsideTolerance = 0.02f;
    private const float MinimumArea = 0.01f;

    private const string LogTag = "[ROOM_GEOMETRY]";

    private struct WallLine
    {
        public Vector2 normal;
        public Vector2 point;
        public float insideSign;

        public WallLine(
            Vector2 normal,
            Vector2 point,
            float insideSign)
        {
            this.normal = normal;
            this.point = point;
            this.insideSign = insideSign;
        }

        public float Evaluate(Vector2 position)
        {
            return Vector2.Dot(
                normal,
                position - point
            ) * insideSign;
        }
    }

    public static bool TryBuild(
        RoomScanData scanData,
        out RoomPolygon polygon,
        out string error)
    {
        polygon = null;
        error = null;

        StringBuilder log = new StringBuilder();

        log.AppendLine($"{LogTag} ===== BUILD START =====");

        if (scanData == null)
        {
            return Fail("Room scan data is null.", log, out error);
        }

        if (!scanData.HasFloor)
        {
            return Fail("Floor has not been selected.", log, out error);
        }

        if (scanData.walls == null || scanData.walls.Count < 3)
        {
            return Fail("At least three walls are required.", log, out error);
        }

        PlaneSnapshot floor = scanData.floor;

        Quaternion inverseFloorRotation =
        Quaternion.Inverse(floor.rotation);

        List<WallLine> wallLines = new();

        Vector2 firstWallDirection = Vector2.zero;

        log.AppendLine($"Floor position: {floor.position}");
        log.AppendLine($"Floor rotation: {floor.rotation}");
        log.AppendLine($"Walls count: {scanData.walls.Count}");
        log.AppendLine($"Inside tolerance: {InsideTolerance}");

        // Подготовка стен.
        for (int i = 0; i < scanData.walls.Count; i++)
        {
            PlaneSnapshot wall = scanData.walls[i];

            if (wall == null || !wall.IsValid())
            {
                return Fail(
                    $"Wall {i} has an invalid snapshot.",
                    log,
                    out error
                );
            }

            if (!wall.hasCameraPosition)
            {
                return Fail(
                    $"Wall {i} does not contain camera position.",
                    log,
                    out error
                );
            }

            Vector3 localWallPosition =
            inverseFloorRotation *
            (wall.position - floor.position);

            Vector3 localWallNormal =
            inverseFloorRotation * wall.normal;

            Vector3 localCameraPosition =
            inverseFloorRotation *
            (wall.cameraPosition - floor.position);

            Vector2 wallPosition = new Vector2(
                localWallPosition.x,
                localWallPosition.z
            );

            Vector2 wallNormal = new Vector2(
                localWallNormal.x,
                localWallNormal.z
            );

            if (wallNormal.sqrMagnitude < Epsilon)
            {
                return Fail(
                    $"Wall {i} has invalid orientation relative to floor.",
                    log,
                    out error
                );
            }

            wallNormal.Normalize();

            Vector2 cameraPosition = new Vector2(
                localCameraPosition.x,
                localCameraPosition.z
            );

            float cameraSide = Vector2.Dot(
                wallNormal,
                cameraPosition - wallPosition
            );

            if (Mathf.Abs(cameraSide) < Epsilon)
            {
                return Fail(
                    $"Camera is too close to wall {i} to determine inside side.",
                    log,
                    out error
                );
            }

            float insideSign = Mathf.Sign(cameraSide);

            wallLines.Add(new WallLine(
                wallNormal,
                wallPosition,
                insideSign
            ));

            log.AppendLine();
            log.AppendLine($"--- WALL {i} ---");
            log.AppendLine($"ID: {wall.id}");
            log.AppendLine($"World position: {wall.position}");
            log.AppendLine($"World normal: {wall.normal}");
            log.AppendLine($"World camera position: {wall.cameraPosition}");
            log.AppendLine($"Local position: {localWallPosition}");
            log.AppendLine($"Local normal: {localWallNormal}");
            log.AppendLine($"2D position: {wallPosition}");
            log.AppendLine($"2D normal: {wallNormal}");
            log.AppendLine($"2D camera position: {cameraPosition}");
            log.AppendLine($"Camera side: {cameraSide:F5}");
            log.AppendLine($"Inside sign: {insideSign}");
            log.AppendLine($"Normal length: {wallNormal.magnitude:F5}");

            if (firstWallDirection == Vector2.zero)
            {
                firstWallDirection = new Vector2(
                    wallNormal.y,
                    -wallNormal.x
                ).normalized;
            }
        }

        // Поиск пересечений.
        List<Vector2> intersections = new();

        int totalPairs = 0;
        int intersectedPairs = 0;
        int parallelPairs = 0;
        int acceptedIntersections = 0;
        int rejectedIntersections = 0;

        int[] rejectedByWall = new int[wallLines.Count];

        log.AppendLine();
        log.AppendLine("===== INTERSECTIONS =====");

        for (int i = 0; i < wallLines.Count; i++)
        {
            for (int j = i + 1; j < wallLines.Count; j++)
            {
                totalPairs++;

                WallLine first = wallLines[i];
                WallLine second = wallLines[j];

                float determinant =
                first.normal.x * second.normal.y -
                first.normal.y * second.normal.x;

                if (!TryIntersectLines(
                    first,
                    second,
                    out Vector2 intersection))
                {
                    parallelPairs++;

                    log.AppendLine(
                        $"WALL {i} + WALL {j}: PARALLEL, " +
                        $"determinant = {determinant:F6}"
                    );

                    continue;
                }

                intersectedPairs++;

                bool isInside = true;

                int firstRejectingWall = -1;
                float firstRejectingValue = 0f;

                StringBuilder evaluations = new StringBuilder();

                for (int k = 0; k < wallLines.Count; k++)
                {
                    float value = wallLines[k].Evaluate(intersection);

                    bool passes = value >= -InsideTolerance;

                    evaluations.Append(
                        $"W{k}={value:F4} ({(passes ? "OK" : "REJECT")}) "
                    );

                    if (!passes)
                    {
                        rejectedByWall[k]++;

                        if (isInside)
                        {
                            firstRejectingWall = k;
                            firstRejectingValue = value;
                        }

                        isInside = false;
                    }
                }

                log.AppendLine();
                log.AppendLine($"WALL {i} + WALL {j}");
                log.AppendLine($"Determinant: {determinant:F6}");
                log.AppendLine($"Intersection: {intersection}");
                log.AppendLine($"Evaluations: {evaluations}");

                if (isInside)
                {
                    acceptedIntersections++;
                    intersections.Add(intersection);

                    log.AppendLine("RESULT: ACCEPTED");
                }
                else
                {
                    rejectedIntersections++;

                    log.AppendLine(
                        $"RESULT: REJECTED, first rejecting wall: " +
                        $"{firstRejectingWall}, " +
                        $"value: {firstRejectingValue:F5}"
                    );
                }
            }
        }

        // Итоговая статистика пересечений.
        log.AppendLine();
        log.AppendLine("===== INTERSECTION SUMMARY =====");
        log.AppendLine($"Total pairs: {totalPairs}");
        log.AppendLine($"Intersected pairs: {intersectedPairs}");
        log.AppendLine($"Parallel pairs: {parallelPairs}");
        log.AppendLine($"Accepted intersections: {acceptedIntersections}");
        log.AppendLine($"Rejected intersections: {rejectedIntersections}");

        log.AppendLine();
        log.AppendLine("===== REJECTIONS BY WALL =====");

        for (int i = 0; i < rejectedByWall.Length; i++)
        {
            log.AppendLine(
                $"Wall {i} ({scanData.walls[i].id}): " +
                $"{rejectedByWall[i]} rejected points"
            );
        }

        if (intersections.Count < 3)
        {
            log.AppendLine();
            log.AppendLine("BUILD RESULT: FAILED");
            log.AppendLine("Reason: Not enough valid intersections.");
            log.AppendLine($"{LogTag} ===== BUILD END =====");

            error =
            "Could not find enough valid wall intersections. " +
            "Check wall positions and camera directions.";

            Debug.LogError(log.ToString());

            return false;
        }

        // Построение выпуклой оболочки.
        List<Vector2> hull = BuildConvexHull(intersections);

        log.AppendLine();
        log.AppendLine("===== CONVEX HULL =====");
        log.AppendLine($"Hull points count: {hull.Count}");

        if (hull.Count < 3)
        {
            log.AppendLine("BUILD RESULT: FAILED");
            log.AppendLine("Reason: Invalid convex hull.");
            log.AppendLine($"{LogTag} ===== BUILD END =====");

            error = "Failed to build a valid room polygon.";

            Debug.LogError(log.ToString());

            return false;
        }

        float area = Mathf.Abs(SignedArea(hull));

        log.AppendLine($"Polygon area: {area:F4}");

        if (area < MinimumArea)
        {
            log.AppendLine("BUILD RESULT: FAILED");
            log.AppendLine("Reason: Polygon area is too small.");
            log.AppendLine($"{LogTag} ===== BUILD END =====");

            error = "Room polygon area is too small.";

            Debug.LogError(log.ToString());

            return false;
        }

        polygon = new RoomPolygon(
            hull,
            firstWallDirection
        );

        log.AppendLine();
        log.AppendLine("BUILD RESULT: SUCCESS");
        log.AppendLine($"{LogTag} ===== BUILD END =====");

        Debug.Log(log.ToString());

        return true;
    }

    private static bool Fail(
        string message,
        StringBuilder log,
        out string error)
    {
        error = message;

        log.AppendLine();
        log.AppendLine($"BUILD RESULT: FAILED");
        log.AppendLine($"Reason: {message}");
        log.AppendLine($"{LogTag} ===== BUILD END =====");

        Debug.LogError(log.ToString());

        return false;
    }

    private static bool TryIntersectLines(
        WallLine first,
        WallLine second,
        out Vector2 intersection)
    {
        intersection = Vector2.zero;

        float determinant =
        first.normal.x * second.normal.y -
        first.normal.y * second.normal.x;

        if (Mathf.Abs(determinant) < Epsilon)
            return false;

        float firstConstant = Vector2.Dot(
            first.normal,
            first.point
        );

        float secondConstant = Vector2.Dot(
            second.normal,
            second.point
        );

        float x =
        (firstConstant * second.normal.y -
        first.normal.y * secondConstant) / determinant;

        float y =
        (first.normal.x * secondConstant -
        firstConstant * second.normal.x) / determinant;

        intersection = new Vector2(x, y);

        return true;
    }

    private static List<Vector2> BuildConvexHull(
        List<Vector2> points)
    {
        List<Vector2> sorted = new();

        foreach (Vector2 point in points)
        {
            bool duplicate = false;

            foreach (Vector2 existing in sorted)
            {
                if (Vector2.Distance(point, existing) < 0.001f)
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                sorted.Add(point);
        }

        sorted.Sort((a, b) =>
        {
            int xComparison = a.x.CompareTo(b.x);

            if (xComparison != 0)
                return xComparison;

            return a.y.CompareTo(b.y);
        });

        if (sorted.Count < 3)
            return new List<Vector2>();

        List<Vector2> hull = new();

        foreach (Vector2 point in sorted)
        {
            while (hull.Count >= 2 &&
                Cross(
                    hull[hull.Count - 1] - hull[hull.Count - 2],
                    point - hull[hull.Count - 1]
                ) <= Epsilon)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(point);
        }

        int lowerHullCount = hull.Count;

        for (int i = sorted.Count - 2; i >= 0; i--)
        {
            Vector2 point = sorted[i];

            while (hull.Count > lowerHullCount &&
                Cross(
                    hull[hull.Count - 1] - hull[hull.Count - 2],
                    point - hull[hull.Count - 1]
                ) <= Epsilon)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(point);
        }

        if (hull.Count > 1)
            hull.RemoveAt(hull.Count - 1);

        return hull;
    }

    private static float Cross(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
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
}
