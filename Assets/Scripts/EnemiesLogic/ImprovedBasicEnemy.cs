using UnityEngine;


public class ImprovedBasicEnemy : BasicEnemy
{
    [Header("Armamento mejorado - alas alternas")]
    [SerializeField, Min(1)] private int shotsPerBurst = 5;

    [SerializeField, Min(0.02f)] private float shotInterval = 0.12f;

    [SerializeField, Min(0f)] private float burstInterval = 0.7f;

    [Header("Estado del mejorado (Play Mode)")]
    [SerializeField] private bool firingLeftWing = true;
    [SerializeField] private int shotsFiredInBurst;

    private void Reset()
    {
        SetFlightDefaults(
            approach: 5f,
            strafe: 2.8f,
            width: 1.5f,
            distance: 8f,
            range: 12f,
            lifetime: 25f,
            exitSpeed: 6f);

        shotsPerBurst = 5;
        shotInterval = 0.12f;
        burstInterval = 0.7f;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        firingLeftWing = true;
        shotsFiredInBurst = 0;
    }

    protected override void UpdateWeapon(float dt, Vector3 aimDirection)
    {
        if (!WeaponsReady) return;

        WeaponCooldown -= dt;
        if (!CanFire || WeaponCooldown > 0f)
            return;

        FireSingleShot(firingLeftWing, aimDirection);
        shotsFiredInBurst++;

        if (shotsFiredInBurst >= Mathf.Max(1, shotsPerBurst))
        {
            shotsFiredInBurst = 0;
            firingLeftWing = !firingLeftWing;
            WeaponCooldown = Mathf.Max(0f, burstInterval);
        }
        else
        {
            WeaponCooldown = Mathf.Max(0.02f, shotInterval);
        }
    }
}
