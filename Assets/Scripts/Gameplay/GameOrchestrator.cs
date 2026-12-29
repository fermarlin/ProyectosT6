using UnityEngine;
using System.Collections;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;

public class GameOrchestrator : MonoBehaviour
{
    [Header("Game State")]
    public bool gamePaused = false;
    public static GameOrchestrator instance;
    public float resetTime = 5f;

    [System.Serializable]
    public struct TextPremade
    {
        [TextArea(2, 5)] public string textPremade;
        public AudioClip audioC;
    }

    [SerializeField] private Animator cameraAnimator;

    [Header("Texts")]
    [SerializeField] private TextPremade[] initTexts;
    [SerializeField] private TextPremade[] shieldUpText;
    [SerializeField] private TextPremade[] shieldDownText;
    [SerializeField] private TextPremade[] megaLaserActiveText;
    [SerializeField] private TextPremade[] doubleWeaponActiveText;
    [SerializeField] private TextPremade[] bossText;
    [SerializeField] private TextPremade[] deadPlayerText;
    [SerializeField] private TextPremade[] missionCompleteText;
    [SerializeField] private Animator pauseAnimator;

    [Header("Nuevo sistema de niveles")]
    [SerializeField] private LevelDirector levelDirector;

    [Header("Boss - sistema antiguo (fallback)")]
    [SerializeField] private float survivalTime = 0;
    [SerializeField] private GameObject bossprefab;
    [SerializeField] private GameObject enemies;

    private bool cinematic;
    private bool hasGotAnyBarrier;
    private bool hasGotDoubleWeapon;
    private Coroutine textCoroutine;
    private SpaceshipInput controls;
    private bool playerIsDead;
    private bool missionCompleted;
    private bool bossSpawned;
    private bool useLevelDirector;
    private LifeSystem bossLife;

    private LevelData CurrentLevel => useLevelDirector && levelDirector != null
        ? levelDirector.Data : null;

    private void Awake()
    {
        // Cada escena jugable tiene su propio GameOrchestrator.
        // No conservar la referencia de la escena anterior al recargar.
        instance = this;
        gamePaused = false;
        cinematic = false;
        Time.timeScale = 1f;
        controls = new SpaceshipInput();

        if (levelDirector == null)
            levelDirector = GetComponent<LevelDirector>();

        useLevelDirector = levelDirector != null && levelDirector.HasLevel;

        if (useLevelDirector)
            DisableLegacyGenerators();
    }

    private void DisableLegacyGenerators()
    {
        if (enemies == null) return;

        EnemyGenerator[] legacyGenerators =
            enemies.GetComponentsInChildren<EnemyGenerator>(true);

        foreach (EnemyGenerator generator in legacyGenerators)
            generator.enabled = false;
    }

    private void OnEnable()
    {
        controls.Spaceship.Pause.performed += OnPausePerformed;
        controls.Spaceship.Pause.Enable();
    }

    private void OnDisable()
    {
        if (controls == null) return;
        controls.Spaceship.Pause.performed -= OnPausePerformed;
        controls.Spaceship.Pause.Disable();
    }

    private void OnDestroy()
    {
        if (bossLife != null)
            bossLife.OnHealthChanged -= BossDead;
        if (controls != null)
            controls.Dispose();
        if (instance == this)
            instance = null;
    }

    private void Start()
    {

        if (levelDirector == null)
            levelDirector = GetComponent<LevelDirector>();

        useLevelDirector = levelDirector != null && levelDirector.HasLevel;

        if (levelDirector != null && levelDirector.Data != null && !useLevelDirector)
        {
            return;
        }

        LevelData level = CurrentLevel;

        if (useLevelDirector)
        {
            DisableLegacyGenerators();
            levelDirector.BeginLevel(this);
            ShowRandom(level != null && level.overrideMissionTexts ? level.introTexts : initTexts);
        }
        else
        {
            ShowRandom(initTexts);
            StartCoroutine(LevelTimer());
        }
    }

    private void ShowRandom(TextPremade[] pool)
    {
        if (pool == null || pool.Length == 0) return;
        int i = Random.Range(0, pool.Length);
        ShowLevelMessage(pool[i].textPremade, pool[i].audioC);
    }

    public void ShowLevelMessage(string text, AudioClip audio = null)
    {
        if (TextBoxManager.instance == null ||
            (string.IsNullOrEmpty(text) && audio == null))
            return;

        if (textCoroutine != null) StopCoroutine(textCoroutine);
        textCoroutine = StartCoroutine(TextBoxManager.instance.ChangeTextCoroutine(text, audio));
    }

