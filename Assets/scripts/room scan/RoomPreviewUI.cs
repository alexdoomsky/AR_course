
using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class RoomPreviewUI : MonoBehaviour
{
    [Header("Mini Preview")]
    [SerializeField] private GameObject miniPreviewPanel;
    [SerializeField] private Button miniPreviewButton;
    [SerializeField] private RoomPreviewRenderer miniRenderer;

    [Header("Fullscreen Preview")]
    [SerializeField] private GameObject fullscreenPreviewPanel;
    [SerializeField] private RoomPreviewRenderer fullscreenRenderer;
    [SerializeField] private Button backButton;
    [SerializeField] private Button confirmButton;

    [Header("Geometry Info")]
    [SerializeField] private TMP_Text perimeterText;

    private bool isPreviewAvailable;
    private bool isFullscreen;

    public bool IsPreviewAvailable => isPreviewAvailable;
    public bool IsFullscreen => isFullscreen;

    public event Action FullscreenOpened;
    public event Action FullscreenClosed;
    public event Action Confirmed;

    private void Awake()
    {
        if (miniPreviewButton != null)
            miniPreviewButton.onClick.AddListener(OpenFullscreen);

        if (backButton != null)
            backButton.onClick.AddListener(CloseFullscreen);

        if (confirmButton != null)
            confirmButton.onClick.AddListener(OnConfirmClicked);

        SetPreviewAvailable(false);
        SetConfirmationVisible(false);

        UpdatePerimeterText(0f);
    }

    private void OnDestroy()
    {
        if (miniPreviewButton != null)
            miniPreviewButton.onClick.RemoveListener(OpenFullscreen);

        if (backButton != null)
            backButton.onClick.RemoveListener(CloseFullscreen);

        if (confirmButton != null)
            confirmButton.onClick.RemoveListener(OnConfirmClicked);
    }

    public void SetPolygon(RoomPolygon polygon)
    {
        if (polygon == null || !polygon.IsValid)
        {
            ClearPolygon();
            return;
        }

        if (miniRenderer != null)
            miniRenderer.SetPolygon(polygon);

        if (fullscreenRenderer != null)
            fullscreenRenderer.SetPolygon(polygon);

        UpdatePerimeterText(polygon.Perimeter);

        SetPreviewAvailable(true);
    }

    // ==================================================
    // OVERLAY (маркеры и тепловая карта на плане)
    // ==================================================

    public void SetMarkers(IReadOnlyList<PreviewMarkerDot> dots)
    {
        if (miniRenderer != null)
            miniRenderer.SetMarkers(dots);

        if (fullscreenRenderer != null)
            fullscreenRenderer.SetMarkers(dots);
    }

    public void ClearMarkers()
    {
        if (miniRenderer != null)
            miniRenderer.ClearMarkers();

        if (fullscreenRenderer != null)
            fullscreenRenderer.ClearMarkers();
    }

    public void SetHeatmapGrid(PreviewHeatmapGrid grid)
    {
        if (miniRenderer != null)
            miniRenderer.SetHeatmapGrid(grid);

        if (fullscreenRenderer != null)
            fullscreenRenderer.SetHeatmapGrid(grid);
    }

    public void ClearHeatmap()
    {
        if (miniRenderer != null)
            miniRenderer.ClearHeatmap();

        if (fullscreenRenderer != null)
            fullscreenRenderer.ClearHeatmap();
    }

    public void ClearPolygon()
    {
        if (miniRenderer != null)
            miniRenderer.ClearPolygon();

        if (fullscreenRenderer != null)
            fullscreenRenderer.ClearPolygon();

        UpdatePerimeterText(0f);

        SetPreviewAvailable(false);
    }

    public void SetPreviewAvailable(bool available)
    {
        isPreviewAvailable = available;

        if (!available)
        {
            isFullscreen = false;
            SetConfirmationVisible(false);
        }

        UpdateVisibility();
    }

    public void SetConfirmationVisible(bool visible)
    {
        if (confirmButton != null)
            confirmButton.gameObject.SetActive(visible);
    }

    public void OpenFullscreen()
    {
        if (!isPreviewAvailable || isFullscreen)
            return;

        isFullscreen = true;

        UpdateVisibility();

        FullscreenOpened?.Invoke();
    }

    public void CloseFullscreen()
    {
        if (!isFullscreen)
            return;

        isFullscreen = false;

        UpdateVisibility();

        FullscreenClosed?.Invoke();
    }

    private void OnConfirmClicked()
    {
        if (!isFullscreen)
            return;

        Confirmed?.Invoke();
    }

    private void UpdatePerimeterText(float perimeter)
    {
        if (perimeterText == null)
            return;

        perimeterText.text = perimeter > 0f
        ? $" Perimeter: {perimeter.ToString("0.##", CultureInfo.InvariantCulture)} m"
        : string.Empty;
    }

    private void UpdateVisibility()
    {
        if (miniPreviewPanel != null)
        {
            miniPreviewPanel.SetActive(
                isPreviewAvailable && !isFullscreen
            );
        }

        if (fullscreenPreviewPanel != null)
        {
            fullscreenPreviewPanel.SetActive(
                isPreviewAvailable && isFullscreen
            );
        }
    }
}
