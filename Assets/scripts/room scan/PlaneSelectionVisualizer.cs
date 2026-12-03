
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

public class PlaneSelectionVisualizer : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RoomScanController scanController;
    [SerializeField] private ARAnchorManager anchorManager;

    [Header("Plane Prefabs")]
    [SerializeField] private GameObject floorPlanePrefab;
    [SerializeField] private GameObject wallPlanePrefab;

    [Header("Materials")]
    [SerializeField] private Material highlightMaterial;

    private class PlaneVisual
    {
        public PlaneSnapshot snapshot;

        public GameObject instance;
        public MeshRenderer meshRenderer;

        public Material[] originalMaterials;

        public ARAnchor anchor;

        public bool isConfirmed;
        public bool anchorCreationStarted;
    }

    private readonly Dictionary<string, PlaneVisual> visuals = new();

    private PlaneVisual highlightedVisual;

    // ==================================================
    // INITIALIZATION
    // ==================================================

    private void Awake()
    {
        if (scanController == null)
        {
            Debug.LogError(
                "RoomScanController is not assigned!",
                this
            );

            enabled = false;
            return;
        }

        if (anchorManager == null)
            anchorManager = FindAnyObjectByType<ARAnchorManager>();

        if (anchorManager == null)
        {
            Debug.LogError(
                "ARAnchorManager was not found in the scene!",
                this
            );

            enabled = false;
            return;
        }

        if (floorPlanePrefab == null || wallPlanePrefab == null)
        {
            Debug.LogError(
                "Floor or wall plane prefab is not assigned!",
                this
            );

            enabled = false;
            return;
        }

        if (highlightMaterial == null)
        {
            Debug.LogError(
                "Highlight material is not assigned!",
                this
            );

            enabled = false;
        }
    }

    private void OnEnable()
    {
        if (scanController == null)
            return;

        scanController.PlaneCandidatesReady += OnPlaneCandidatesReady;
        scanController.PlanePreviewChanged += OnPlanePreviewChanged;
        scanController.SelectedPlaneChanged += OnSelectedPlaneChanged;
        scanController.StageChanged += OnStageChanged;
    }

    private void OnDisable()
    {
        if (scanController != null)
        {
            scanController.PlaneCandidatesReady -= OnPlaneCandidatesReady;
            scanController.PlanePreviewChanged -= OnPlanePreviewChanged;
            scanController.SelectedPlaneChanged -= OnSelectedPlaneChanged;
            scanController.StageChanged -= OnStageChanged;
        }

        RestoreHighlight();
    }

    private void OnDestroy()
    {
        ClearAllVisuals();
    }

    // ==================================================
    // CANDIDATES
    // ==================================================

    private void OnPlaneCandidatesReady(
        IReadOnlyList<PlaneSnapshot> candidates,
        RoomScanStage stage)
    {
        ClearUnconfirmedVisuals();

        GameObject prefab = GetPrefab(stage);

        if (prefab == null)
            return;

        foreach (PlaneSnapshot snapshot in candidates)
        {
            if (snapshot == null || !snapshot.IsValid())
                continue;

            if (visuals.ContainsKey(snapshot.id))
                continue;

            CreateVisual(snapshot, prefab, false);
        }

        RestoreHighlight();
    }

    private GameObject GetPrefab(RoomScanStage stage)
    {
        return stage switch
        {
            RoomScanStage.FloorScanning => floorPlanePrefab,
            RoomScanStage.WallScanning => wallPlanePrefab,
            _ => null
        };
    }

    private void CreateVisual(
        PlaneSnapshot snapshot,
        GameObject prefab,
        bool isConfirmed)
    {
        if (snapshot == null || prefab == null)
            return;

        if (visuals.ContainsKey(snapshot.id))
            return;

        GameObject instance = Instantiate(
            prefab,
            snapshot.position,
            snapshot.rotation,
            transform
        );

        instance.name = $"Plane_{snapshot.id}";

        MeshRenderer meshRenderer =
        instance.GetComponent<MeshRenderer>();

        if (meshRenderer == null)
        {
            Debug.LogError(
                $"Plane prefab '{prefab.name}' has no MeshRenderer on its root object.",
                prefab
            );

            Destroy(instance);
            return;
        }

        PlaneVisual visual = new()
        {
            snapshot = snapshot,
            instance = instance,
            meshRenderer = meshRenderer,

            // Сохраняем все исходные material slots.
            originalMaterials = meshRenderer.sharedMaterials,

            isConfirmed = isConfirmed
        };

        visuals.Add(snapshot.id, visual);

        if (isConfirmed)
            EnsureAnchor(snapshot.id, visual);
    }

    // ==================================================
    // HIGHLIGHT
    // ==================================================

    private void OnPlanePreviewChanged(PlaneSnapshot snapshot)
    {
        SetHighlight(snapshot);
    }

    private void OnSelectedPlaneChanged(PlaneSnapshot snapshot)
    {
        SetHighlight(snapshot);
    }

    private void SetHighlight(PlaneSnapshot snapshot)
    {
        RestoreHighlight();

        if (snapshot == null || !snapshot.IsValid())
            return;

        if (!visuals.TryGetValue(snapshot.id, out PlaneVisual visual))
            return;

        if (visual.meshRenderer == null)
            return;

        Material[] highlightMaterials =
        new Material[visual.originalMaterials.Length];

        for (int i = 0; i < highlightMaterials.Length; i++)
            highlightMaterials[i] = highlightMaterial;

        visual.meshRenderer.sharedMaterials = highlightMaterials;

        highlightedVisual = visual;
    }

    private void RestoreHighlight()
    {
        if (highlightedVisual == null)
            return;

        if (highlightedVisual.meshRenderer != null)
        {
            highlightedVisual.meshRenderer.sharedMaterials =
            highlightedVisual.originalMaterials;
        }

        highlightedVisual = null;
    }

    // ==================================================
    // CONFIRMED PLANES
    // ==================================================

    private void OnStageChanged(RoomScanStage stage)
    {
        SyncConfirmedVisuals();

        SetHighlight(scanController.SelectedPlane);
    }

    private void SyncConfirmedVisuals()
    {
        HashSet<string> confirmedIds = new();

        RoomScanData data = scanController.ScanData;

        if (data.HasFloor)
            confirmedIds.Add(data.floor.id);

        if (data.walls != null)
        {
            foreach (PlaneSnapshot wall in data.walls)
            {
                if (wall != null && wall.IsValid())
                    confirmedIds.Add(wall.id);
            }
        }

        // Удаляем поверхности, которые больше не подтверждены.
        List<string> idsToRemove = new();

        foreach (KeyValuePair<string, PlaneVisual> pair in visuals)
        {
            if (pair.Value.isConfirmed &&
                !confirmedIds.Contains(pair.Key))
            {
                idsToRemove.Add(pair.Key);
            }
        }

        foreach (string id in idsToRemove)
            RemoveVisual(id);

        // Пол.
        if (data.HasFloor)
        {
            EnsureConfirmedVisual(
                data.floor,
                floorPlanePrefab
            );
        }

        // Стены.
        if (data.walls != null)
        {
            foreach (PlaneSnapshot wall in data.walls)
            {
                if (wall == null || !wall.IsValid())
                    continue;

                EnsureConfirmedVisual(
                    wall,
                    wallPlanePrefab
                );
            }
        }

        // Удаляем временные кандидаты.
        ClearUnconfirmedVisuals();
    }

    private void EnsureConfirmedVisual(
        PlaneSnapshot snapshot,
        GameObject prefab)
    {
        if (visuals.TryGetValue(snapshot.id, out PlaneVisual existing))
        {
            existing.snapshot = snapshot;
            existing.isConfirmed = true;

            EnsureAnchor(snapshot.id, existing);

            return;
        }

        CreateVisual(snapshot, prefab, true);
    }

    // ==================================================
    // ANCHORS
    // ==================================================

    private void EnsureAnchor(
        string id,
        PlaneVisual visual)
    {
        if (visual == null)
            return;

        if (visual.anchor != null)
            return;

        if (visual.anchorCreationStarted)
            return;

        if (anchorManager == null || !anchorManager.isActiveAndEnabled)
        {
            Debug.LogError(
                "ARAnchorManager is missing or disabled. Cannot create anchor.",
                this
            );

            return;
        }

        visual.anchorCreationStarted = true;

        Pose pose = new Pose(
            visual.snapshot.position,
            visual.snapshot.rotation
        );

        CreateAnchorAsync(id, visual, pose);
    }

    private async void CreateAnchorAsync(
        string id,
        PlaneVisual visual,
        Pose pose)
    {
        try
        {
            var result = await anchorManager.TryAddAnchorAsync(pose);

            if (!result.status.IsSuccess() || result.value == null)
            {
                visual.anchorCreationStarted = false;

                Debug.LogWarning(
                    $"Failed to create AR Anchor for plane '{id}'. " +
                    "The visual will remain without an anchor.",
                    this
                );

                return;
            }

            ARAnchor anchor = result.value;

            // Пока выполнялся async-запрос, объект могли удалить
            // или заменить. В таком случае новый Anchor не нужен.
            if (!visuals.TryGetValue(id, out PlaneVisual current) ||
                current != visual ||
                visual.instance == null)
            {
                Destroy(anchor.gameObject);
                return;
            }

            visual.anchor = anchor;

            anchor.gameObject.name = $"Anchor_{id}";

            // Сохраняем мировую трансформацию при переподчинении.
            visual.instance.transform.SetParent(
                anchor.transform,
                true
            );

            Debug.Log(
                $"AR Anchor created for plane '{id}'.",
                anchor
            );
        }
        catch (Exception exception)
        {
            visual.anchorCreationStarted = false;

            Debug.LogException(exception, this);
        }
    }

    private void RemoveAnchor(PlaneVisual visual)
    {
        if (visual == null || visual.anchor == null)
            return;

        // Сначала отсоединяем визуальный объект,
        // иначе Destroy Anchor уничтожит и его дочерние объекты.
        if (visual.instance != null)
        {
            visual.instance.transform.SetParent(
                transform,
                true
            );
        }

        Destroy(visual.anchor.gameObject);

        visual.anchor = null;
    }

    // ==================================================
    // CLEANUP
    // ==================================================

    private void ClearUnconfirmedVisuals()
    {
        List<string> idsToRemove = new();

        foreach (KeyValuePair<string, PlaneVisual> pair in visuals)
        {
            if (!pair.Value.isConfirmed)
                idsToRemove.Add(pair.Key);
        }

        foreach (string id in idsToRemove)
            RemoveVisual(id);
    }

    private void RemoveVisual(string id)
    {
        if (!visuals.TryGetValue(id, out PlaneVisual visual))
            return;

        if (highlightedVisual == visual)
            RestoreHighlight();

        RemoveAnchor(visual);

        if (visual.instance != null)
            Destroy(visual.instance);

        visuals.Remove(id);
    }

    private void ClearAllVisuals()
    {
        RestoreHighlight();

        foreach (PlaneVisual visual in visuals.Values)
        {
            RemoveAnchor(visual);

            if (visual.instance != null)
                Destroy(visual.instance);
        }

        visuals.Clear();
    }
}
