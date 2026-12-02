
using UnityEngine;
using UnityEngine.SceneManagement;

public class MenuController : MonoBehaviour
{
    [Header("Menu Panels")]
    [SerializeField] private GameObject mainMenuPanel;
    [SerializeField] private GameObject startPanel;
    [SerializeField] private GameObject settingsPanel;
    [SerializeField] private GameObject infoPanel;

    [Header("Scene Settings")]
    [SerializeField] private string arSceneName = "ARScene";

    private void Start()
    {
        ShowMainMenu();
    }

    public void ShowMainMenu()
    {
        mainMenuPanel.SetActive(true);
        startPanel.SetActive(false);
        settingsPanel.SetActive(false);
        infoPanel.SetActive(false);
    }

    public void ShowStartPanel()
    {
        mainMenuPanel.SetActive(false);
        startPanel.SetActive(true);
        settingsPanel.SetActive(false);
        infoPanel.SetActive(false);
    }

    public void ShowSettings()
    {
        mainMenuPanel.SetActive(false);
        startPanel.SetActive(false);
        settingsPanel.SetActive(true);
        infoPanel.SetActive(false);
    }

    public void ShowInfo()
    {
        mainMenuPanel.SetActive(false);
        startPanel.SetActive(false);
        settingsPanel.SetActive(false);
        infoPanel.SetActive(true);
    }

    public void StartAR()
    {
        SceneManager.LoadScene(arSceneName);
    }
}
