using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(SpriteRenderer))]
public sealed class PlayerController2D : MonoBehaviour
{
    [SerializeField] private InputActionAsset inputActions;
    [SerializeField] private Sprite idleSprite;
    [SerializeField] private Sprite jumpSprite;
    [SerializeField] private Sprite walkSpriteA;
    [SerializeField] private Sprite walkSpriteB;

    [Header("Movimiento")]
    [SerializeField, Min(0f)] private float runSpeed = 7f;
    [SerializeField, Min(0f)] private float groundAcceleration = 75f;
    [SerializeField, Min(0f)] private float airAcceleration = 45f;
    [SerializeField, Min(0f)] private float gravityScale = 3.5f;
    [SerializeField, Min(1f)] private float fallGravityMultiplier = 1.55f;
    [SerializeField, Min(1f)] private float shortJumpGravityMultiplier = 2.4f;
    [SerializeField, Min(0f)] private float maxFallSpeed = 18f;

    [Header("Saltos")]
    [SerializeField, Min(0f)] private float jumpSpeed = 12.5f;
    [SerializeField, Min(0f)] private float airJumpSpeed = 11.8f;
    [SerializeField, Min(0f)] private float coyoteTime = 0.1f;
    [SerializeField, Min(0f)] private float jumpBufferTime = 0.12f;
    [SerializeField, Min(0f)] private float wallSlideSpeed = 2.5f;
    [SerializeField] private Vector2 wallJumpSpeed = new(8f, 12.5f);
    [SerializeField, Min(0f)] private float wallJumpControlDelay = 0.12f;

    [Header("Dash y reaparición")]
    [SerializeField, Min(0f)] private float dashSpeed = 18f;
    [SerializeField, Min(0.02f)] private float dashDuration = 0.14f;
    [SerializeField] private float fallLimit = -20f;

    private readonly List<ContactPoint2D> contacts = new(8);
    private Rigidbody2D body;
    private CapsuleCollider2D capsule;
    private SpriteRenderer spriteRenderer;
    private InputActionMap controls;
    private InputAction moveAction;
    private InputAction jumpAction;
    private InputAction dashAction;
    private Vector2 spawnPosition;
    private float moveInput;
    private bool jumpHeld;
    private float jumpRequestedUntil = float.NegativeInfinity;
    private float groundJumpUntil = float.NegativeInfinity;
    private float wallJumpControlUntil = float.NegativeInfinity;
    private float dashRequestedUntil = float.NegativeInfinity;
    private bool airJumpAvailable = true;
    private bool dashAvailable = true;
    private float dashEndsAt = float.NegativeInfinity;
    private int facing = 1;
    private float walkCycle;

    public void SetFallLimit(float worldY) => fallLimit = worldY;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        capsule = GetComponent<CapsuleCollider2D>();
        spriteRenderer = GetComponent<SpriteRenderer>();
        spawnPosition = body.position;
        body.gravityScale = gravityScale;

        var actions = inputActions != null ? inputActions : InputSystem.actions;
        if (actions == null)
        {
            Debug.LogError("El jugador necesita un archivo de acciones de entrada.", this);
            enabled = false;
            return;
        }

