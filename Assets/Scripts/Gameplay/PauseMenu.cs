using UnityEngine;
using UnityEngine.SceneManagement;

public class PauseMenu : MonoBehaviour
{
    public void ResetScene()
    {
        LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    public void ReturnToMenu()
    {
        LoadScene(0);
    }

    public void LoadScene(int index)
    {
        if (index < 0 || index >= SceneManager.sceneCountInBuildSettings)
        {
            return;
        }

        if (LoadManager.instance != null)
            LoadManager.instance.LoadScene(index);
        else
            SceneManager.LoadScene(index);
    }

    public void QuitApp()
    {
        Application.Quit();
    }
}
