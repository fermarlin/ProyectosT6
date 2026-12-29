using System;
using UnityEngine;

[CreateAssetMenu(fileName = "Level_0X", menuName = "Spaceship/Level Data")]
public class LevelData : ScriptableObject
{
    public enum SpawnPattern
    {
        Random,
        Center,
        Line,
        AlternatingSides,
        LeftToRight,
        RightToLeft
    }

    [Serializable]
    public class EnemyWave
    {
        public string waveName = "Nueva oleada";
        public GameObject enemyPrefab;

        [Min(0f)] public float startTime = 0f;
        [Min(0f)] public float endTime = 15f;
        [Min(0.05f)] public float spawnInterval = 2f;

        public SpawnPattern pattern = SpawnPattern.Random;
        [Min(1)] public int enemiesPerSpawn = 1;
        [Range(0f, 1f)] public float formationWidth = 0.35f;
        [Min(1)] public int maxEnemiesAlive = 10;
        [Min(0)] public int maxTotalEnemies = 0;
    }

    [Serializable]
    public class TimedMessage
    {
        [Min(0f)] public float time;
        [TextArea(2, 5)] public string text;
        public AudioClip audio;
    }

    [Header("Nivel")]
    public string levelName = "Level 01";
    [Min(0.1f)] public float duration = 90f;

    [Header("Oleadas")]
    public EnemyWave[] waves = new EnemyWave[0];

    [Header("Dialogos")]
    public bool overrideMissionTexts;
    public GameOrchestrator.TextPremade[] introTexts = new GameOrchestrator.TextPremade[0];
    public TimedMessage[] timedMessages = new TimedMessage[0];
    public GameOrchestrator.TextPremade[] bossTexts = new GameOrchestrator.TextPremade[0];
    public GameOrchestrator.TextPremade[] completionTexts = new GameOrchestrator.TextPremade[0];

    [Header("Final de nivel")]
    public GameObject bossPrefab;
    public bool clearEnemiesOnBoss = true;
    public bool clearEnemiesOnCompletion = true;
    [Min(0)] public int nextSceneBuildIndex = 0;

    private void OnValidate()
    {
        duration = Mathf.Max(0.1f, duration);
        nextSceneBuildIndex = Mathf.Max(0, nextSceneBuildIndex);

        if (waves != null)
        {
            foreach (EnemyWave wave in waves)
            {
                if (wave == null) continue;
                wave.startTime = Mathf.Max(0f, wave.startTime);
                wave.endTime = Mathf.Max(wave.startTime, wave.endTime);
                wave.spawnInterval = Mathf.Max(0.05f, wave.spawnInterval);
                wave.enemiesPerSpawn = Mathf.Max(1, wave.enemiesPerSpawn);
                wave.maxEnemiesAlive = Mathf.Max(1, wave.maxEnemiesAlive);
                wave.maxTotalEnemies = Mathf.Max(0, wave.maxTotalEnemies);
            }
        }
    }
}
