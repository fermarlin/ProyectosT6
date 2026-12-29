using UnityEngine;

public class LifeSystem : MonoBehaviour
{
    // Este script gestiona el sistema de vida de los enemigos

    [Header("Health Parameters")]
    [SerializeField]
    private int maxHealth = 2;                      // Vida maxima de la nave
    [SerializeField] 
    private ParticleSystem deathParticle;           // Particulas para cuando muere
    [SerializeField] 
    private Animator shipAnimator;                  // Animator para dar feedback de dano

    [Header("Power UP Parameters")]
    [SerializeField]
    [Range(0, 1)]
    private float dropProb = .5f;                   // Probabilidad de dropear un objeto
    [SerializeField]
    private GameObject[] poweUpPrefab;              // Lista de posibles power-ups a dropear cuando mueres

    [Header("Barrier Parametres")]
    [SerializeField]
    private bool canHaveBarrier = false;            // Si este objeto puede activar el escudo 
    [SerializeField]
    private int barriermaxHealth = 2;               // Cuantos golpes puede recibir el escudo
    [SerializeField]
    private Animator barrier;                       // Animator de el escudo
    
    [Header("Game Orchestrator Parametres")]
    [SerializeField]
    private bool isPlayer = false;                  // Marca si este LifeSystem es el jugador

    private bool activeBarrier = false;             // Si el escudo esta activa o no
    private float currentbarrierHealth = 0;         // La vida actual del escudo
    private float currentHealth;                    // Vida actual de la nave
    private KamikazeEnemy directionalEnemy;
    public bool IsDead => isDead;
    public bool IsPlayer => isPlayer;
    public bool UsesDirectionalArmor => directionalEnemy != null && directionalEnemy.isActiveAndEnabled;

    private bool isDead = false;                    // Esto es para que si disparo con el doble disparo la nave no muera dos veces y spawnee mas power up de la cuenta guardo esta flag

    public event System.Action<float, float> OnHealthChanged;


    private void Awake(){
        // Inicializa la vida al maximo al instanciar
        currentHealth = maxHealth;
        directionalEnemy = GetComponent<KamikazeEnemy>();
    }

    // Ataques que conocen el lado desde el que llegan. Los enemigos normales
    // conservan exactamente su modificacion de vida habitual.
    public bool ReceiveAttack(float value, Vector3 impactPosition, Vector3 fallbackSourceDirection)
    {
        if (isDead) return false;

        if (value < 0f && UsesDirectionalArmor)
            return directionalEnemy.ReceiveDirectionalHit(impactPosition, fallbackSourceDirection);

        ChangeHealth(value);
        return true;
    }

    // Muerte inmediata para enemigos que explotan. No consume un escudo.
    public void ForceDeath()
    {
        if (isDead) return;
        activeBarrier = false;
        currentbarrierHealth = 0;
        ChangeHealth(-Mathf.Max(1f, currentHealth));
    }

    public void ChangeHealth(float value){
        if (isDead) return;

        // Modifica la vida (positiva cura, negativa hace dano). Si hay escudo activa y el dano es negativo primero se consume la escudo antes de afectar a la vida.

        if(activeBarrier&&value<0){
            currentbarrierHealth--;

            if(currentbarrierHealth<=0) {
                // Al agotarse la escudo, se pone el bool del animator para que se muestre en pantalla y se notifica al manager si es el player para que de el mensaje en pantalla
                activeBarrier = false;
                barrier.SetBool("BarrierUp", false);
                if(isPlayer){
                 if(GameOrchestrator.instance){
                    GameOrchestrator.instance.Barrier(false);
                 }
                }
            }
            return; // Si el escudo estaba activo ya sale de aqui para que no le haga dano al player
        }

        // Aplica el cambio a la vida
        currentHealth+=value;
        
        if (currentHealth>maxHealth){
            // Si la vida va a superar la maxima se establece la maxima y salgo de la funcion
            currentHealth = maxHealth;
            return;
        }

        // Notifica cambio de vida a otros scripts
        OnHealthChanged?.Invoke(currentHealth, maxHealth);

        // Chequea si se ha muerto el personaje
        if(currentHealth<=0&&!isDead){
            isDead=true;

            // Si es el jugador, le dice al manager que ponga el mensaje de muerte del player
            if(isPlayer){
                 if(GameOrchestrator.instance){
                    GameOrchestrator.instance.PlayerDead();
                 }
            }

            // Logica de drop si el Random.value (0..1), si es mayor que dropProb dropea un paquete
            bool randomPackGen = Random.value > dropProb;
            
            if (randomPackGen && poweUpPrefab != null && poweUpPrefab.Length > 0)
            {
                // Elige un power-up aleatorio y lo instancia en la posicion del objeto
                int randomPowerUp = Random.Range(0, poweUpPrefab.Length);
                Instantiate(poweUpPrefab[randomPowerUp], transform.position, Quaternion.identity);
            }
            PlayDeathEffect();
            // Destruye el objeto despues de todo
            Destroy(gameObject);
        }

        // Feedback visual de dano si esta el animator de la nave
        if(shipAnimator!=null&&value<0){
            shipAnimator.SetTrigger("Damage");
        }

    }

    private void PlayDeathEffect()
    {
        if (deathParticle == null) return;

        if (deathParticle.transform == transform)
        {
            return;
        }

        bool attached = deathParticle.transform.IsChildOf(transform);
        Vector3 position = directionalEnemy != null
            ? directionalEnemy.ExplosionPosition
            : (attached ? deathParticle.transform.position : transform.position);
        Quaternion rotation = attached ? deathParticle.transform.rotation : transform.rotation;
        Vector3 scale = deathParticle.transform.lossyScale;


        ParticleSystem effect = attached
            ? deathParticle
            : Instantiate(deathParticle, position, rotation);

        effect.transform.SetParent(null, true);
        effect.transform.SetPositionAndRotation(position, rotation);

        // El manager reproduce desde el inicio y limpia el efecto al terminar.
        if (ProjectileManager.PlayStandaloneImpact(effect, position, rotation, scale))
            return;

        // Compatibilidad si una escena antigua no tiene ProjectileManager.
        foreach (ParticleSystem particle in effect.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = particle.main;
            main.loop = false;
            main.stopAction = ParticleSystemStopAction.None;
        }
        effect.gameObject.SetActive(true);
        effect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule rootMain = effect.main;
        rootMain.stopAction = ParticleSystemStopAction.Destroy;
        effect.Play(true);
    }

    public void AddBarrier(){
        // Activa el escudo si se puede activa el bool del animator de la barrera y notifica al manager para que salte el texto con el audio
        if(canHaveBarrier){
            activeBarrier=true;
            barrier.SetBool("BarrierUp", true);
            currentbarrierHealth = barriermaxHealth;
            if(isPlayer){
                 if(GameOrchestrator.instance){
                    GameOrchestrator.instance.Barrier(true);
                 }
            }
        }
    }

    public void AutoDestruction(){
        // Autodestruccion ponendo la vida a 0
        ChangeHealth(-maxHealth);
    }

}
