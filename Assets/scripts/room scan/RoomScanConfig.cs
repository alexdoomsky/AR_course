using UnityEngine;

public enum RoomShape
{
    Freeform,
    Rectangular
}

[CreateAssetMenu(
    fileName = "RoomScanConfig",
    menuName = "Room Scan/Scan Config"
)]
public class RoomScanConfig : ScriptableObject
{
    [Header("Workflow")]
    [Min(3)] public int defaultAutomaticWallCount = 4;
    public RoomShape roomShape = RoomShape.Freeform;

    public bool enableFurnitureScanning = false;
    public bool enableMeasurementPointPreview = true;
    public bool enableSignalMeasuring = true;
    public bool enableHeatmapPreview = true;

    [Header("Instructions")]
    [TextArea(2, 4)] public string roomScanInstruction = "Walk around the room and scan the floor, walls, and ceiling. Then tap Build Room.";
    [TextArea(2, 4)] public string floorInstruction;
    [TextArea(2, 4)] public string wallInstruction;
    [TextArea(2, 4)] public string furnitureInstruction;
    [TextArea(2, 4)] public string measurementPointInstruction = "Review the measurement point positions.";
    [TextArea(2, 4)] public string signalMeasuringInstruction = "Walk to the points to collect Wi-Fi signal measurements.";
    [TextArea(2, 4)] public string heatmapInstruction = "The heatmap is ready.";
    [TextArea(2, 4)] public string completedInstruction = "Process completed.";

    [Header("Progress")]
    public string roomScanProgressFormat = "Room scanning";
    public string floorProgressFormat = "Floor: {0}";
    public string wallProgressFormat = "Walls confirmed: {0} / {1}";
    public string furnitureProgressFormat = "Furniture scanning";
    public string measurementPointProgressFormat = "Measurement points: {0}";
    public string signalMeasuringProgressFormat = "Measuring Wi-Fi signal";

    [Header("Button Labels")]
    public string finishRoomScanButtonLabel = "Build Room";
    public string finishPlaneScanButtonLabel = "Finish Scan";
    public string confirmFloorButton = "Confirm Floor";
    public string confirmWallButton = "Confirm Wall";
    public string finishWallsButton = "Continue";
    public string finishFurnitureButton = "Finish Furniture Scan";
    public string startSignalMeasurementButton = "Start Measurements";
    public string finishSignalMeasurementButton = "Finish Measurements";
    public string finishHeatmapPreviewButton = "Finish Preview";

    [Header("Scan Settings")]
    [Min(1)] public int minimumWalls = 4;

    [Header("Automatic Wall Selection")]
    [Tooltip("Candidates with similar normals and nearly identical plane offsets are treated as fragments of the same wall.")]
    [Range(1f, 45f)] public float automaticWallDuplicateAngleTolerance = 25f;
    [Tooltip("Maximum normal-direction offset between fragments considered to belong to the same wall, in meters.")]
    [Min(0.05f)] public float automaticWallDuplicateDistanceTolerance = 0.6f;
    [Tooltip("Minimum distance between opposite walls in a rectangular room, in meters.")]
    [Min(0.5f)] public float automaticMinimumOppositeWallDistance = 1.0f;
    [Tooltip("Maximum angular deviation allowed when pairing opposite walls for rectangular selection.")]
    [Range(1f, 45f)] public float automaticRectangularPairAngleTolerance = 25f;
    [Tooltip("Maximum deviation from 90 degrees between the two rectangular wall directions.")]
    [Range(1f, 45f)] public float automaticRectangularOrthogonalTolerance = 35f;

    [Header("Plane Filtering (legacy)")]
    [Tooltip("Maximum angular difference between surface normals when merging nearby regions, in degrees.")]
    [Range(0f, 45f)] public float parallelPlaneAngleTolerance = 5f;
    [Tooltip("Maximum distance between regions merged into one surface during mesh analysis, in meters.")]
    [Min(0f)] public float parallelPlaneDistanceTolerance = 0.15f;

    [Header("Mesh Surface Detection")]
    [Tooltip("Allowed deviation of a horizontal surface normal from world up.")]
    [Range(1f, 45f)] public float meshFloorNormalToleranceDegrees = 20f;
    [Tooltip("Allowed deviation of a vertical surface normal from the world horizontal plane.")]
    [Range(1f, 45f)] public float meshWallNormalToleranceDegrees = 18f;
    [Tooltip("Maximum normal angle difference when merging triangles into one cluster.")]
    [Range(1f, 45f)] public float meshClusterNormalToleranceDegrees = 18f;
    [Tooltip("Maximum distance from a triangle to the cluster plane, in meters.")]
    [Min(0.01f)] public float meshPlaneDistanceTolerance = 0.15f;
    [Tooltip("Triangles smaller than this area are ignored, in square meters.")]
    [Min(0.000001f)] public float meshMinimumTriangleArea = 0.0001f;
    [Tooltip("Minimum total floor cluster area, in square meters.")]
    [Min(0f)] public float meshMinimumFloorArea = 0.5f;
    [Tooltip("Minimum total wall cluster area, in square meters.")]
    [Min(0f)] public float meshMinimumWallArea = 1.0f;
    [Tooltip("Minimum vertical height of a wall candidate, in meters.")]
    [Min(0f)] public float meshMinimumWallHeight = 1.2f;
    [Tooltip("Minimum width of a wall candidate, in meters.")]
    [Min(0f)] public float meshMinimumWallWidth = 0.8f;

