using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

/// <summary>
/// Extracts floor and wall candidates from Niantic NSDK meshes.
/// Geometry is classified in world space and then regularized against world up:
/// floors/ceilings are horizontal and walls are vertical.
/// </summary>
[RequireComponent(typeof(ARMeshManager))]
public class ARMeshScanner : MonoBehaviour
{
    private const string LogTag = "[AR_MESH_SCANNER]";
    private const float NormalEpsilon = 0.00001f;

    [Header("References")]
    [SerializeField] private ARMeshManager meshManager;
    [SerializeField] private RoomScanController scanController;
    [SerializeField] private RoomScanConfig config;
    [SerializeField] private Camera arCamera;

    private readonly List<Vector3> verticesBuffer = new();
    private readonly List<int> indicesBuffer = new();
    private readonly List<SurfaceCluster> surfaceClusters = new();
    private readonly List<SurfaceCluster> horizontalClusters = new();
    private readonly List<WallCandidate> wallCandidates = new();

    private RoomPlaneScanMode currentMode = RoomPlaneScanMode.None;
    private bool isCollecting;
    private Coroutine finishRoutine;

    private float selectedFloorY;
    private bool hasSelectedFloor;

    private sealed class SurfaceCluster
    {
        private Vector3 normalSum;
        private Vector3 positionSum;
        private float areaSum;

        private float minY = float.PositiveInfinity;
        private float maxY = float.NegativeInfinity;
        private float minTangent = float.PositiveInfinity;
        private float maxTangent = float.NegativeInfinity;

        public Vector3 Normal => normalSum.sqrMagnitude > NormalEpsilon
            ? normalSum.normalized
            : Vector3.up;

        public Vector3 Point => areaSum > NormalEpsilon
            ? positionSum / areaSum
            : Vector3.zero;

        public float Area => areaSum;
        public float Height => maxY - minY;
        public float Width => maxTangent - minTangent;
        public float MinY => minY;
        public float MaxY => maxY;

        public SurfaceCluster(Vector3 normal, Vector3 centroid, float triangleArea)
        {
            normalSum = normal * triangleArea;
            positionSum = centroid * triangleArea;
            areaSum = triangleArea;
            AddBounds(centroid);
        }

        public void Add(Vector3 normal, Vector3 centroid, float triangleArea)
        {
            if (Vector3.Dot(Normal, normal) < 0f)
                normal = -normal;

            normalSum += normal * triangleArea;
            positionSum += centroid * triangleArea;
            areaSum += triangleArea;
            AddBounds(centroid);
        }

        private void AddBounds(Vector3 point)
        {
            minY = Mathf.Min(minY, point.y);
            maxY = Mathf.Max(maxY, point.y);

            // For a vertical plane this is the horizontal direction along the wall.
            // For a horizontal plane, width is not used by the floor/ceiling logic.
            Vector3 tangent = Vector3.Cross(Vector3.up, Normal);
            if (tangent.sqrMagnitude < NormalEpsilon)
                tangent = Vector3.right;
            else
                tangent.Normalize();

            float projection = Vector3.Dot(point, tangent);
            minTangent = Mathf.Min(minTangent, projection);
            maxTangent = Mathf.Max(maxTangent, projection);
        }
    }

    private sealed class WallCandidate
    {
        public SurfaceCluster Cluster;
        public float FloorGap;
        public float CeilingGap;
        public int Priority;
    }

    private void Awake()
    {
        if (meshManager == null)
            meshManager = GetComponent<ARMeshManager>();
        if (arCamera == null)
            arCamera = Camera.main;

        if (meshManager == null || scanController == null || config == null || arCamera == null)
        {
            Debug.LogError(
                $"{LogTag} Missing reference(s): " +
                $"ARMeshManager={(meshManager != null)}, " +
                $"RoomScanController={(scanController != null)}, " +
                $"RoomScanConfig={(config != null)}, " +
                $"AR Camera={(arCamera != null)}.",
                this
            );
            enabled = false;
        }
    }

    private void OnEnable()
    {
        if (scanController == null)
            return;

        scanController.StateChanged += OnStateChanged;
        scanController.ScanFinishRequested += OnScanFinishRequested;
    }

    private void Start()
    {
        if (scanController != null)
            OnStateChanged(scanController.CurrentState);
    }

