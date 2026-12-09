
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using System.Collections;

public class XRDiagnostics : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private ARSession arSession;
    [SerializeField] private ARMeshManager meshManager;
    [SerializeField] private ARPlaneManager planeManager;
    [SerializeField] private float logInterval = 1f;

    private XRMeshSubsystem meshSubsystem;

    private void Awake()
    {
        if (arSession == null)
            arSession = FindFirstObjectByType<ARSession>();

        if (meshManager == null)
            meshManager = FindFirstObjectByType<ARMeshManager>();

        if (planeManager == null)
            planeManager = FindFirstObjectByType<ARPlaneManager>();
    }

    private void Start()
    {
        StartCoroutine(LogRoutine());
    }

    private IEnumerator LogRoutine()
    {
        Debug.Log("[XR_DIAG] Diagnostics started.");

        while (true)
        {
            LogXRState();
            yield return new WaitForSeconds(logInterval);
        }
    }

    private void LogXRState()
    {
        XRManagerSettings manager = XRGeneralSettings.Instance != null
        ? XRGeneralSettings.Instance.Manager
        : null;

        bool loaderInitialized = manager != null && manager.activeLoader != null;
        string loaderName = loaderInitialized
        ? manager.activeLoader.name
        : "NULL";

        string sessionState = arSession != null
        ? ARSession.state.ToString()
        : "NO ARSession";

        string sessionObject = arSession != null
        ? $"Active={arSession.isActiveAndEnabled}"
        : "N/A";

        string meshManagerState = meshManager != null
        ? $"Active={meshManager.isActiveAndEnabled}, " +
        $"GO={meshManager.gameObject.activeInHierarchy}, " +
        $"Meshes={meshManager.meshes.Count}"
        : "NULL";

        string meshSubsystemState = "NULL";

        if (meshManager != null)
        {
            meshSubsystem = meshManager.subsystem;

            if (meshSubsystem != null)
            {
                meshSubsystemState =
                $"Running={meshSubsystem.running}, " +
                $"Subsystem={meshSubsystem.GetType().Name}";
            }
        }

        string planeManagerState = planeManager != null
        ? $"Active={planeManager.isActiveAndEnabled}, " +
        $"Planes={planeManager.trackables.count}"
        : "NULL";

        Debug.Log(
            "[XR_DIAG] " +
            $"Time={Time.time:F1}s | " +
            $"Loader={loaderName} | " +
            $"LoaderInitialized={loaderInitialized} | " +
            $"ARSession={sessionState} | " +
            $"{sessionObject} | " +
            $"ARMeshManager=[{meshManagerState}] | " +
            $"MeshSubsystem=[{meshSubsystemState}] | " +
            $"ARPlaneManager=[{planeManagerState}]"
        );
    }
}
