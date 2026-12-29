using UnityEngine;

public class SpaceshipShoot : MonoBehaviour
{
    [SerializeField] private GameObject bulletPrefab;
    [SerializeField, Min(0.01f)] private float fireRate = 0.3f;
    [SerializeField] private AudioClip shootAudio;
    [SerializeField] private MegaLaser megaLaser;

    private SpaceshipInput controls;
    private float cooldownRemaining;

    private void Awake()
    {
        controls = new SpaceshipInput();
    }

    private void OnEnable()
    {
        cooldownRemaining = 0f;
        controls.Spaceship.Shoot.Enable();
    }

    private void OnDisable()
    {
        if (controls != null)
            controls.Spaceship.Shoot.Disable();
    }

    private void Update()
    {
        if (GameOrchestrator.instance != null && GameOrchestrator.instance.gamePaused)
            return;

        cooldownRemaining = Mathf.Max(0f, cooldownRemaining - Time.deltaTime);

        if (megaLaser != null && megaLaser.UsingMLaser())
            return;

        if (!controls.Spaceship.Shoot.IsPressed() || cooldownRemaining > 0f || bulletPrefab == null)
            return;

        ProjectileManager.Spawn(bulletPrefab, transform.position, transform.rotation);

        if (shootAudio != null && SoundManager.instance != null)
            SoundManager.instance.PlayAudioClip(shootAudio);

        cooldownRemaining = Mathf.Max(0.01f, fireRate);
    }

    private void OnDestroy()
    {
        if (controls != null)
            controls.Dispose();
    }
}
