
using UnityEngine;

[CreateAssetMenu(
    fileName = "RoomScanConfig",
    menuName = "Room Scan/Scan Config"
)]
public class RoomScanConfig : ScriptableObject
{
    [Header("Instructions")]
    [TextArea(2, 4)]
    public string floorInstruction;

    [TextArea(2, 4)]
    public string wallInstruction;

    [TextArea(2, 4)]
    public string furnitureInstruction;

    [Header("Progress")]
    public string floorProgressFormat = "Пол: {0}";

    public string wallProgressFormat = "Подтверждено стен: {0} / {1}";

    public string furnitureProgressFormat = "Сканирование мебели";

    [Header("Button Labels")]
    public string finishPlaneScanButtonLabel = "Завершить сканирование";

    public string confirmFloorButton = "Подтвердить пол";

    public string confirmWallButton = "Подтвердить стену";

    public string finishWallsButton = "Продолжить";

    public string finishFurnitureButton = "Завершить сканирование мебели";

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
}
