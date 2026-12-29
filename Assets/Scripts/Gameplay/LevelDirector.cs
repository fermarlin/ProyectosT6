using System.Collections.Generic;
using UnityEngine;

public class LevelDirector : MonoBehaviour
{
    [Header("Configuracion")]
    [SerializeField] private LevelData levelData;
    [SerializeField] private Transform spawnLeft;
    [SerializeField] private Transform spawnRight;
    [SerializeField] private Transform bossSpawnPoint;
    [SerializeField] private Transform generatedEnemiesParent;

    [Header("Estado (Play Mode)")]
    [SerializeField] private float elapsedTime;
    [SerializeField] private int enemiesSpawned;
    [SerializeField] private bool running;
    [SerializeField] private bool bossPhase;

    public LevelData Data => levelData;

    public bool HasLevel => levelData != null && enabled && gameObject.activeInHierarchy;
    public bool IsBossPhase => bossPhase;
    public bool IsRunning => running;

    private GameOrchestrator orchestrator;
    private Transform runtimeRoot;
    private readonly List<WaveRuntime> activeWaves = new List<WaveRuntime>();
    private readonly List<LevelData.TimedMessage> messages = new List<LevelData.TimedMessage>();
    private int nextMessageIndex;
    private bool initialized;
    private bool reportedInitialPause;

    private sealed class WaveRuntime
    {
        public LevelData.EnemyWave Config;
        public Transform Root;
        public float NextSpawn;
        public int Spawned;
        public int SpawnCycle;
    }

    public void BeginLevel(GameOrchestrator owner)
    {
        if (initialized)
        {
            return;
        }

        if (owner == null || !HasLevel)
        {
            return;
        }

        orchestrator = owner;
        elapsedTime = 0f;
        enemiesSpawned = 0;
        bossPhase = false;
        running = false;
        reportedInitialPause = false;
        activeWaves.Clear();
        messages.Clear();
        nextMessageIndex = 0;

        if (levelData.bossPrefab != null &&
            levelData.bossPrefab.GetComponentInChildren<LifeSystem>(true) == null)
        {
            return;
        }

        bool hasWaves = false;
        if (levelData.waves != null)
        {
            foreach (LevelData.EnemyWave wave in levelData.waves)
            {
                if (wave != null && wave.enemyPrefab != null &&
                    wave.endTime > wave.startTime && wave.startTime < levelData.duration)
                {
                    hasWaves = true;
                    break;
                }
            }
        }

        if (hasWaves && (spawnLeft == null || spawnRight == null))
        {
            return;
        }

        GameObject root = new GameObject("Generated Enemies");
        runtimeRoot = root.transform;
        runtimeRoot.SetParent(generatedEnemiesParent != null
            ? generatedEnemiesParent : transform, false);

        if (levelData.waves != null)
        {
            for (int i = 0; i < levelData.waves.Length; i++)
            {
                LevelData.EnemyWave wave = levelData.waves[i];
                if (wave == null || wave.enemyPrefab == null) continue;

                if (wave.endTime <= wave.startTime || wave.startTime >= levelData.duration)
                {
                    continue;
                }

                GameObject waveRoot = new GameObject((i + 1) + " - " + wave.waveName);
                waveRoot.transform.SetParent(runtimeRoot, false);

                activeWaves.Add(new WaveRuntime
                {
                    Config = wave,
                    Root = waveRoot.transform,
                    NextSpawn = Mathf.Max(0f, wave.startTime)
                });
            }
        }

        if (levelData.timedMessages != null)
        {
            foreach (LevelData.TimedMessage message in levelData.timedMessages)
            {
                if (message != null && message.time >= 0f && message.time < levelData.duration)
                    messages.Add(message);
            }
        }

        messages.Sort((a, b) => a.time.CompareTo(b.time));
        nextMessageIndex = 0;
        initialized = true;
        running = true;

    }

    private void Update()
    {
        if (!running || orchestrator == null)
            return;

        if (orchestrator.gamePaused || Time.timeScale <= 0f)
        {
            if (elapsedTime == 0f && !reportedInitialPause)
            {
                reportedInitialPause = true;
            }
            return;
        }

        if (elapsedTime >= levelData.duration)
        {
            FinishNormalPhase();
            return;
        }

        ProcessMessages();
        for (int i = 0; i < activeWaves.Count; i++)
            ProcessWave(activeWaves[i]);

        elapsedTime = Mathf.Min(levelData.duration, elapsedTime + Time.deltaTime);
    }

    private void ProcessMessages()
    {
        while (nextMessageIndex < messages.Count &&
               messages[nextMessageIndex].time <= elapsedTime)
        {
            LevelData.TimedMessage message = messages[nextMessageIndex++];
            orchestrator.ShowLevelMessage(message.text, message.audio);
        }
    }

