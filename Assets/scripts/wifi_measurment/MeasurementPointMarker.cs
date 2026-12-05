using TMPro;
using UnityEngine;

public enum MeasurementPointState
{
    NotMeasured,
    Measuring,
    Measured,
    Invalid
}

public class MeasurementPointMarker : MonoBehaviour
{
    [Header("Materials")]
    [SerializeField] private Material notMeasuredMaterial;
    [SerializeField] private Material measuringMaterial;
    [SerializeField] private Material measuredMaterial;
    [SerializeField] private Material invalidMaterial;

    [Header("Text")]
    [SerializeField] private TMP_Text valueText;
    [SerializeField] private bool showNotMeasuredText = false;

    [Header("State")]
    [SerializeField] private MeasurementPointState currentState =
    MeasurementPointState.NotMeasured;

    private Renderer[] cachedRenderers;

    private int rssi;
    private int validSampleCount;

    public MeasurementPointState CurrentState => currentState;
    public int Rssi => rssi;
    public int ValidSampleCount => validSampleCount;

    private void Awake()
    {
        CacheRenderers();
        ApplyMaterial();
        UpdateText();
    }

    private void CacheRenderers()
    {
        Renderer[] allRenderers =
        GetComponentsInChildren<Renderer>(true);

        if (valueText == null)
            valueText = GetComponentInChildren<TMP_Text>(true);

        if (valueText == null)
        {
            cachedRenderers = allRenderers;
            return;
        }

        Renderer textRenderer = valueText.GetComponent<Renderer>();

        cachedRenderers = System.Array.FindAll(
            allRenderers,
            renderer => renderer != textRenderer
        );
    }

    public void SetState(MeasurementPointState newState)
    {
        currentState = newState;

        ApplyMaterial();
        UpdateText();
    }

    public void SetMeasurementResult(
        int averageRssi,
        int sampleCount)
    {
        rssi = averageRssi;
        validSampleCount = sampleCount;

        currentState = MeasurementPointState.Measured;

        ApplyMaterial();
        UpdateText();
    }

    public void SetInvalid()
    {
        rssi = 0;
        validSampleCount = 0;

        currentState = MeasurementPointState.Invalid;

        ApplyMaterial();
        UpdateText();
    }

    private void ApplyMaterial()
    {
        if (cachedRenderers == null)
            CacheRenderers();

        Material targetMaterial = currentState switch
        {
            MeasurementPointState.NotMeasured => notMeasuredMaterial,
            MeasurementPointState.Measuring => measuringMaterial,
            MeasurementPointState.Measured => measuredMaterial,
            MeasurementPointState.Invalid => invalidMaterial,
            _ => notMeasuredMaterial
        };

        if (targetMaterial == null || cachedRenderers == null)
            return;

        foreach (Renderer cachedRenderer in cachedRenderers)
        {
            if (cachedRenderer != null)
                cachedRenderer.sharedMaterial = targetMaterial;
        }
    }

    private void UpdateText()
    {
        if (valueText == null)
            return;

        switch (currentState)
        {
            case MeasurementPointState.NotMeasured:
                valueText.text = showNotMeasuredText ? "?" : string.Empty;
                break;

            case MeasurementPointState.Measuring:
                valueText.text = "Измерение...";
                break;

            case MeasurementPointState.Measured:
                valueText.text = $"{rssi} dBm";
                break;

            case MeasurementPointState.Invalid:
                valueText.text = "Ошибка";
                break;
        }
    }
}
