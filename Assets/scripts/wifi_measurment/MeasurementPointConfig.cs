
using UnityEngine;

[CreateAssetMenu(
    fileName = "MeasurementPointConfig",
    menuName = "WiFi Mapping/Measurement Point Config"
)]
public class MeasurementPointConfig : ScriptableObject
{
    [Header("Grid")]
    [Min(0.2f)]
    [SerializeField] private float gridSpacing = 0.5f;

    [Min(0f)]
    [SerializeField] private float wallMargin = 0.2f;

    [Header("Measurement Heights")]
    [SerializeField] private float[] measurementHeights =
    {
        1.0f
    };

    [Header("Safety")]
    [Min(1)]
    [SerializeField] private int maxGeneratedPoints = 5000;

    public float GridSpacing => gridSpacing;
    public float WallMargin => wallMargin;
    public float[] MeasurementHeights => measurementHeights;
    public int MaxGeneratedPoints => maxGeneratedPoints;

    private void OnValidate()
    {
        gridSpacing = Mathf.Clamp(gridSpacing, 0.2f, 2.0f);
        wallMargin = Mathf.Max(0f, wallMargin);
        maxGeneratedPoints = Mathf.Max(1, maxGeneratedPoints);

        if (measurementHeights == null || measurementHeights.Length == 0)
            measurementHeights = new[] { 1.0f };

        for (int i = 0; i < measurementHeights.Length; i++)
        {
            measurementHeights[i] =
            Mathf.Clamp(measurementHeights[i], 0.1f, 2.0f);
        }
    }
}
