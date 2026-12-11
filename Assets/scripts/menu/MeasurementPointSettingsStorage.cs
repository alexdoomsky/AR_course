using System;
using System.IO;
using UnityEngine;

[Serializable]
public class MeasurementPointSettingsData
{
    public float gridSpacing;
    public int layersCount;
    public float[] measurementHeights;
    public bool skipFurniture;

    // Room scan settings.
    public int wallCount;
    public bool rectangularRoom;
}

public static class MeasurementPointSettingsStorage
{
    private const string FileName = "measurement_settings.json";

    public const float MinGridSpacing = 0.2f;
    public const float MaxGridSpacing = 2.0f;

    public const float MinLayerHeight = 0.1f;
    public const float MaxLayerHeight = 2.0f;

    public const int MinLayersCount = 1;
    public const int MaxLayersCount = 5;

    public const int MinWallCount = 3;
    public const int MaxWallCount = 8;

    private static string FilePath =>
        Path.Combine(Application.persistentDataPath, FileName);

    public static MeasurementPointSettingsData CreateDefaults(
        MeasurementPointConfig pointConfig,
        RoomScanConfig roomConfig)
    {
        float[] sourceHeights = pointConfig != null
            ? pointConfig.MeasurementHeights
            : null;

        if (sourceHeights == null || sourceHeights.Length == 0)
            sourceHeights = new[] { 1.0f };

        int count = Mathf.Clamp(
            sourceHeights.Length,
            MinLayersCount,
            MaxLayersCount
        );

        float[] heights = new float[count];

        for (int i = 0; i < count; i++)
        {
            heights[i] = Mathf.Clamp(
                sourceHeights[i],
                MinLayerHeight,
                MaxLayerHeight
            );
        }

        bool rectangular = roomConfig != null &&
            roomConfig.roomShape == RoomShape.Rectangular;

        int wallCount = roomConfig != null
            ? Mathf.Clamp(roomConfig.defaultAutomaticWallCount, MinWallCount, MaxWallCount)
            : 4;

        if (rectangular)
            wallCount = 4;

        return new MeasurementPointSettingsData
        {
            gridSpacing = pointConfig != null
                ? Mathf.Clamp(pointConfig.GridSpacing, MinGridSpacing, MaxGridSpacing)
                : 0.5f,

            layersCount = count,
            measurementHeights = heights,

            skipFurniture = roomConfig == null ||
                !roomConfig.enableFurnitureScanning,

            wallCount = wallCount,
            rectangularRoom = rectangular
        };
    }

    public static MeasurementPointSettingsData Load(
        MeasurementPointConfig pointConfig,
        RoomScanConfig roomConfig)
    {
        MeasurementPointSettingsData defaults =
            CreateDefaults(pointConfig, roomConfig);

        if (!File.Exists(FilePath))
            return defaults;

        try
        {
            string json = File.ReadAllText(FilePath);

            MeasurementPointSettingsData data =
                JsonUtility.FromJson<MeasurementPointSettingsData>(json);

            if (data == null)
                return defaults;

            // Older JSON files did not contain room settings. wallCount == 0
            // is used as a migration marker because zero is never a valid value.
            bool hasRoomSettings = data.wallCount >= MinWallCount &&
                data.wallCount <= MaxWallCount;

            Sanitize(data, defaults, hasRoomSettings);
            return data;
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"Failed to load measurement settings: {exception.Message}"
            );

            return defaults;
        }
    }

    public static void Save(MeasurementPointSettingsData data)
    {
        if (data == null)
            return;

        try
        {
            string json = JsonUtility.ToJson(data, true);
            File.WriteAllText(FilePath, json);
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"Failed to save measurement settings: {exception.Message}"
            );
        }
    }

    public static void Reset(
        MeasurementPointConfig pointConfig,
        RoomScanConfig roomConfig)
    {
        Save(CreateDefaults(pointConfig, roomConfig));
    }

    public static void ApplyToRoomScanConfig(
        MeasurementPointSettingsData data,
        RoomScanConfig roomConfig)
    {
        if (data == null || roomConfig == null)
            return;

        roomConfig.enableFurnitureScanning = !data.skipFurniture;

        roomConfig.defaultAutomaticWallCount = data.rectangularRoom
            ? 4
            : Mathf.Clamp(data.wallCount, MinWallCount, MaxWallCount);

        roomConfig.roomShape = data.rectangularRoom
            ? RoomShape.Rectangular
            : RoomShape.Freeform;
    }

    public static float[] GetValidatedHeights(
        MeasurementPointSettingsData data)
    {
        if (data == null || data.measurementHeights == null)
            return new[] { 1.0f };

        int count = Mathf.Clamp(
            data.layersCount,
            MinLayersCount,
            MaxLayersCount
        );

        float[] result = new float[count];

        for (int i = 0; i < count; i++)
        {
            float height = i < data.measurementHeights.Length
                ? data.measurementHeights[i]
                : 1.0f;

            result[i] = Mathf.Clamp(
                height,
                MinLayerHeight,
                MaxLayerHeight
            );
        }

        return result;
    }

    private static void Sanitize(
        MeasurementPointSettingsData data,
        MeasurementPointSettingsData defaults,
        bool hasRoomSettings)
    {
        data.gridSpacing = Mathf.Clamp(
            data.gridSpacing,
            MinGridSpacing,
            MaxGridSpacing
        );

        data.layersCount = Mathf.Clamp(
            data.layersCount,
            MinLayersCount,
            MaxLayersCount
        );

        if (data.measurementHeights == null)
            data.measurementHeights = Array.Empty<float>();

        float[] validatedHeights = new float[data.layersCount];

        for (int i = 0; i < data.layersCount; i++)
        {
            float height = i < data.measurementHeights.Length
                ? data.measurementHeights[i]
                : i < defaults.measurementHeights.Length
                    ? defaults.measurementHeights[i]
                    : 1.0f;

            validatedHeights[i] = Mathf.Clamp(
                height,
                MinLayerHeight,
                MaxLayerHeight
            );
        }

        data.measurementHeights = validatedHeights;

        if (!hasRoomSettings)
        {
            data.wallCount = defaults.wallCount;
            data.rectangularRoom = defaults.rectangularRoom;
        }
        else
        {
            data.wallCount = Mathf.Clamp(
                data.wallCount,
                MinWallCount,
                MaxWallCount
            );

            if (data.rectangularRoom)
                data.wallCount = 4;
        }
    }
}
