using UnityEngine;

/// <summary>
/// Loads the settings saved by the main-menu settings panel before
/// RoomScanController initializes its room setup controls.
/// </summary>
[DefaultExecutionOrder(-1000)]
public class RoomScanSettingsBootstrap : MonoBehaviour
{
    [SerializeField] private MeasurementPointConfig pointConfig;
    [SerializeField] private RoomScanConfig roomConfig;

    private void Awake()
    {
        if (roomConfig == null)
        {
            Debug.LogError(
                "RoomScanSettingsBootstrap: RoomScanConfig is not assigned.",
                this
            );
            return;
        }

        MeasurementPointSettingsData settings =
            MeasurementPointSettingsStorage.Load(pointConfig, roomConfig);

        MeasurementPointSettingsStorage.ApplyToRoomScanConfig(
            settings,
            roomConfig
        );

        Debug.Log(
            $"[ROOM_SETTINGS] Loaded: shape={roomConfig.roomShape}, " +
            $"walls={roomConfig.defaultAutomaticWallCount}, " +
            $"furnitureScanning={roomConfig.enableFurnitureScanning}.",
            this
        );
    }
}