    private void OnDisable()
    {
        if (scanController != null)
        {
            scanController.StateChanged -= OnStateChanged;
            scanController.ScanFinishRequested -= OnScanFinishRequested;
        }

        if (finishRoutine != null)
        {
            StopCoroutine(finishRoutine);
            finishRoutine = null;
        }

        StopCollecting();
    }

    private void OnStateChanged(RoomScanState state)
    {
        switch (state)
        {
            case RoomScanState.RoomScanning:
                StartCollecting(RoomPlaneScanMode.Room);
                break;

            case RoomScanState.FloorScanning:
                StartCollecting(RoomPlaneScanMode.Floor);
                break;

            case RoomScanState.WallScanning:
                RefreshSelectedFloorReference();
                StartCollecting(RoomPlaneScanMode.Wall);
                break;

            case RoomScanState.RoomScanWaiting:
            case RoomScanState.FloorScanWaiting:
            case RoomScanState.WallScanWaiting:
                // Keep the active scan mode while the controller waits for mesh processing.
                break;

            default:
                StopCollecting();
                break;
        }
    }

    private void RefreshSelectedFloorReference()
    {
        PlaneSnapshot floor = scanController != null && scanController.ScanData != null
            ? scanController.ScanData.floor
            : null;

        hasSelectedFloor = floor != null && floor.IsValid();
        if (hasSelectedFloor)
        {
            // The floor is regularized to world-horizontal, so Y is its only relevant coordinate.
            selectedFloorY = floor.position.y;
            Debug.Log($"{LogTag} Selected floor reference: Y={selectedFloorY:F3} m.", this);
        }
        else
        {
            selectedFloorY = 0f;
            Debug.LogWarning($"{LogTag} No confirmed floor reference. Ceiling-based wall ranking is disabled.", this);
        }
    }

    private void StartCollecting(RoomPlaneScanMode mode)
    {
        if (mode == RoomPlaneScanMode.None)
            return;

        currentMode = mode;
        isCollecting = true;

        if (meshManager == null || !meshManager.isActiveAndEnabled)
        {
            Debug.LogWarning($"{LogTag} ARMeshManager is disabled. No mesh updates will be available.", this);
        }

        Debug.Log(
            $"{LogTag} Started collecting {currentMode} candidates. " +
            $"Current mesh chunks: {(meshManager != null ? meshManager.meshes.Count : 0)}.",
            this
        );
    }

    private void StopCollecting()
    {
        isCollecting = false;
        currentMode = RoomPlaneScanMode.None;
    }

    private void OnScanFinishRequested(RoomScanStage requestedStage)
    {
        if (!isCollecting)
            return;

        bool requestMatchesMode =
            (requestedStage == RoomScanStage.RoomScanning && currentMode == RoomPlaneScanMode.Room) ||
            (requestedStage == RoomScanStage.FloorScanning && currentMode == RoomPlaneScanMode.Floor) ||
            (requestedStage == RoomScanStage.WallScanning && currentMode == RoomPlaneScanMode.Wall);

        if (!requestMatchesMode)
        {
            Debug.LogWarning($"{LogTag} Scan finish request does not match the current mode.", this);
            return;
        }

        if (finishRoutine != null)
            StopCoroutine(finishRoutine);

        finishRoutine = StartCoroutine(CollectAfterMeshSettle(currentMode));
    }

    private IEnumerator CollectAfterMeshSettle(RoomPlaneScanMode mode)
    {
        yield return null;

        float delay = Mathf.Max(0f, config.meshSettleDelaySeconds);
        if (delay > 0f)
            yield return new WaitForSecondsRealtime(delay);

        if (!isCollecting || currentMode != mode)
        {
            finishRoutine = null;
            yield break;
        }

        List<PlaneSnapshot> candidates = CollectSurfaceSnapshots(mode, out PlaneSnapshot automaticFloor);
        Debug.Log($"{LogTag} Finished {mode} scan. Candidates: {candidates.Count}.", this);

        StopCollecting();
        finishRoutine = null;

        if (mode == RoomPlaneScanMode.Room)
            scanController.CompleteAutomaticRoomScan(automaticFloor, candidates);
        else
            scanController.BeginPlaneSelection(candidates);
    }

