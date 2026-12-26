using UnityEngine;
using UnityEngine.InputSystem;

public class SpaceshipMovement : MonoBehaviour
{
    // Este script gestiona el movimiento del player

    [SerializeField] 
    private float speed = 5f;                 // Velocidad de desplazamiento en X y Z
    [SerializeField, Range(0f, 0.49f)]
    private float screenMargin = 0.05f;       // Margen en los cuatro bordes de la pantalla

    private SpaceshipInput controls;          // Los controles del jugador, del newInputsystem
    private Vector2 moveInput;               // X: lateral, Y del input: avance/retroceso en Z
    private Camera cam;                       // Camara principal para conseguir los limites de la pantalla

    void Awake() {
       // Inicializa los controles
       controls = new SpaceshipInput(); 
    } 

    void Start()
    {
        cam = Camera.main;
        if (cam == null)
            Debug.LogWarning("SpaceshipMovement: no se encontro una camara con el tag MainCamera.");
    }

    void OnEnable()
    {
        // Habilita el input y se suscribe a las funciones de movimiento, tanto si esta pulsando como si ha soltado
        controls.Spaceship.Movement.performed += OnMovementPerformed;
        controls.Spaceship.Movement.canceled += OnMovementCanceled;
        controls.Spaceship.Enable();
    }

    void OnDisable(){
        // Desactiva los inputs si desactivamos este componente
        controls.Spaceship.Movement.performed -= OnMovementPerformed;
        controls.Spaceship.Movement.canceled -= OnMovementCanceled;
        controls.Spaceship.Disable();
        moveInput = Vector2.zero;
    } 

    void Update()
    {
        // No mover si el juego esta en pausa
        if(!GameOrchestrator.instance.gamePaused){
            // Mover en X y Z sin modificar la altura (Y).
            Vector3 pos = transform.position;
            pos.x += moveInput.x * speed * Time.deltaTime;
            pos.z += moveInput.y * speed * Time.deltaTime;

            // Limitar el movimiento a los cuatro bordes de la pantalla.
            transform.position = ClampToScreen(pos, transform.position);

            // Esto es una indicacion visual de la nave para que se vea que esta moviendose a un lado u otro
            float targetZRotation = moveInput.x * -30f; 
            Quaternion targetRotation = Quaternion.Euler(0f, 0f, targetZRotation);
            transform.rotation = Quaternion.Lerp(transform.rotation, targetRotation, Time.deltaTime * 5f);
        }
    }

    private Vector3 ClampToScreen(Vector3 position, Vector3 previousPosition)
    {
        if (cam == null)
            return position;

        // Convertimos la posicion a coordenadas de pantalla (0 a 1).
        Vector3 viewport = cam.WorldToViewportPoint(position);

        // Impedimos que la nave atraviese los planos de recorte de la camara.
        if (viewport.z <= cam.nearClipPlane || viewport.z >= cam.farClipPlane)
            return previousPosition;

        float margin = Mathf.Clamp(screenMargin, 0f, 0.49f);
        float x = Mathf.Clamp(viewport.x, margin, 1f - margin);
        float y = Mathf.Clamp(viewport.y, margin, 1f - margin);

        // Si esta dentro de la pantalla no hace falta corregir su posicion.
        if (x == viewport.x && y == viewport.y)
            return position;

        // Proyectamos el punto limitado de la pantalla sobre el plano XZ
        // de la nave para mantener exactamente su altura en Y.
        Ray ray = cam.ViewportPointToRay(new Vector3(x, y, 0f));
        Plane movementPlane = new Plane(Vector3.up, position);

        if (movementPlane.Raycast(ray, out float distance))
        {
            Vector3 corrected = ray.GetPoint(distance);
            float correctedDepth = cam.WorldToViewportPoint(corrected).z;
            if (correctedDepth <= cam.nearClipPlane || correctedDepth >= cam.farClipPlane)
                return previousPosition;

            corrected.y = position.y;
            return corrected;
        }

        // Si el rayo no corta el plano de movimiento, mantenemos la
        // ultima posicion para impedir que la nave salga de la pantalla.
        return previousPosition;
    }

    private void OnMovementPerformed(InputAction.CallbackContext context)
    {
        // Lee los dos ejes de Movement (Vector2). Mantiene el comportamiento
        // original de velocidad completa, sin acelerar en diagonal.
        Vector2 input = context.ReadValue<Vector2>();
        moveInput = new Vector2(
            input.x == 0f ? 0f : Mathf.Sign(input.x),
            input.y == 0f ? 0f : Mathf.Sign(input.y)
        );
        moveInput = Vector2.ClampMagnitude(moveInput, 1f);
    }

    private void OnMovementCanceled(InputAction.CallbackContext context)
    {
        // Al soltar el input, para el movimiento
        moveInput = Vector2.zero;
    }
}
