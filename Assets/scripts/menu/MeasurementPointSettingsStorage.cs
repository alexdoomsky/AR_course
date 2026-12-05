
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

        return new MeasurementPointSettingsData
        {
            gridSpacing = pointConfig != null
            ? Mathf.Clamp(
                pointConfig.GridSpacing,
                MinGridSpacing,
                MaxGridSpacing
            )
            : 0.5f,

            layersCount = count,
            measurementHeights = heights,

            skipFurniture = roomConfig == null ||
            !roomConfig.enableFurnitureScanning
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

            Sanitize(data, defaults);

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
        MeasurementPointSettingsData defaults =
        CreateDefaults(pointConfig, roomConfig);

        Save(defaults);
    }

    public static void ApplyToRoomScanConfig(
        MeasurementPointSettingsData data,
        RoomScanConfig roomConfig)
    {
        if (data == null || roomConfig == null)
            return;

        roomConfig.enableFurnitureScanning = !data.skipFurniture;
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
        MeasurementPointSettingsData defaults)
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
            data.measurementHeights = new float[0];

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
    }
}