        controls = actions.FindActionMap("Player", true).Clone();
        moveAction = controls.FindAction("Move", true);
        jumpAction = controls.FindAction("Jump", true);
        dashAction = controls.FindAction("Sprint", true);
    }

    private void OnEnable()
    {
        moveAction.Enable();
        jumpAction.Enable();
        dashAction.Enable();
    }

    private void OnDisable()
    {
        controls?.Disable();
        body.gravityScale = gravityScale;
    }

    private void OnDestroy() => controls?.Dispose();

    private void Update()
    {
        moveInput = moveAction.ReadValue<Vector2>().x;
        jumpHeld = jumpAction.IsPressed();

        float bufferUntil = Time.time + Mathf.Max(jumpBufferTime, Time.fixedDeltaTime);
        if (jumpAction.WasPressedThisFrame())
        {
            jumpRequestedUntil = bufferUntil;
        }

        if (dashAction.WasPressedThisFrame())
        {
            dashRequestedUntil = bufferUntil;
        }
    }

    private void FixedUpdate()
    {
        if (body.position.y < fallLimit)
        {
            Respawn();
            return;
        }

        float now = Time.fixedTime;
        float step = Time.fixedDeltaTime;
        Vector2 velocity = body.linearVelocity;
        ReadContacts(out bool grounded, out bool wallLeft, out bool wallRight);
        grounded &= velocity.y <= 0.1f;
        int wall = wallRight ? 1 : 0;
        if (wallLeft && (!wallRight || facing < 0))
        {
            wall = -1;
        }

        if (dashEndsAt != float.NegativeInfinity)
        {
            if (now < dashEndsAt && !(facing < 0 ? wallLeft : wallRight))
            {
                ApplyDash(step);
                return;
            }

            dashEndsAt = float.NegativeInfinity;
            velocity.x = moveInput * runSpeed;
        }

        if (grounded)
        {
            groundJumpUntil = now + coyoteTime;
            airJumpAvailable = true;
            dashAvailable = true;
            wallJumpControlUntil = float.NegativeInfinity;
        }

        if (now >= wallJumpControlUntil && Mathf.Abs(moveInput) > 0.01f)
        {
            facing = moveInput > 0f ? 1 : -1;
        }

        if (dashAvailable && now <= dashRequestedUntil && !(facing < 0 ? wallLeft : wallRight))
        {
            dashAvailable = false;
            dashRequestedUntil = float.NegativeInfinity;
            dashEndsAt = now + dashDuration;
            wallJumpControlUntil = float.NegativeInfinity;
            ApplyDash(step);
            return;
        }

        if (now <= jumpRequestedUntil && TryJump(ref velocity, now, wall))
        {
            grounded = false;
        }

        if (now >= wallJumpControlUntil)
        {
            float acceleration = grounded ? groundAcceleration : airAcceleration;
            velocity.x = Mathf.MoveTowards(velocity.x, moveInput * runSpeed, acceleration * step);
        }

        bool sliding = !grounded && wall != 0 && wall * moveInput > 0.01f && velocity.y < 0f;
        float gravity = gravityScale;
        if (velocity.y < 0f)
        {
            gravity *= fallGravityMultiplier;
        }
        else if (!jumpHeld && velocity.y > 0f)
        {
            gravity *= shortJumpGravityMultiplier;
        }

        body.gravityScale = gravity;
        if (velocity.y < 0f)
        {
            float speedLimit = sliding ? wallSlideSpeed : maxFallSpeed;
            velocity.y = Mathf.Max(velocity.y, Mathf.Min(0f, -speedLimit - Physics2D.gravity.y * gravity * step));
        }

        body.linearVelocity = velocity;
        UpdateSprite(grounded, Mathf.Abs(velocity.x), step);
    }

    private void ReadContacts(out bool grounded, out bool wallLeft, out bool wallRight)
    {
        grounded = wallLeft = wallRight = false;
        capsule.GetContacts(contacts);
        foreach (var contact in contacts)
        {
            Vector2 normal = contact.normal;
            if (normal.y > 0.6f)
            {
                grounded = true;
                continue;
            }

            var surface = contact.collider == capsule ? contact.otherCollider : contact.collider;
            if (surface.usedByEffector && surface.TryGetComponent<PlatformEffector2D>(out var effector) && effector.useOneWay)
            {
                continue;
            }

            wallLeft |= normal.x > 0.8f;
            wallRight |= normal.x < -0.8f;
        }
    }

    private bool TryJump(ref Vector2 velocity, float now, int wall)
    {
        if (now <= groundJumpUntil)
        {
            velocity.y = jumpSpeed;
        }
        else if (wall != 0 && now >= wallJumpControlUntil)
        {
            facing = -wall;
            velocity = new Vector2(facing * wallJumpSpeed.x, wallJumpSpeed.y);
            wallJumpControlUntil = now + wallJumpControlDelay;
        }
        else if (airJumpAvailable)
        {
            velocity.y = airJumpSpeed;
            airJumpAvailable = false;
        }
        else
        {
            return false;
        }

        groundJumpUntil = jumpRequestedUntil = float.NegativeInfinity;
        return true;
    }

    private void ApplyDash(float step)
    {
        body.gravityScale = 0f;
        body.linearVelocity = new Vector2(facing * dashSpeed, 0f);
        UpdateSprite(false, 0f, step);
    }

    private void UpdateSprite(bool grounded, float speed, float step)
    {
        spriteRenderer.flipX = facing < 0;
        if (!grounded || speed < 0.25f)
        {
            walkCycle = 0f;
            spriteRenderer.sprite = grounded ? idleSprite : jumpSprite;
            return;
        }

        walkCycle = Mathf.Repeat(walkCycle + speed * step, 1.2f);
        spriteRenderer.sprite = walkCycle < 0.6f ? walkSpriteA : walkSpriteB;
    }

    private void Respawn()
    {
        body.position = spawnPosition;
        body.linearVelocity = Vector2.zero;
        body.gravityScale = gravityScale;
        groundJumpUntil = jumpRequestedUntil = dashRequestedUntil = wallJumpControlUntil = float.NegativeInfinity;
        dashEndsAt = float.NegativeInfinity;
        airJumpAvailable = dashAvailable = true;
        UpdateSprite(true, 0f, 0f);
    }
}