    private List<PlaneSnapshot> CollectSurfaceSnapshots(
        RoomPlaneScanMode mode,
        out PlaneSnapshot automaticFloor)
    {
        automaticFloor = null;
        List<PlaneSnapshot> snapshots = new();

        if (meshManager == null || !meshManager.isActiveAndEnabled)
        {
            Debug.LogWarning($"{LogTag} ARMeshManager is unavailable or disabled.", this);
            return snapshots;
        }

        var meshFilters = meshManager.meshes;
        if (meshFilters == null || meshFilters.Count == 0)
        {
            Debug.LogWarning(
                $"{LogTag} ARMeshManager has no mesh chunks yet. Move the phone around and scan the environment before finishing.",
                this
            );
            return snapshots;
        }

        surfaceClusters.Clear();
        horizontalClusters.Clear();
        wallCandidates.Clear();

        int processedChunks = 0;
        int processedTriangles = 0;
        int acceptedSurfaceTriangles = 0;
        int acceptedHorizontalTriangles = 0;

        float floorDotThreshold = Mathf.Cos(config.meshFloorNormalToleranceDegrees * Mathf.Deg2Rad);
        float wallDotThreshold = Mathf.Sin(config.meshWallNormalToleranceDegrees * Mathf.Deg2Rad);
        float minTriangleArea = Mathf.Max(0.000001f, config.meshMinimumTriangleArea);

        for (int meshIndex = 0; meshIndex < meshFilters.Count; meshIndex++)
        {
            MeshFilter meshFilter = meshFilters[meshIndex];
            if (meshFilter == null || !meshFilter.gameObject.activeInHierarchy)
                continue;

            Mesh mesh = meshFilter.sharedMesh;
            if (mesh == null)
                continue;

            verticesBuffer.Clear();
            try
            {
                mesh.GetVertices(verticesBuffer);
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning($"{LogTag} Could not read vertices from '{meshFilter.name}': {exception.Message}", meshFilter);
                continue;
            }

            if (verticesBuffer.Count < 3)
                continue;

            processedChunks++;
            Transform meshTransform = meshFilter.transform;

            for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                if (mesh.GetTopology(subMesh) != MeshTopology.Triangles)
                    continue;

                indicesBuffer.Clear();
                try
                {
                    mesh.GetTriangles(indicesBuffer, subMesh);
                }
                catch (System.Exception exception)
                {
                    Debug.LogWarning($"{LogTag} Could not read triangles from '{meshFilter.name}': {exception.Message}", meshFilter);
                    continue;
                }

                for (int index = 0; index + 2 < indicesBuffer.Count; index += 3)
                {
                    int i0 = indicesBuffer[index];
                    int i1 = indicesBuffer[index + 1];
                    int i2 = indicesBuffer[index + 2];

                    if (!IsValidVertexIndex(i0, verticesBuffer.Count) ||
                        !IsValidVertexIndex(i1, verticesBuffer.Count) ||
                        !IsValidVertexIndex(i2, verticesBuffer.Count))
                        continue;

                    Vector3 a = meshTransform.TransformPoint(verticesBuffer[i0]);
                    Vector3 b = meshTransform.TransformPoint(verticesBuffer[i1]);
                    Vector3 c = meshTransform.TransformPoint(verticesBuffer[i2]);

                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    float doubleArea = cross.magnitude;
                    if (doubleArea < minTriangleArea * 2f)
                        continue;

                    processedTriangles++;
                    Vector3 normal = cross / doubleArea;
                    Vector3 centroid = (a + b + c) / 3f;
                    float area = doubleArea * 0.5f;

                    if (mode == RoomPlaneScanMode.Floor)
                    {
                        if (TryClassifyHorizontal(normal, floorDotThreshold, out Vector3 horizontalNormal))
                        {
                            acceptedSurfaceTriangles++;
                            AddTriangleToClusters(surfaceClusters, horizontalNormal, centroid, area);
                        }
                    }
                    else if (mode == RoomPlaneScanMode.Wall)
                    {
                        if (TryClassifyWall(normal, wallDotThreshold, out Vector3 wallNormal))
                        {
                            acceptedSurfaceTriangles++;
                            AddTriangleToClusters(surfaceClusters, wallNormal, centroid, area);
                        }

                        // During legacy wall scanning, collect horizontal surfaces above the selected floor.
                        if (hasSelectedFloor &&
                            centroid.y >= selectedFloorY + config.meshMinimumRoomHeightForCeiling &&
                            TryClassifyHorizontal(normal, floorDotThreshold, out Vector3 ceilingNormal))
                        {
                            acceptedHorizontalTriangles++;
                            AddTriangleToClusters(horizontalClusters, ceilingNormal, centroid, area);
                        }
                    }
                    else if (mode == RoomPlaneScanMode.Room)
                    {
                        // One-pass room scan: collect all horizontal surfaces and vertical wall surfaces.
                        if (TryClassifyHorizontal(normal, floorDotThreshold, out Vector3 horizontalNormal))
                        {
                            acceptedHorizontalTriangles++;
                            AddTriangleToClusters(horizontalClusters, horizontalNormal, centroid, area);
                        }

                        if (TryClassifyWall(normal, wallDotThreshold, out Vector3 wallNormal))
                        {
                            acceptedSurfaceTriangles++;
                            AddTriangleToClusters(surfaceClusters, wallNormal, centroid, area);
                        }
                    }
                }
            }
        }

