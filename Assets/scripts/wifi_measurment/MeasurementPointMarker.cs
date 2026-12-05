
using UnityEngine;

public enum MeasurementPointState
{
    NotMeasured,
    Measured,
    Invalid
}

public class MeasurementPointMarker : MonoBehaviour
{
    [Header("Materials")]
    [SerializeField] private Material notMeasuredMaterial;
    [SerializeField] private Material measuredMaterial;
    [SerializeField] private Material invalidMaterial;

    [Header("State")]
    [SerializeField] private MeasurementPointState currentState =
    MeasurementPointState.NotMeasured;

    private Renderer[] cachedRenderers;

    public MeasurementPointState CurrentState => currentState;

    private void Awake()
    {
        CacheRenderers();
        ApplyMaterial();
    }

    private void CacheRenderers()
    {
        cachedRenderers = GetComponentsInChildren<Renderer>(true);
    }

    public void SetState(MeasurementPointState newState)
    {
        currentState = newState;
        ApplyMaterial();
    }

    private void ApplyMaterial()
    {
        if (cachedRenderers == null || cachedRenderers.Length == 0)
            CacheRenderers();

        Material targetMaterial = currentState switch
        {
            MeasurementPointState.NotMeasured => notMeasuredMaterial,
            MeasurementPointState.Measured => measuredMaterial,
            MeasurementPointState.Invalid => invalidMaterial,
            _ => notMeasuredMaterial
        };

        if (targetMaterial == null)
            return;

        foreach (Renderer cachedRenderer in cachedRenderers)
        {
            if (cachedRenderer != null)
                cachedRenderer.sharedMaterial = targetMaterial;
        }
    }
}
