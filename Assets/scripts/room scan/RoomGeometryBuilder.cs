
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
        return TryBuild(
            scanData,
            RoomShape.Freeform,
            out polygon,
            out error
        );
    }

    public static bool TryBuild(
        RoomScanData scanData,
        RoomShape roomShape,
        out RoomPolygon polygon,
        out string error)
    {
        if (roomShape == RoomShape.Rectangular)
        {
            return TryBuildRectangular(
                scanData,
                out polygon,
                out error
            );
        }

        return TryBuildFreeform(
            scanData,
            out polygon,
            out error
        );
    }

    private static bool TryBuildFreeform(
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


    // ==================================================
    // RECTANGULAR ROOM BUILDER
    // ==================================================

    private const float MaximumRectangularCorrectionAngle = 20f;

    private struct WallSource
    {
        public Vector2 normal;
        public Vector2 point;
        public Vector2 cameraPosition;
    }

    private static bool TryBuildRectangular(
        RoomScanData scanData,
        out RoomPolygon polygon,
        out string error)
    {
        polygon = null;
        error = null;

        StringBuilder log = new StringBuilder();
        log.AppendLine($"{LogTag} ===== RECTANGULAR BUILD START =====");

        if (scanData == null)
            return Fail("Room scan data is null.", log, out error);

        if (!scanData.HasFloor)
            return Fail("Floor has not been selected.", log, out error);

        if (scanData.walls == null || scanData.walls.Count != 4)
        {
            return Fail(
                "A rectangular room requires exactly four walls.",
                log,
                out error
            );
        }

        PlaneSnapshot floor = scanData.floor;
        Quaternion inverseFloorRotation =
            Quaternion.Inverse(floor.rotation);

        List<WallSource> walls = new List<WallSource>(4);

        for (int i = 0; i < scanData.walls.Count; i++)
        {
            PlaneSnapshot wall = scanData.walls[i];

            if (wall == null || !wall.IsValid())
                return Fail($"Wall {i} has an invalid snapshot.", log, out error);

            if (!wall.hasCameraPosition)
            {
                return Fail(
                    $"Wall {i} does not contain camera position.",
                    log,
                    out error
                );
            }

            Vector3 localPosition =
                inverseFloorRotation * (wall.position - floor.position);

            Vector3 localNormal =
                inverseFloorRotation * wall.normal;

            Vector3 localCameraPosition =
                inverseFloorRotation * (wall.cameraPosition - floor.position);

            Vector2 point = new Vector2(localPosition.x, localPosition.z);
            Vector2 normal = new Vector2(localNormal.x, localNormal.z);
            Vector2 cameraPosition = new Vector2(
                localCameraPosition.x,
                localCameraPosition.z
            );

            if (normal.sqrMagnitude < Epsilon)
            {
                return Fail(
                    $"Wall {i} has invalid orientation relative to floor.",
                    log,
                    out error
                );
            }

            normal.Normalize();

            if (Mathf.Abs(Vector2.Dot(normal, cameraPosition - point)) < Epsilon)
            {
                return Fail(
                    $"Camera is too close to wall {i} to determine inside side.",
                    log,
                    out error
                );
            }

            walls.Add(new WallSource
            {
                normal = normal,
                point = point,
                cameraPosition = cameraPosition
            });

            log.AppendLine(
                $"Wall {i}: point={point}, normal={normal}, camera={cameraPosition}"
            );
        }

        // Для четырёх стен существует ровно три варианта разбиения
        // на две пары противоположных стен.
        int[][] pairings =
        {
            new[] { 0, 1, 2, 3 },
            new[] { 0, 2, 1, 3 },
            new[] { 0, 3, 1, 2 }
        };

        int bestPairingIndex = -1;
        float bestScore = float.PositiveInfinity;
        Vector2 bestAxisA = Vector2.zero;
        Vector2 bestAxisB = Vector2.zero;
        float bestPairAError = 0f;
        float bestPairBError = 0f;
        float bestOrthogonalError = 0f;

        for (int i = 0; i < pairings.Length; i++)
        {
            int[] pairing = pairings[i];

            if (!TryEvaluatePairing(
                walls,
                pairing[0],
                pairing[1],
                pairing[2],
                pairing[3],
                out Vector2 axisA,
                out Vector2 axisB,
                out float pairAError,
                out float pairBError,
                out float orthogonalError,
                out float score))
            {
                continue;
            }

            log.AppendLine(
                $"Pairing {i}: ({pairing[0]},{pairing[1]}) + " +
                $"({pairing[2]},{pairing[3]}), " +
                $"pairErrors=({pairAError:F2},{pairBError:F2}), " +
                $"orthogonalError={orthogonalError:F2}, score={score:F2}"
            );

            if (score < bestScore)
            {
                bestScore = score;
                bestPairingIndex = i;
                bestAxisA = axisA;
                bestAxisB = axisB;
                bestPairAError = pairAError;
                bestPairBError = pairBError;
                bestOrthogonalError = orthogonalError;
            }
        }

        if (bestPairingIndex < 0)
        {
            return Fail(
                "Could not identify two pairs of opposite walls.",
                log,
                out error
            );
        }

        int[] bestPairing = pairings[bestPairingIndex];

        // Сдвигаем обе средние оси навстречу друг другу на половину
        // ошибки, чтобы получить строго перпендикулярные направления.
        float angleA = Mathf.Atan2(bestAxisA.y, bestAxisA.x) * Mathf.Rad2Deg;
        float angleB = Mathf.Atan2(bestAxisB.y, bestAxisB.x) * Mathf.Rad2Deg;

        float delta = Mathf.Repeat(angleB - angleA, 180f);
        float orthogonalCorrection = delta - 90f;

        float correctedAngleA = angleA + orthogonalCorrection * 0.5f;
        float correctedAngleB = angleB - orthogonalCorrection * 0.5f;

        Vector2 correctedAxisA = DirectionFromAngle(correctedAngleA);
        Vector2 correctedAxisB = DirectionFromAngle(correctedAngleB);

        log.AppendLine(
            $"Selected pairing: ({bestPairing[0]},{bestPairing[1]}) + " +
            $"({bestPairing[2]},{bestPairing[3]})"
        );
        log.AppendLine(
            $"Pair errors: A={bestPairAError:F2}, B={bestPairBError:F2}, " +
            $"orthogonal={bestOrthogonalError:F2}"
        );
        log.AppendLine(
            $"Corrected axes: A={correctedAxisA}, B={correctedAxisB}"
        );

        List<WallLine> correctedLines = new List<WallLine>(4);

        for (int i = 0; i < 4; i++)
        {
            bool belongsToPairA =
                i == bestPairing[0] || i == bestPairing[1];

            Vector2 axis = belongsToPairA
                ? correctedAxisA
                : correctedAxisB;

            // Сохраняем исходную ориентацию нормали конкретной стены.
            // Это позволяет не менять смысл camera-side.
            if (Vector2.Dot(axis, walls[i].normal) < 0f)
                axis = -axis;

            float cameraSide = Vector2.Dot(
                axis,
                walls[i].cameraPosition - walls[i].point
            );

            if (Mathf.Abs(cameraSide) < Epsilon)
            {
                return Fail(
                    $"Could not determine the inside side of wall {i} after correction.",
                    log,
                    out error
                );
            }

            float deviation = UnsignedAngle(axis, walls[i].normal);

            log.AppendLine(
                $"Wall {i}: correctedNormal={axis}, " +
                $"angularCorrection={deviation:F2} degrees, " +
                $"cameraSide={cameraSide:F4}"
            );

            if (deviation > MaximumRectangularCorrectionAngle)
            {
                return Fail(
                    $"Wall {i} requires an excessive normal correction " +
                    $"({deviation:F1} degrees). Scan the wall again.",
                    log,
                    out error
                );
            }

            correctedLines.Add(new WallLine(
                axis,
                walls[i].point,
                Mathf.Sign(cameraSide)
            ));
        }

        // Пересекаем только стены из разных противоположных пар.
        // В результате должны получиться ровно четыре угла.
        List<Vector2> intersections = new List<Vector2>(4);

        for (int a = 0; a < 2; a++)
        {
            int wallA = bestPairing[a];

            for (int b = 2; b < 4; b++)
            {
                int wallB = bestPairing[b];

                if (!TryIntersectLines(
                    correctedLines[wallA],
                    correctedLines[wallB],
                    out Vector2 intersection))
                {
                    return Fail(
                        "Could not intersect the corrected wall planes.",
                        log,
                        out error
                    );
                }

                for (int k = 0; k < correctedLines.Count; k++)
                {
                    float insideValue =
                        correctedLines[k].Evaluate(intersection);

                    if (insideValue < -InsideTolerance)
                    {
                        return Fail(
                            $"The intersection of walls {wallA} and {wallB} " +
                            $"is outside wall {k}. " +
                            "Make sure you were standing inside the room while scanning.",
                            log,
                            out error
                        );
                    }
                }

                intersections.Add(intersection);

                log.AppendLine(
                    $"Corner ({wallA},{wallB}) = {intersection}"
                );
            }
        }

        List<Vector2> hull = BuildConvexHull(intersections);

        if (hull.Count != 4)
        {
            return Fail(
                "Could not produce four room corners after correction.",
                log,
                out error
            );
        }

        float area = Mathf.Abs(SignedArea(hull));

        if (area < MinimumArea)
        {
            return Fail(
                "The resulting room area is too small.",
                log,
                out error
            );
        }

        float minEdgeLength = float.PositiveInfinity;
        float maxEdgeLength = 0f;

        for (int i = 0; i < hull.Count; i++)
        {
            float edgeLength = Vector2.Distance(
                hull[i],
                hull[(i + 1) % hull.Count]
            );

            minEdgeLength = Mathf.Min(minEdgeLength, edgeLength);
            maxEdgeLength = Mathf.Max(maxEdgeLength, edgeLength);
        }

        if (minEdgeLength < 0.2f || maxEdgeLength > 30f)
        {
            return Fail(
                "The resulting room dimensions appear invalid. " +
                "Check the selected walls.",
                log,
                out error
            );
        }

        Vector2 firstWallNormal = correctedLines[0].normal;
        Vector2 firstWallDirection = new Vector2(
            firstWallNormal.y,
            -firstWallNormal.x
        ).normalized;

        polygon = new RoomPolygon(hull, firstWallDirection);

        log.AppendLine(
            $"Rectangular polygon: vertices={hull.Count}, " +
            $"area={area:F3} m², perimeter={polygon.Perimeter:F3} m"
        );
        log.AppendLine($"{LogTag} ===== RECTANGULAR BUILD SUCCESS =====");

        Debug.Log(log.ToString());

        return true;
    }

    private static bool TryEvaluatePairing(
        List<WallSource> walls,
        int a0,
        int a1,
        int b0,
        int b1,
        out Vector2 axisA,
        out Vector2 axisB,
        out float pairAError,
        out float pairBError,
        out float orthogonalError,
        out float score)
    {
        axisA = Vector2.zero;
        axisB = Vector2.zero;
        pairAError = 0f;
        pairBError = 0f;
        orthogonalError = 0f;
        score = float.PositiveInfinity;

        if (!TryGetMeanNormal(
            walls[a0].normal,
            walls[a1].normal,
            out axisA,
            out pairAError))
        {
            return false;
        }

        if (!TryGetMeanNormal(
            walls[b0].normal,
            walls[b1].normal,
            out axisB,
            out pairBError))
        {
            return false;
        }

        float angleA = Mathf.Atan2(axisA.y, axisA.x) * Mathf.Rad2Deg;
        float angleB = Mathf.Atan2(axisB.y, axisB.x) * Mathf.Rad2Deg;

        float delta = Mathf.Repeat(angleB - angleA, 180f);
        orthogonalError = Mathf.Abs(delta - 90f);

        score =
            pairAError * pairAError +
            pairBError * pairBError +
            orthogonalError * orthogonalError;

        return true;
    }

    private static bool TryGetMeanNormal(
        Vector2 first,
        Vector2 second,
        out Vector2 mean,
        out float pairError)
    {
        mean = Vector2.zero;
        pairError = 0f;

        if (Vector2.Dot(first, second) < 0f)
            second = -second;

        Vector2 sum = first + second;

        if (sum.sqrMagnitude < Epsilon)
            return false;

        mean = sum.normalized;

        pairError = UnsignedAngle(first, second);

        return true;
    }

    private static Vector2 DirectionFromAngle(float angleDegrees)
    {
        float radians = angleDegrees * Mathf.Deg2Rad;

        return new Vector2(
            Mathf.Cos(radians),
            Mathf.Sin(radians)
        ).normalized;
    }

    private static float UnsignedAngle(Vector2 first, Vector2 second)
    {
        float angle = Vector2.Angle(first, second);

        return Mathf.Min(angle, 180f - angle);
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