        Camera camera = arCamera != null ? arCamera : Camera.main;
        if (camera == null)
        {
            Debug.LogError($"{LogTag} Camera reference disappeared during mesh collection.", this);
            return snapshots;
        }

        Vector3 cameraPosition = camera.transform.position;

        if (mode == RoomPlaneScanMode.Floor)
        {
            surfaceClusters.Sort((a, b) => b.Area.CompareTo(a.Area));
            AddFloorCandidates(surfaceClusters, snapshots, cameraPosition);
        }
        else if (mode == RoomPlaneScanMode.Wall)
        {
            bool hasCeiling = TryFindCeilingHeight(out float ceilingY, out float ceilingArea);
            BuildAndSortWallCandidates(ceilingY, hasCeiling);
            AddWallCandidates(snapshots, cameraPosition, ceilingY, hasCeiling);

            Debug.Log(
                hasCeiling
                    ? $"{LogTag} Ceiling reference found: Y={ceilingY:F3} m, area={ceilingArea:F2} m², roomHeight={ceilingY - selectedFloorY:F2} m."
                    : $"{LogTag} Ceiling reference not found. Wall candidates will be ranked using floor contact only.",
                this
            );
        }
        else if (mode == RoomPlaneScanMode.Room)
        {
            if (!TrySelectAutomaticFloor(cameraPosition.y, out SurfaceCluster floorCluster))
            {
                Debug.LogWarning($"{LogTag} Automatic room scan could not identify a floor surface.", this);
            }
            else
            {
                selectedFloorY = floorCluster.Point.y;
                hasSelectedFloor = true;
                automaticFloor = new PlaneSnapshot(
                    "mesh-floor-auto",
                    new Vector3(floorCluster.Point.x, selectedFloorY, floorCluster.Point.z),
                    Quaternion.identity,
                    Vector3.up,
                    cameraPosition
                );

                bool hasCeiling = TryFindCeilingHeight(out float ceilingY, out float ceilingArea);
                BuildAndSortWallCandidates(ceilingY, hasCeiling);

                int requestedWallCount = scanController.AutomaticWallCount;
                RoomShape roomShape = scanController.AutomaticRoomShape;
                List<WallCandidate> selectedWallCandidates =
                    SelectAutomaticWallCandidates(
                        requestedWallCount,
                        roomShape,
                        cameraPosition
                    );

                AddWallCandidates(
                    snapshots,
                    cameraPosition,
                    ceilingY,
                    hasCeiling,
                    3,
                    selectedWallCandidates
                );

                Debug.Log(
                    $"{LogTag} Automatic room scan: floorY={selectedFloorY:F3} m, " +
                    (hasCeiling
                        ? $"ceilingY={ceilingY:F3} m, ceilingArea={ceilingArea:F2} m², "
                        : "ceiling=unknown, ") +
                    $"shape={roomShape}, requestedWalls={requestedWallCount}, " +
                    $"distinctCandidates={BuildDistinctWallCandidateList().Count}, " +
                    $"selectedWalls={snapshots.Count}.",
                    this
                );
            }
        }

        Debug.Log(
            $"{LogTag} Mesh analysis: chunks={processedChunks}/{meshFilters.Count}, " +
            $"triangles={processedTriangles}, classified={acceptedSurfaceTriangles}, " +
            $"horizontalCeilingTriangles={acceptedHorizontalTriangles}, " +
            $"surfaceClusters={surfaceClusters.Count}, ceilingClusters={horizontalClusters.Count}, " +
            $"candidates={snapshots.Count}.",
            this
        );

        if (snapshots.Count == 0)
        {
            Debug.LogWarning(
                $"{LogTag} No suitable {mode} surfaces found. Try scanning longer or lowering the mesh surface thresholds in RoomScanConfig.",
                this
            );
        }