    public void CinematicPause(bool value)
    {
        cinematic = value;
        PauseGame(value);
    }

    public void PauseGame(bool value)
    {
        gamePaused = cinematic || value;
        if (pauseAnimator != null)
            pauseAnimator.SetBool("GamePause", !cinematic && value);
    }

    public void Barrier(bool up)
    {
        if (up && !hasGotAnyBarrier)
        {
            ShowRandom(shieldUpText);
            hasGotAnyBarrier = true;
        }
        else if (!up)
            ShowRandom(shieldDownText);
    }

    public void MegaLaserRecharged()
    {
        ShowRandom(megaLaserActiveText);
    }

    public void DoubleWeapon()
    {
        if (hasGotDoubleWeapon) return;
        ShowRandom(doubleWeaponActiveText);
        hasGotDoubleWeapon = true;
    }

    public void PlayerDead()
    {
        if (playerIsDead || missionCompleted) return;

        playerIsDead = true;
        if (useLevelDirector)
            levelDirector.StopLevel(false);

        ShowRandom(deadPlayerText);
        StartCoroutine(ResetScene());
    }

    public void SpawnLevelBoss(GameObject prefab, Transform spawnPoint = null)
    {
        if (playerIsDead || missionCompleted || bossSpawned) return;
        if (prefab == null)
        {
            CompleteLevel(false);
            return;
        }

        if (prefab.GetComponentInChildren<LifeSystem>(true) == null)
        {
            return;
        }

        bossSpawned = true;
        LevelData level = CurrentLevel;
        ShowRandom(level != null && level.overrideMissionTexts ? level.bossTexts : bossText);

        GameObject boss = spawnPoint != null
            ? Instantiate(prefab, spawnPoint.position, spawnPoint.rotation)
            : Instantiate(prefab);

        bossLife = boss.GetComponentInChildren<LifeSystem>(true);
        bossLife.OnHealthChanged += BossDead;

        if (cameraAnimator != null)
            cameraAnimator.SetBool("Boss", true);
    }

    private void BossDead(float currentHealth, float maxHealth)
    {
        if (currentHealth > 0 || playerIsDead || missionCompleted) return;
        if (bossLife != null)
            bossLife.OnHealthChanged -= BossDead;

        CompleteLevel(true);
    }

    public void CompleteLevel(bool defeatedBoss)
    {
        if (playerIsDead || missionCompleted) return;
        missionCompleted = true;

        LevelData level = CurrentLevel;
        if (useLevelDirector)
            levelDirector.StopLevel(level != null && level.clearEnemiesOnCompletion);

        if (defeatedBoss && cameraAnimator != null)
            cameraAnimator.SetBool("BossDead", true);

        ShowRandom(level != null && level.overrideMissionTexts
            ? level.completionTexts : missionCompleteText);

        int nextIndex = level != null ? level.nextSceneBuildIndex : 0;
        StartCoroutine(LoadSceneAfterDelay(nextIndex));
    }

    private IEnumerator LoadSceneAfterDelay(int buildIndex)
    {
        yield return new WaitForSeconds(Mathf.Max(0f, resetTime));
        LoadSceneSafely(buildIndex);
    }

    public IEnumerator ResetScene()
    {
        int index = SceneManager.GetActiveScene().buildIndex;
        yield return PausableWait(resetTime);
        LoadSceneSafely(index);
    }

    public IEnumerator ResetToMainMenu()
    {
        yield return new WaitForSeconds(Mathf.Max(0f, resetTime));
        LoadSceneSafely(0);
    }

    private void LoadSceneSafely(int index)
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

    public IEnumerator PausableWait(float seconds)
    {
        float timepassed = 0f;
        while (timepassed < seconds)
        {
            if (!gamePaused) timepassed += Time.deltaTime;
            yield return null;
        }
    }

    public IEnumerator LevelTimer()
    {
        // Compatibilidad con las escenas antiguas sin LevelData.
        yield return PausableWait(survivalTime);
        if (playerIsDead || missionCompleted) yield break;

        if (enemies != null) enemies.SetActive(false);
        SpawnLevelBoss(bossprefab);
    }

    private void OnPausePerformed(InputAction.CallbackContext context)
    {
        PauseGame(!gamePaused);
    }
}
