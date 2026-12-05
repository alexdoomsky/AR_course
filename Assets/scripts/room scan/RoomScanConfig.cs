
using UnityEngine;

[CreateAssetMenu(
    fileName = "RoomScanConfig",
    menuName = "Room Scan/Scan Config"
)]
public class RoomScanConfig : ScriptableObject
{
    [Header("Workflow")]
    public bool enableFurnitureScanning = false;
    public bool enableMeasurementPointPreview = true;
    public bool enableSignalMeasuring = true;
    public bool enableHeatmapPreview = true;

    [Header("Instructions")]
    [TextArea(2, 4)]
    public string floorInstruction;

    [TextArea(2, 4)]
    public string wallInstruction;

    [TextArea(2, 4)]
    public string furnitureInstruction;

    [TextArea(2, 4)]
    public string measurementPointInstruction =
    "Проверьте расположение точек измерения.";

    [TextArea(2, 4)]
    public string signalMeasuringInstruction =
    "Пройдите по точкам и соберите значения Wi-Fi.";

    [TextArea(2, 4)]
    public string heatmapInstruction =
    "Тепловая карта готова.";

    [TextArea(2, 4)]
    public string completedInstruction =
    "Работа завершена.";

    [Header("Progress")]
    public string floorProgressFormat = "Пол: {0}";

    public string wallProgressFormat =
    "Подтверждено стен: {0} / {1}";

    public string furnitureProgressFormat =
    "Сканирование мебели";

    public string measurementPointProgressFormat =
    "Точек измерения: {0}";

    public string signalMeasuringProgressFormat =
    "Измерение уровня Wi-Fi";

    [Header("Button Labels")]
    public string finishPlaneScanButtonLabel =
    "Завершить сканирование";

    public string confirmFloorButton =
    "Подтвердить пол";

    public string confirmWallButton =
    "Подтвердить стену";

    public string finishWallsButton =
    "Продолжить";

    public string finishFurnitureButton =
    "Завершить сканирование мебели";

    public string startSignalMeasurementButton =
    "Начать измерения";

    public string finishSignalMeasurementButton =
    "Завершить измерения";

    public string finishHeatmapPreviewButton =
    "Завершить просмотр";

    [Header("Scan Settings")]
    [Min(1)]
    public int minimumWalls = 4;

    [Header("Plane Filtering")]
    [Tooltip(
        "Максимальное угловое отклонение между нормалями плоскостей " +
        "для определения близких параллельных кандидатов. В градусах."
    )]
    [Range(0f, 45f)]
    public float parallelPlaneAngleTolerance = 5f;

    [Tooltip(
        "Максимальное расстояние между близкими параллельными " +
        "плоскостями для определения дубликатов. В метрах."
    )]
    [Min(0f)]
    public float parallelPlaneDistanceTolerance = 0.15f;

    private void OnValidate()
    {
        minimumWalls = Mathf.Max(1, minimumWalls);

        parallelPlaneAngleTolerance =
        Mathf.Clamp(parallelPlaneAngleTolerance, 0f, 45f);

        parallelPlaneDistanceTolerance =
        Mathf.Max(0f, parallelPlaneDistanceTolerance);
    }
}