    private void ProcessWave(WaveRuntime wave)
    {
        LevelData.EnemyWave config = wave.Config;
        if (elapsedTime < config.startTime || elapsedTime >= config.endTime ||
            elapsedTime < wave.NextSpawn || wave.Root == null)
            return;

        wave.NextSpawn = elapsedTime + Mathf.Max(0.05f, config.spawnInterval);


        int freeSlots = Mathf.Max(0, config.maxEnemiesAlive - wave.Root.childCount);
        int amount = Mathf.Min(freeSlots, Mathf.Max(1, config.enemiesPerSpawn));
        if (config.maxTotalEnemies > 0)
            amount = Mathf.Min(amount, Mathf.Max(0, config.maxTotalEnemies - wave.Spawned));

        if (amount <= 0) return;

        float width = amount > 1 ? Mathf.Clamp01(config.formationWidth) : 0f;
        float center = ChooseCenter(config.pattern, wave.SpawnCycle, width);

        BasicEnemy basicPrefab = config.enemyPrefab.GetComponent<BasicEnemy>();
        BasicEnemy.DeploymentFormation formation = null;
        Vector3 formationCenter = Vector3.zero;
        Vector3 formationDirection = Vector3.right;
        float formationGap = 0f;

        if (amount > 1 && basicPrefab != null && basicPrefab.KeepDeploymentFormation)
        {
            bool isLine = config.pattern == LevelData.SpawnPattern.Line;
            formationCenter = Vector3.Lerp(spawnLeft.position, spawnRight.position,
                isLine ? 0.5f : center);
            formation = new BasicEnemy.DeploymentFormation(formationCenter);

            Vector3 line = spawnRight.position - spawnLeft.position;
            line.y = 0f;
            float lineLength = line.magnitude;
            if (lineLength > 0.0001f)
                formationDirection = line / lineLength;

            float originalGap = lineLength * (isLine ? 1f : width) / (amount - 1);

            formationGap = Mathf.Max(0f, basicPrefab.MinimumFormationGap - originalGap);
        }

        for (int i = 0; i < amount; i++)
        {
            float x;
            if (config.pattern == LevelData.SpawnPattern.Line)
                x = amount == 1 ? 0.5f : (float)i / (amount - 1);
            else
                x = amount == 1 ? center : Mathf.Lerp(center - width * 0.5f,
                    center + width * 0.5f, (float)i / (amount - 1));

            Vector3 position = Vector3.Lerp(spawnLeft.position, spawnRight.position, x);
            Quaternion rotation = Quaternion.Slerp(spawnLeft.rotation, spawnRight.rotation, x);
            if (formation != null && formationGap > 0f)
                position += formationDirection * ((i - (amount - 1) * 0.5f) * formationGap);

            GameObject spawned = Instantiate(config.enemyPrefab, position, rotation, wave.Root);

            if (formation != null)
            {
                BasicEnemy member = spawned.GetComponent<BasicEnemy>();
                if (member != null)
                    member.AssignDeploymentFormation(formation, position - formationCenter);
            }
            wave.Spawned++;
            enemiesSpawned++;
        }

        wave.SpawnCycle++;
    }

    private static float ChooseCenter(LevelData.SpawnPattern pattern, int cycle, float width)
    {
        float center;
        switch (pattern)
        {
            case LevelData.SpawnPattern.Random:
                center = Random.Range(width * 0.5f, 1f - width * 0.5f);
                break;
            case LevelData.SpawnPattern.AlternatingSides:
                center = cycle % 2 == 0 ? 0.15f : 0.85f;
                break;
            case LevelData.SpawnPattern.LeftToRight:
                center = (cycle % 5) / 4f;
                break;
            case LevelData.SpawnPattern.RightToLeft:
                center = 1f - (cycle % 5) / 4f;
                break;
            default:
                center = 0.5f;
                break;
        }

        return Mathf.Clamp(center, width * 0.5f, 1f - width * 0.5f);
    }

    private void FinishNormalPhase()
    {
        running = false;
        if (levelData.bossPrefab != null)
        {
            bossPhase = true;
            if (levelData.clearEnemiesOnBoss)
                ClearGeneratedEnemies();

            orchestrator.SpawnLevelBoss(levelData.bossPrefab, bossSpawnPoint);
        }
        else
        {
            orchestrator.CompleteLevel(false);
        }
    }

    public void StopLevel(bool clearEnemies)
    {
        running = false;
        if (clearEnemies)
            ClearGeneratedEnemies();
    }

    private void ClearGeneratedEnemies()
    {
        if (runtimeRoot == null) return;
        runtimeRoot.gameObject.SetActive(false);
        Destroy(runtimeRoot.gameObject);
        runtimeRoot = null;
    }

    private void OnDrawGizmosSelected()
    {
        if (spawnLeft == null || spawnRight == null) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(spawnLeft.position, spawnRight.position);
        Gizmos.DrawWireSphere(spawnLeft.position, 0.25f);
        Gizmos.DrawWireSphere(spawnRight.position, 0.25f);

        if (bossSpawnPoint != null)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(bossSpawnPoint.position, 0.4f);
        }
    }
}