    [Header("Ceiling Reference")]
    [Tooltip("Minimum area of an upper horizontal cluster to consider it a ceiling, in square meters.")]
    [Min(0f)] public float meshCeilingMinimumArea = 1.0f;
    [Tooltip("Minimum room height above the selected floor for a horizontal surface to qualify as a ceiling, in meters.")]
    [Min(0.5f)] public float meshMinimumRoomHeightForCeiling = 1.8f;
    [Tooltip("Maximum room height for the ceiling reference, in meters.")]
    [Min(1f)] public float meshMaximumRoomHeightForCeiling = 4.5f;

    [Header("Wall Candidate Ranking")]
    [Tooltip("Maximum gap between the bottom of a candidate and the floor to consider it floor-connected, in meters.")]
    [Min(0f)] public float meshWallFloorGapTolerance = 0.35f;
    [Tooltip("Maximum gap between the top of a candidate and the ceiling to consider it ceiling-connected, in meters.")]
    [Min(0f)] public float meshWallCeilingGapTolerance = 0.35f;

    [Header("Mesh Timing")]
    [Tooltip("Delay before reading the mesh after the user finishes scanning.")]
    [Min(0f)] public float meshSettleDelaySeconds = 0.3f;

    private void OnValidate()
    {
        minimumWalls = Mathf.Max(1, minimumWalls);
        defaultAutomaticWallCount = Mathf.Clamp(defaultAutomaticWallCount, 3, 8);
        automaticWallDuplicateAngleTolerance = Mathf.Clamp(automaticWallDuplicateAngleTolerance, 1f, 45f);
        automaticWallDuplicateDistanceTolerance = Mathf.Max(0.05f, automaticWallDuplicateDistanceTolerance);
        automaticMinimumOppositeWallDistance = Mathf.Max(0.5f, automaticMinimumOppositeWallDistance);
        automaticRectangularPairAngleTolerance = Mathf.Clamp(automaticRectangularPairAngleTolerance, 1f, 45f);
        automaticRectangularOrthogonalTolerance = Mathf.Clamp(automaticRectangularOrthogonalTolerance, 1f, 45f);
        parallelPlaneAngleTolerance = Mathf.Clamp(parallelPlaneAngleTolerance, 0f, 45f);
        parallelPlaneDistanceTolerance = Mathf.Max(0f, parallelPlaneDistanceTolerance);
        meshFloorNormalToleranceDegrees = Mathf.Clamp(meshFloorNormalToleranceDegrees, 1f, 45f);
        meshWallNormalToleranceDegrees = Mathf.Clamp(meshWallNormalToleranceDegrees, 1f, 45f);
        meshClusterNormalToleranceDegrees = Mathf.Clamp(meshClusterNormalToleranceDegrees, 1f, 45f);
        meshPlaneDistanceTolerance = Mathf.Max(0.01f, meshPlaneDistanceTolerance);
        meshMinimumTriangleArea = Mathf.Max(0.000001f, meshMinimumTriangleArea);
        meshMinimumFloorArea = Mathf.Max(0f, meshMinimumFloorArea);
        meshMinimumWallArea = Mathf.Max(0f, meshMinimumWallArea);
        meshMinimumWallHeight = Mathf.Max(0f, meshMinimumWallHeight);
        meshMinimumWallWidth = Mathf.Max(0f, meshMinimumWallWidth);
        meshCeilingMinimumArea = Mathf.Max(0f, meshCeilingMinimumArea);
        meshMinimumRoomHeightForCeiling = Mathf.Max(0.5f, meshMinimumRoomHeightForCeiling);
        meshMaximumRoomHeightForCeiling = Mathf.Max(meshMinimumRoomHeightForCeiling, meshMaximumRoomHeightForCeiling);
        meshWallFloorGapTolerance = Mathf.Max(0f, meshWallFloorGapTolerance);
        meshWallCeilingGapTolerance = Mathf.Max(0f, meshWallCeilingGapTolerance);
        meshSettleDelaySeconds = Mathf.Max(0f, meshSettleDelaySeconds);
    }
}