        return snapshots;
    }

    private void AddFloorCandidates(
        List<SurfaceCluster> clusters,
        List<PlaneSnapshot> snapshots,
        Vector3 cameraPosition)
    {
        int rejectedByArea = 0;

        for (int i = 0; i < clusters.Count; i++)
        {
            SurfaceCluster cluster = clusters[i];
            if (cluster.Area < config.meshMinimumFloorArea)
            {
                rejectedByArea++;
                continue;
            }

            // Intentionally discard reconstructed tilt. The floor is represented as a world-horizontal plane.
            Vector3 position = new Vector3(cluster.Point.x, cluster.Point.y, cluster.Point.z);
            Quaternion rotation = Quaternion.identity;
            Vector3 normal = Vector3.up;
            string id = $"mesh-floor-{snapshots.Count}";

            snapshots.Add(new PlaneSnapshot(id, position, rotation, normal, cameraPosition));

            Debug.Log(
                $"{LogTag} Floor candidate {id}: area={cluster.Area:F2} m², " +
                $"heightSpread={cluster.Height:F2} m, position={position}, normal={normal}.",
                this
            );
        }

        Debug.Log($"{LogTag} Floor candidates rejected by area: {rejectedByArea}.", this);
    }

    private bool TrySelectAutomaticFloor(float cameraY, out SurfaceCluster selected)
    {
        selected = null;

        // The floor is expected to be the lowest sufficiently large horizontal surface
        // below the camera. This rejects most tables and shelves without relying on semantics.
        for (int i = 0; i < horizontalClusters.Count; i++)
        {
            SurfaceCluster candidate = horizontalClusters[i];
            if (candidate.Area < config.meshMinimumFloorArea)
                continue;

            if (candidate.Point.y > cameraY - 0.2f)
                continue;

            if (selected == null || candidate.Point.y < selected.Point.y)
                selected = candidate;
        }

        if (selected == null)
            return false;

        Debug.Log(
            $"{LogTag} Automatic floor selected: area={selected.Area:F2} m², " +
            $"Y={selected.Point.y:F3} m, spread={selected.Height:F2} m.",
            this
        );
        return true;
    }

    private List<WallCandidate> SelectAutomaticWallCandidates(
        int requestedWallCount,
        RoomShape roomShape,
        Vector3 cameraPosition)
    {
        List<WallCandidate> distinctCandidates = BuildDistinctWallCandidateList();

        if (roomShape == RoomShape.Rectangular)
        {
            if (TrySelectRectangularWallSet(
                distinctCandidates,
                cameraPosition,
                out List<WallCandidate> rectangularWalls))
            {
                Debug.Log(
                    $"{LogTag} Rectangular wall selection succeeded. " +
                    $"Candidates={distinctCandidates.Count}, selected=4.",
                    this
                );
                return rectangularWalls;
            }

            Debug.LogWarning(
                $"{LogTag} Could not find four distinct wall candidates " +
                "forming two opposite pairs with approximately perpendicular directions.",
                this
            );
            return new List<WallCandidate>();
        }

        int targetCount = Mathf.Clamp(requestedWallCount, 3, 8);
        List<WallCandidate> selected = new List<WallCandidate>(targetCount);

        for (int i = 0; i < distinctCandidates.Count && selected.Count < targetCount; i++)
            selected.Add(distinctCandidates[i]);

        Debug.Log(
            $"{LogTag} Custom wall selection: requested={targetCount}, " +
            $"distinctAvailable={distinctCandidates.Count}, selected={selected.Count}.",
            this
        );

        return selected;
    }

    private List<WallCandidate> BuildDistinctWallCandidateList()
    {
        List<WallCandidate> distinct = new List<WallCandidate>();

        // wallCandidates is already sorted by priority and then descending area.
        // Keeping the first candidate in each plane group preserves the strongest observation.
        for (int i = 0; i < wallCandidates.Count; i++)
        {
            WallCandidate candidate = wallCandidates[i];
            bool duplicate = false;

            for (int j = 0; j < distinct.Count; j++)
            {
                if (AreSameWallPlane(candidate, distinct[j]))
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                distinct.Add(candidate);
        }

        return distinct;
    }

    private bool AreSameWallPlane(WallCandidate first, WallCandidate second)
    {
        Vector3 firstNormal = first.Cluster.Normal;
        Vector3 secondNormal = second.Cluster.Normal;

        float angle = Vector3.Angle(firstNormal, secondNormal);
        if (angle > config.automaticWallDuplicateAngleTolerance)
            return false;

        float planeOffset = Mathf.Abs(
            Vector3.Dot(firstNormal, second.Cluster.Point - first.Cluster.Point)
        );

        return planeOffset <= config.automaticWallDuplicateDistanceTolerance;
    }

    private bool TrySelectRectangularWallSet(
        List<WallCandidate> candidates,
        Vector3 cameraPosition,
        out List<WallCandidate> selected)
    {
        selected = null;

        // Limit combinatorial search while retaining the best-ranked observations.
        int count = Mathf.Min(candidates.Count, 24);
        if (count < 4)
            return false;

        float bestScore = float.PositiveInfinity;

        for (int i = 0; i < count - 3; i++)
        {
            for (int j = i + 1; j < count - 2; j++)
            {
                for (int k = j + 1; k < count - 1; k++)
                {
                    for (int l = k + 1; l < count; l++)
                    {
                        EvaluateRectangularPairing(
                            candidates, i, j, k, l, cameraPosition,
                            ref bestScore, ref selected
                        );
                        EvaluateRectangularPairing(
                            candidates, i, k, j, l, cameraPosition,
                            ref bestScore, ref selected
                        );
                        EvaluateRectangularPairing(
                            candidates, i, l, j, k, cameraPosition,
                            ref bestScore, ref selected
                        );
                    }
                }
            }
        }

        return selected != null;
    }

    private void EvaluateRectangularPairing(
        List<WallCandidate> candidates,
        int a0,
        int a1,
        int b0,
        int b1,
        Vector3 cameraPosition,
        ref float bestScore,
        ref List<WallCandidate> bestSelection)
    {
        if (!TryEvaluateOppositeWallPair(
            candidates[a0], candidates[a1], cameraPosition,
            out Vector2 axisA, out float pairErrorA, out float separationA))
            return;

        if (!TryEvaluateOppositeWallPair(
            candidates[b0], candidates[b1], cameraPosition,
            out Vector2 axisB, out float pairErrorB, out float separationB))
            return;

        float orthogonalError = Mathf.Abs(90f - Vector2.Angle(axisA, axisB));
        if (orthogonalError > config.automaticRectangularOrthogonalTolerance)
            return;

        float priorityPenalty =
            (candidates[a0].Priority + candidates[a1].Priority +
             candidates[b0].Priority + candidates[b1].Priority) * 100f;

        float areaSum =
            candidates[a0].Cluster.Area + candidates[a1].Cluster.Area +
            candidates[b0].Cluster.Area + candidates[b1].Cluster.Area;

        float separationPenalty =
            Mathf.Abs(separationA - separationB) * 0.05f;

        float score =
            pairErrorA * pairErrorA +
            pairErrorB * pairErrorB +
            orthogonalError * orthogonalError +
            priorityPenalty +
            separationPenalty -
            Mathf.Log(1f + areaSum) * 0.25f;

        if (score >= bestScore)
            return;

        bestScore = score;
        bestSelection = new List<WallCandidate>
        {
            candidates[a0], candidates[a1],
            candidates[b0], candidates[b1]
        };
    }

    private bool TryEvaluateOppositeWallPair(
        WallCandidate first,
        WallCandidate second,
        Vector3 cameraPosition,
        out Vector2 meanNormal,
        out float angularError,
        out float separation)
    {
        meanNormal = Vector2.zero;
        angularError = 0f;
        separation = 0f;

        Vector3 firstNormal3 = first.Cluster.Normal;
        Vector3 secondNormal3 = second.Cluster.Normal;

        Vector2 firstNormal = new Vector2(firstNormal3.x, firstNormal3.z).normalized;
        Vector2 secondNormal = new Vector2(secondNormal3.x, secondNormal3.z).normalized;

        if (Vector2.Dot(firstNormal, secondNormal) < 0f)
            secondNormal = -secondNormal;

        angularError = Vector2.Angle(firstNormal, secondNormal);
        if (angularError > config.automaticRectangularPairAngleTolerance)
            return false;

        Vector2 sum = firstNormal + secondNormal;
        if (sum.sqrMagnitude < 0.0001f)
            return false;

        meanNormal = sum.normalized;

        Vector2 firstPoint = new Vector2(
            first.Cluster.Point.x,
            first.Cluster.Point.z
        );
        Vector2 secondPoint = new Vector2(
            second.Cluster.Point.x,
            second.Cluster.Point.z
        );
        Vector2 camera = new Vector2(cameraPosition.x, cameraPosition.z);

        separation = Mathf.Abs(Vector2.Dot(meanNormal, secondPoint - firstPoint));
        if (separation < config.automaticMinimumOppositeWallDistance)
            return false;

        float firstCameraSide = Vector2.Dot(meanNormal, camera - firstPoint);
        float secondCameraSide = Vector2.Dot(meanNormal, camera - secondPoint);

        // The user should be between opposite room boundaries when the scan is finished.
        if (Mathf.Abs(firstCameraSide) < 0.05f ||
            Mathf.Abs(secondCameraSide) < 0.05f ||
            Mathf.Sign(firstCameraSide) == Mathf.Sign(secondCameraSide))
            return false;

        return true;
    }

    private bool TryFindCeilingHeight(out float ceilingY, out float ceilingArea)
    {
        ceilingY = 0f;
        ceilingArea = 0f;

        if (!hasSelectedFloor || horizontalClusters.Count == 0)
            return false;

        // A ceiling should be one of the highest sufficiently large horizontal surfaces.
        // Small upper surfaces (shelves, cabinet tops) are rejected by the area threshold.
        SurfaceCluster selected = null;
        for (int i = 0; i < horizontalClusters.Count; i++)
        {
            SurfaceCluster candidate = horizontalClusters[i];
            if (candidate.Area < config.meshCeilingMinimumArea)
                continue;

            if (selected == null || candidate.Point.y > selected.Point.y)
                selected = candidate;
        }

        if (selected == null)
            return false;

        float estimatedRoomHeight = selected.Point.y - selectedFloorY;
        if (estimatedRoomHeight < config.meshMinimumRoomHeightForCeiling ||
            estimatedRoomHeight > config.meshMaximumRoomHeightForCeiling)
            return false;

        ceilingY = selected.Point.y;
        ceilingArea = selected.Area;
        return true;
    }

    private void BuildAndSortWallCandidates(float ceilingY, bool hasCeiling)
    {
        surfaceClusters.Sort((a, b) => b.Area.CompareTo(a.Area));

        for (int i = 0; i < surfaceClusters.Count; i++)
        {
            SurfaceCluster cluster = surfaceClusters[i];

            if (cluster.Area < config.meshMinimumWallArea ||
                cluster.Height < config.meshMinimumWallHeight ||
                cluster.Width < config.meshMinimumWallWidth)
                continue;

            float floorGap = hasSelectedFloor
                ? Mathf.Max(0f, cluster.MinY - selectedFloorY)
                : 0f;

            float ceilingGap = hasCeiling
                ? Mathf.Max(0f, ceilingY - cluster.MaxY)
                : 0f;

            bool touchesFloor = hasSelectedFloor && floorGap <= config.meshWallFloorGapTolerance;
            bool touchesCeiling = hasCeiling && ceilingGap <= config.meshWallCeilingGapTolerance;

            int priority;
            if (hasSelectedFloor && hasCeiling)
            {
                if (touchesFloor && touchesCeiling)
                    priority = 0;
                else if (touchesFloor)
                    priority = 1; // Top gap only: possible cabinet/furniture or incomplete ceiling mesh.
                else if (touchesCeiling)
                    priority = 2; // Bottom gap only: possible scan omission or floating surface.
                else
                    priority = 3; // Gaps at both ends.
            }
            else if (hasSelectedFloor)
            {
                priority = touchesFloor ? 0 : 1;
            }
            else
            {
                priority = 0;
            }

            wallCandidates.Add(new WallCandidate
            {
                Cluster = cluster,
                FloorGap = floorGap,
                CeilingGap = ceilingGap,
                Priority = priority
            });
        }

        wallCandidates.Sort((a, b) =>
        {
            int priorityCompare = a.Priority.CompareTo(b.Priority);
            if (priorityCompare != 0)
                return priorityCompare;
            return b.Cluster.Area.CompareTo(a.Cluster.Area);
        });
    }

    private void AddWallCandidates(
        List<PlaneSnapshot> snapshots,
        Vector3 cameraPosition,
        float ceilingY,
        bool hasCeiling,
        int maximumPriority = 3,
        List<WallCandidate> selectedCandidates = null)
    {
        List<WallCandidate> sourceCandidates = selectedCandidates ?? wallCandidates;

        for (int i = 0; i < sourceCandidates.Count; i++)
        {
            WallCandidate candidate = sourceCandidates[i];
            if (selectedCandidates == null && candidate.Priority > maximumPriority)
                continue;
            SurfaceCluster cluster = candidate.Cluster;

            // The normal is already projected onto XZ and normalized during classification.
            Vector3 normal = cluster.Normal;
            normal.y = 0f;
            normal.Normalize();

            Vector3 position = cluster.Point;
            Quaternion rotation = Quaternion.FromToRotation(Vector3.up, normal);
            string id = $"mesh-wall-{snapshots.Count}";

            snapshots.Add(new PlaneSnapshot(id, position, rotation, normal, cameraPosition));

            Debug.Log(
                $"{LogTag} Wall candidate {id}: priority={candidate.Priority}, " +
                $"area={cluster.Area:F2} m², height={cluster.Height:F2} m, width={cluster.Width:F2} m, " +
                $"floorGap={candidate.FloorGap:F2} m, " +
                (hasCeiling ? $"ceilingGap={candidate.CeilingGap:F2} m, ceilingY={ceilingY:F2} m, " : "ceiling=unknown, ") +
                $"normal={normal}, position={position}.",
                this
            );
        }

        int[] priorityCounts = new int[4];
        for (int i = 0; i < wallCandidates.Count; i++)
            priorityCounts[Mathf.Clamp(wallCandidates[i].Priority, 0, 3)]++;

        Debug.Log(
            $"{LogTag} Wall candidate ranking: bothEnds={priorityCounts[0]}, " +
            $"floorOnly={priorityCounts[1]}, ceilingOnly={priorityCounts[2]}, " +
            $"neitherEnd={priorityCounts[3]}.",
            this
        );
    }

    private static bool IsValidVertexIndex(int index, int vertexCount)
    {
        return index >= 0 && index < vertexCount;
    }

    private static bool TryClassifyHorizontal(
        Vector3 sourceNormal,
        float dotThreshold,
        out Vector3 worldNormal)
    {
        worldNormal = Vector3.up;
        if (sourceNormal.sqrMagnitude < NormalEpsilon)
            return false;

        sourceNormal.Normalize();
        return Mathf.Abs(Vector3.Dot(sourceNormal, Vector3.up)) >= dotThreshold;
    }

    private static bool TryClassifyWall(
        Vector3 sourceNormal,
        float verticalNormalDotThreshold,
        out Vector3 worldNormal)
    {
        worldNormal = Vector3.zero;
        if (sourceNormal.sqrMagnitude < NormalEpsilon)
            return false;

        sourceNormal.Normalize();
        if (Mathf.Abs(Vector3.Dot(sourceNormal, Vector3.up)) > verticalNormalDotThreshold)
            return false;

        // Remove the vertical component so all accepted wall normals are world-horizontal.
        worldNormal = Vector3.ProjectOnPlane(sourceNormal, Vector3.up);
        if (worldNormal.sqrMagnitude < NormalEpsilon)
            return false;

        worldNormal.Normalize();

        // Canonicalize opposite triangle winding into one direction.
        if (worldNormal.x < -NormalEpsilon ||
            (Mathf.Abs(worldNormal.x) <= NormalEpsilon && worldNormal.z < 0f))
            worldNormal = -worldNormal;

        return true;
    }

    private void AddTriangleToClusters(
        List<SurfaceCluster> targetClusters,
        Vector3 normal,
        Vector3 centroid,
        float area)
    {
        float maxAngle = Mathf.Max(0.1f, config.meshClusterNormalToleranceDegrees);
        float maxDistance = Mathf.Max(0.001f, config.meshPlaneDistanceTolerance);

        SurfaceCluster bestCluster = null;
        float bestScore = float.PositiveInfinity;

        for (int i = 0; i < targetClusters.Count; i++)
        {
            SurfaceCluster cluster = targetClusters[i];
            float angle = Vector3.Angle(cluster.Normal, normal);
            if (angle > maxAngle)
                continue;

            float distance = Mathf.Abs(Vector3.Dot(cluster.Normal, centroid - cluster.Point));
            if (distance > maxDistance)
                continue;

            float score = angle / maxAngle + distance / maxDistance;
            if (score < bestScore)
            {
                bestScore = score;
                bestCluster = cluster;
            }
        }

        if (bestCluster == null)
            targetClusters.Add(new SurfaceCluster(normal, centroid, area));
        else
            bestCluster.Add(normal, centroid, area);
    }
}
