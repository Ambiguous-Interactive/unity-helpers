# Utility Components Guide

## TL;DR: Why Use These

Drop-in MonoBehaviour components that solve common game development problems without writing custom scripts. Add them to GameObjects for instant functionality like motion animation, collision forwarding, transform following, and visual state management.

---

## Contents

- [Oscillator](#oscillator): Automatic circular/elliptical motion
- [ChildSpawner](#childspawner): Conditional prefab instantiation
- [CollisionProxy](#collisionproxy): Event-based collision detection
- [CircleLineRenderer](#circlelinerenderer): Visual circle debugging
- [MatchTransform](#matchtransform): Follow another transform
- [SpriteRendererSync](#spriterenderersync): Mirror sprite renderer state
- [SpriteRendererMetadata](#spriterenderermetadata): Stacked visual modifications
- [CenterPointOffset](#centerpointoffset): Define logical center points
- [AnimatorEnumStateMachine](#animatorenumstatemachine): Type-safe animator control
- [CoroutineHandler](#coroutinehandler): Singleton coroutine host
- [StartTracker](#starttracker): Lifecycle tracking
- [MatchColliderToSprite](#matchcollidertosprite): Auto-sync colliders
- [PolygonCollider2DOptimizer](#polygoncollider2doptimizer): Simplify collider shapes

---

<a id="oscillator"></a>

## Oscillator

**What it does:** Automatically moves a GameObject in a circular or elliptical pattern. Think "floating pickup" or "idle hover animation" without animators.

**Problem it solves:** Creating simple repetitive motion (hovering, bobbing, orbiting) usually requires animation curves or custom update loops. Oscillator handles it with three parameters.

### When to Use

✅ **Use for:**

- Floating/hovering UI elements
- Pickup items that gently bob
- Decorative objects with idle motion
- Circular patrol paths
- Simple pendulum motion

❌ **Don't use for:**

- Complex animation sequences (use Animator)
- Physics-based motion (use Rigidbody)
- Player/enemy movement (too rigid)

### How to Use

1. Add `Oscillator` component to any GameObject
2. Configure three parameters:
   - **speed**: Rotation speed (radians per second)
   - **width**: Horizontal amplitude (X-axis movement range)
   - **height**: Vertical amplitude (Y-axis movement range)

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Via code
Oscillator osc = gameObject.AddComponent<Oscillator>();
osc.speed = 2f;    // Two radians/second
osc.width = 1f;    // ±1 unit horizontally
osc.height = 0.5f; // ±0.5 units vertically
```

### Examples

**Gentle hover (coin pickup):**

```text
speed = 3
width = 0
height = 0.2
```

**Figure-8 motion:**

```text
speed = 2
width = 1
height = 1
```

**Horizontal sway:**

```text
speed = 1
width = 0.5
height = 0
```

### Important Notes

- Updates `transform.localPosition` in Update()
- Motion is relative to the original local position
- Starts from current time offset (unique per instance)
- Zero allocation per frame
- Works in 2D and 3D (only affects X and Y)

---

<a id="childspawner"></a>

## ChildSpawner

**What it does:** Conditionally instantiates prefabs as children based on environment (editor/development/release) with automatic duplicate prevention.

**Problem it solves:** Managing debug overlays, analytics, or development tools that should only exist in certain builds. Handles deduplication across scene loads and DontDestroyOnLoad scenarios.

### When to Use

✅ **Use for:**

- Debug UI overlays (FPS counters, console)
- Analytics managers (only in release builds)
- Development tools (cheat menus, level select)
- Platform-specific managers
- Scene-independent singleton spawners

❌ **Don't use for:**

- Regular gameplay objects (use Instantiate)
- One-time spawns (just call Instantiate)
- Objects that need complex initialization

### How to Use

Add `ChildSpawner` to a GameObject (often on a scene manager or empty GameObject):

**Inspector configuration:**

- **Prefabs**: Always spawned
- **Editor Only Prefabs**: Only in Unity Editor
- **Development Only Prefabs**: Only in Development builds
- **Spawn Method**: When to spawn (Awake/OnEnable/Start)
- **Dont Destroy On Load**: Persist across scenes

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Via code
ChildSpawner spawner = gameObject.AddComponent<ChildSpawner>();
spawner._prefabs = new[] { analyticsPrefab };
spawner._developmentOnlyPrefabs = new[] { debugMenuPrefab };
spawner._spawnMethod = ChildSpawnMethod.Awake;
spawner._dontDestroyOnLoad = true;
```

### Deduplication Behavior

ChildSpawner prevents duplicate instantiation:

A prefab callback that disables and re-enables the same spawner during instantiation
does not start another spawning pass. Later lifecycle events still recreate destroyed
children. This guard applies to each spawner. A callback that enables another spawner
before the first child is registered can still create two persistent children. Both
remain tracked: destroying either child does not allow another copy while the other
survives. Once all tracked children are destroyed, a later lifecycle event can respawn.

```csharp
// Spawns DebugCanvas once
ChildSpawner spawner1 = obj1.AddComponent<ChildSpawner>();
spawner1._prefabs = new[] { debugCanvasPrefab };

// This will NOT spawn a second DebugCanvas (detects existing instance)
ChildSpawner spawner2 = obj2.AddComponent<ChildSpawner>();
spawner2._prefabs = new[] { debugCanvasPrefab };
```

Deduplication uses the prefab object reference and its live spawned instances. Persistent instances are shared across spawners; ordinary children are tracked by their own spawner. Repeated prefab entries in one nonpersistent group intentionally create multiple children; later lifecycle events wait until every instance is destroyed. A disabled or reparented child still counts as alive. After every tracked instance of a prefab is destroyed, the next configured spawn event can create it again. Destroying the spawner alone does not forget a surviving persistent child.

### Spawn Methods

- **Awake**: Spawns before anything else (use for foundational systems)
- **OnEnable**: Spawns when a component is enabled (use for dynamic spawning)
- **Start**: Spawns after all Awake calls (use when dependencies are needed)

### DontDestroyOnLoad

When enabled:

- Spawned objects persist across scene loads
- Deduplication works across scene transitions
- Objects aren't destroyed when loading new scenes

Typical use case:

```text
Scene 1: ChildSpawner spawns AnalyticsManager with DontDestroyOnLoad
Scene 2 loads: Same ChildSpawner detects existing AnalyticsManager, doesn't spawn duplicate
```

---

<a id="collisionproxy"></a>

## CollisionProxy

**What it does:** Exposes Unity's 2D collision callbacks as C# events, enabling composition-based collision handling without inheriting from MonoBehaviour.

**Problem it solves:** To receive collision events in Unity, you traditionally override `OnCollisionEnter2D` etc. in a MonoBehaviour subclass. CollisionProxy lets you subscribe to events instead, supporting multiple listeners and decoupled architectures.

### When to Use

✅ **Use for:**

- Composition over inheritance designs
- Multiple systems reacting to the same collision
- Decoupling collision logic from GameObject code
- Testing collision responses
- Dynamic behavior attachment/detachment

❌ **Don't use for:**

- Simple single-handler cases (override is fine)
- 3D collisions (only supports 2D)
- High-frequency collisions (event overhead)

### How to Use

1. Add `CollisionProxy` to GameObject with Collider2D
2. Subscribe to events from other scripts

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

CollisionProxy proxy = gameObject.AddComponent<CollisionProxy>();

// Subscribe to enter event
proxy.OnCollisionEnter += HandleCollision;
proxy.OnTriggerEnter += HandleTrigger;

void HandleCollision(Collision2D collision)
{
    Debug.Log($"Hit {collision.gameObject.name}");
}

void HandleTrigger(Collider2D other)
{
    Debug.Log($"Triggered by {other.gameObject.name}");
}

// Cleanup
void OnDestroy()
{
    proxy.OnCollisionEnter -= HandleCollision;
    proxy.OnTriggerEnter -= HandleTrigger;
}
```

### Available Events

**Collision events** (Collision2D parameter):

- `OnCollisionEnter`
- `OnCollisionStay`
- `OnCollisionExit`

**Trigger events** (Collider2D parameter):

- `OnTriggerEnter`
- `OnTriggerStay`
- `OnTriggerExit`

### Multiple Subscribers Example

```csharp
// Health system subscribes
healthSystem.OnDamageTaken += proxy.OnCollisionEnter;

// Sound system subscribes to same event
soundSystem.PlayImpactSound += proxy.OnCollisionEnter;

// Analytics subscribes
analytics.TrackCollision += proxy.OnCollisionEnter;

// All three systems react to the same collision independently
```

---

<a id="circlelinerenderer"></a>

## CircleLineRenderer

**What it does:** Visualizes CircleCollider2D with a dynamically drawn circle using LineRenderer, with randomized appearance for visual variety.

**Problem it solves:** Seeing collision bounds at runtime for debugging, or creating dynamic range indicators (ability ranges, explosion radii) without pre-made sprites.

### When to Use

✅ **Use for:**

- Debug visualization of collision bounds
- Dynamic range indicators (attack range, detection radius)
- Area-of-effect visualization
- Circular UI elements
- Animated selection rings

❌ **Don't use for:**

- Production graphics (performance overhead)
- Static circles (use a sprite)
- Thousands of circles (expensive)

### How to Use

1. Add `CircleLineRenderer` to GameObject with `CircleCollider2D`
2. Component automatically:
   - Adds LineRenderer if not present
   - Syncs circle size to collider radius
   - Randomizes line width for visual variety

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

CircleLineRenderer circleVis = gameObject.AddComponent<CircleLineRenderer>();
circleVis.color = Color.red;
circleVis.minLineWidth = 0.05f;
circleVis.maxLineWidth = 0.15f;
circleVis.updateRateSeconds = 0.5f; // Refresh twice per second
```

### Configuration

- **minLineWidth / maxLineWidth**: Random line thickness range
- **numSegments**: Circle smoothness (more segments = smoother, more expensive)
- **baseSegments**: Minimum segments (scaled by radius)
- **updateRateSeconds**: How often to randomize appearance
- **color**: Line color

### Update Rate

Lower values = more frequent randomization = more visual variety but higher CPU cost

```text
0.1f = Very active (10 updates/sec)
0.5f = Moderate (2 updates/sec)
2.0f = Subtle (0.5 updates/sec)
```

---

<a id="matchtransform"></a>

## MatchTransform

**What it does:** Makes one transform follow another with configurable update timing and offset.

**Problem it solves:** Following transforms (UI name plates, camera targets, position constraints) usually require custom scripts. MatchTransform handles it declaratively.

### When to Use

✅ **Use for:**

- UI name plates following 3D objects
- Camera targets
- Object attachments (weapon to hand)
- Position constraints
- Simple parent-child alternatives

❌ **Don't use for:**

- Smooth following (use Vector3.Lerp in Update)
- Physics-based following (use joints/springs)
- Complex multi-axis constraints (use Unity Constraints)

### How to Use

```csharp
using WallstopStudios.UnityHelpers.Utils;

MatchTransform matcher = uiPlate.AddComponent<MatchTransform>();
matcher.toMatch = enemyTransform;
matcher.localOffset = new Vector3(0, 2, 0); // 2 units above target
matcher.mode = MatchTransform.Mode.LateUpdate; // Update after camera
```

### Update Modes

- **Update**: Standard update timing (most common)
- **FixedUpdate**: For physics-synced following
- **LateUpdate**: After all Updates (best for camera followers)
- **Awake**: Set once at startup, then never update
- **Start**: Set once after Awake, then never update

### Local Offset

```csharp
// Offset is added to target position
matcher.localOffset = new Vector3(1, 0, 0); // 1 unit to the right
```

### Self-Matching

If `toMatch` is the same GameObject, applies offset once then disables:

```csharp
matcher.toMatch = transform; // Self-reference
matcher.localOffset = new Vector3(5, 0, 0);
// GameObject moves 5 units right once, then MatchTransform disables itself
```

---

<a id="spriterenderersyncer"></a>
<a id="spriterenderersync"></a>

## SpriteRendererSync

**What it does:** Mirrors one SpriteRenderer's properties (sprite, color, material, sorting) to another, with selective property matching.

**Problem it solves:** Creating shadow sprites, duplicate renderers for effects, or layered rendering often requires manually keeping multiple SpriteRenderers in sync.

### When to Use

✅ **Use for:**

- Shadow sprites (black silhouette following character)
- Duplicate renderers for effects (outlines, glows)
- Mirrored sprites (reflection effects)
- Synchronized sprite swapping
- VFX layers

❌ **Don't use for:**

- Single sprite rendering
- Particle effects (use ParticleSystem)
- Complex multi-layer rendering (use LayeredImage for UI)

### How to Use

```csharp
using WallstopStudios.UnityHelpers.Utils;

// On the "follower" sprite renderer
SpriteRendererSync syncer = shadowRenderer.AddComponent<SpriteRendererSync>();
syncer.toMatch = characterRenderer;
syncer.matchColor = false; // Don't copy color (shadow should be black)
syncer.matchMaterial = true;
syncer.matchSortingLayer = true;
syncer.matchOrderInLayer = true;
```

### Configuration Options

**What to sync:**

- `matchColor`: Copy color tint
- `matchMaterial`: Copy material
- `matchSortingLayer`: Copy sorting layer
- `matchOrderInLayer`: Copy order in layer
- Sprite, flipX, flipY are always copied

**Dynamic source:**

```csharp
// Change what to match at runtime
syncer.DynamicToMatch = () => GetCurrentWeaponRenderer();
```

**Sorting override:**

```csharp
// Override order in layer dynamically
syncer.DynamicSortingOrderOverride = () => characterRenderer.sortingOrder - 1; // Always behind
```

### Update Timing

Syncs in `LateUpdate()` to ensure source renderer has updated first.

### Example: Shadow Effect

```csharp
// Create shadow GameObject
GameObject shadow = new GameObject("Shadow");
shadow.transform.parent = character.transform;
shadow.transform.localPosition = new Vector3(0.2f, -0.2f, 0); // Offset

SpriteRenderer shadowRenderer = shadow.AddComponent<SpriteRenderer>();
SpriteRendererSync syncer = shadow.AddComponent<SpriteRendererSync>();

syncer.toMatch = character.GetComponent<SpriteRenderer>();
syncer.matchColor = false;
shadowRenderer.color = new Color(0, 0, 0, 0.5f); // Semi-transparent black
```

---

<a id="spriterenderermetadata"></a>

## SpriteRendererMetadata

**What it does:** Stack-based color and material management for SpriteRenderers, allowing multiple systems to modify visuals with automatic priority handling and restoration.

**Problem it solves:** When multiple systems want to modify a sprite's color (damage flash, power-up glow, status effect) simultaneously, manually coordinating who "owns" the color is error-prone. This provides push/pop semantics with component-based ownership.

### When to Use

✅ **Use for:**

- Damage flashes (red tint on hit)
- Status effects (poison = green, frozen = blue)
- Power-up visuals (glow effects)
- Multiple overlapping visual modifiers
- Temporary material swaps

❌ **Don't use for:**

- Single, exclusive color changes (just set color directly)
- Animations (use Animator)
- Permanent changes (just set the property)

### How to Use

```csharp
using WallstopStudios.UnityHelpers.Utils;

SpriteRenderer renderer = GetComponent<SpriteRenderer>();
SpriteRendererMetadata metadata = renderer.GetComponent<SpriteRendererMetadata>();
if (metadata == null)
    metadata = renderer.gameObject.AddComponent<SpriteRendererMetadata>();

// Component A pushes red color
metadata.PushColor(this, Color.red);

// Component B pushes blue color (takes precedence)
metadata.PushColor(otherComponent, Color.blue);
// Renderer is now blue

// Component B pops its color
metadata.PopColor(otherComponent);
// Renderer reverts to red (Component A's color)

// Component A pops its color
metadata.PopColor(this);
// Renderer reverts to original color
```

### Stack Operations

A push puts an owner's color on top. A pop removes that owner's color at any depth.
`PushBackColor` moves the owner behind every other claim. Moving the top owner to the back
reveals the next color, if there is one.

```csharp
metadata.PushColor(this, Color.red);
metadata.PushColor(otherComponent, Color.blue);
metadata.PushBackColor(otherComponent, Color.yellow); // Red shows again
metadata.PopColor(otherComponent);                   // Red stays visible
metadata.PopColor(this);                             // Original color
```

### Component Ownership

Each component can own one color and one material. A damage flash can end even while another effect covers it.

```csharp
public class DamageFlash : MonoBehaviour
{
    [SerializeField]
    private SpriteRendererMetadata metadata;

    private void OnDamage()
    {
        metadata.PushColor(this, Color.red);
        Invoke(nameof(RemoveFlash), 0.1f);
    }

    private void RemoveFlash()
    {
        metadata.PopColor(this); // Remove this flash even if another color is on top
    }
}
```

### Material Stacking

`PopMaterial` also removes a claim at any depth. Effects owned by other components keep their order.

```csharp
metadata.PushMaterial(this, glowMaterial);
// ... later
metadata.PopMaterial(this);
```

Keep the source material you pass to `PushMaterial` or `PushBackMaterial` alive while it is in use.
`SpriteRendererMetadata` owns its copies and destroys them when no claim needs them. Leave those
copies to the metadata, including the initial one it releases when you destroy the component.
When another material stays on top, `PushBackMaterial` returns the source. The queued material
gets a copy when it becomes visible. Moving the top owner to the back reveals the next material
if another owner has a claim.

### Reusing a sprite

Disabling the metadata or its GameObject restores the original color and material. Enabling it
restores the highest priority claim whose owner still exists. A claim with a missing or destroyed owner expires on restore.
A disabled owner still exists, so pop its claim when its effect ends. You can pop a claim even while
the sprite is inactive.

If you remove the renderer, you can still pop claims and release material copies. Add a replacement
renderer and call `metadata.AssignSiblingComponents()` before pushing another effect. This extension
is in `WallstopStudios.UnityHelpers.Core.Attributes`. Rebinding keeps the original color and material
that the metadata recorded on the first renderer.

For example, if a damage flash covers a blue shield and the flash owner disappears while the sprite
is inactive, the shield shows again on reuse. Pop the shield too if the next use should start clean.

### Original State

```csharp
Color original = metadata.OriginalColor;     // Color before any modifications
Color current = metadata.CurrentColor;       // Current top-of-stack color

Material originalMat = metadata.OriginalMaterial;
Material currentMat = metadata.CurrentMaterial;
```

### Important Notes

- Add the `SpriteRenderer` first. The metadata records the original color and material in `Awake()` or on the first accepted push, whichever comes first. Read the original values after that point.
- Pushing again for the same owner replaces its previous claim.
- `TryGetColor` and `TryGetMaterial` look up the exact owner reference. Passing `null` finds only an unowned claim, even when a destroyed owner still has a claim.
- The editor releases pending pre-activation effects when play ends. Loading another scene keeps live claims on persistent sprites.
- Reloading scripts clears the runtime stacks and releases their material copies. Once cleanup starts, pushes are ignored until the new scripts load. Reapply effects after the reload.
- With empty stacks, the original and current properties read the assigned renderer's color and shared material without creating copies. If no renderer is assigned, they return the default color and a null material.
- A forced push while disabled lasts until you enable the metadata again. This includes forced pushes before `Awake` and from another component's `OnDisable` as the sprite deactivates.
- If you discard a sprite before its first activation, a later cleanup pass releases the material copies. A replacement metadata component on the same GameObject restores the original values before recording its own.
- A push from another component's `OnEnable` takes effect immediately when the metadata is active, even if its own `OnEnable` has yet to run. You can pass `metadata.CurrentMaterial` directly to `PushMaterial` or `PushBackMaterial` to keep a temporary copy for the new owner.
- If that sibling disables the metadata again before its own enable callback, Unity can skip both callbacks on the metadata. Initial setup suspends the claims in `Awake`. During reuse, the next cleanup pass for this sprite suspends them. The sprite can still draw the effect before that pass. Pop the effect explicitly if it must end immediately.
- Pop effects that end while the sprite is visible. The metadata checks for destroyed owners on stack changes and restoration.

---

<a id="centerpointoffset"></a>

## CenterPointOffset

**What it does:** Defines a logical center point for a GameObject that's separate from the transform pivot, scaled by the object's local scale.

**Problem it solves:** Sprites with off-center pivots (for animation reasons) need a separate "logical center" for gameplay (rotation point, targeting reticle, etc.). This provides that without changing the transform pivot.

### When to Use

✅ **Use for:**

- Sprites with off-center pivots that need gameplay center
- Rotation pivots different from visual pivot
- Targeting reticles
- AI targeting points
- Center-of-mass definitions

❌ **Don't use for:**

- Centered sprites (just use transform.position)
- Complex multi-point definitions
- Physics center of mass (use Rigidbody2D.centerOfMass)

### How to Use

```csharp
using WallstopStudios.UnityHelpers.Utils;

CenterPointOffset centerDef = gameObject.AddComponent<CenterPointOffset>();
centerDef.offset = new Vector2(0, 0.5f); // Center is 0.5 units above transform
centerDef.spriteUsesOffset = true; // Flag for sprite-specific logic

// Get world-space center point
Vector2 centerInWorld = centerDef.CenterPoint;

// Use for targeting
targetingSystem.AimAt(centerDef.CenterPoint);
```

### Offset Scaling

Offset is multiplied by `transform.localScale`:

```text
transform.position = (0, 0)
offset = (1, 0)
transform.localScale = (2, 2, 2)

CenterPoint = (0, 0) + (1, 0) * (2, 2) = (2, 0)
```

This ensures the center point scales with the object.

### Sprite Flag

`spriteUsesOffset` is a boolean flag you can check in other systems:

```csharp
if (center.spriteUsesOffset)
{
    // Apply sprite-specific logic
}
```

---

<a id="animatorenumstatemachine"></a>

## AnimatorEnumStateMachine

**What it does:** Type-safe, enum-based Animator state control. Maps enum values to Animator boolean parameters for exclusive state control.

**Problem it solves:** Setting Animator bools with magic strings (`animator.SetBool("IsJumping", true)`) is error-prone and hard to refactor. This provides compile-time safety and automatic cleanup of previous states.

### When to Use

✅ **Use for:**

- Complex state machines (player states, enemy AI)
- Type-safe animation control
- State pattern implementations
- Refactor-friendly animation code

❌ **Don't use for:**

- Simple trigger-based animations (use animator.SetTrigger)
- Float/int parameters (only supports bools)
- Blend trees (use animator.SetFloat)

### How to Use

**1. Define an enum matching your Animator parameters:**

<!-- doc-sample: compiles -->

```csharp
public enum PlayerState
{
    Idle,    // Maps to Animator bool "Idle"
    Running, // Maps to Animator bool "Running"
    Jumping, // Maps to Animator bool "Jumping"
    Falling  // Maps to Animator bool "Falling"
}
```

**2. Create the state machine:**

```csharp
using WallstopStudios.UnityHelpers.Utils;

Animator animator = GetComponent<Animator>();
AnimatorEnumStateMachine<PlayerState> stateMachine;

void Awake()
{
    stateMachine = new AnimatorEnumStateMachine<PlayerState>(animator, PlayerState.Idle);
}
```

**3. Set state:**

```csharp
void Jump()
{
    stateMachine.Value = PlayerState.Jumping;
    // Automatically sets Animator bools:
    //   Idle = false
    //   Running = false
    //   Jumping = true
    //   Falling = false
}
```

### Automatic State Management

Setting `stateMachine.Value` automatically:

1. Sets ALL enum-named bools to `false`
2. Sets ONLY the matching bool to `true`

This ensures exclusive state control (only one state active).

### Animator Setup

Your Animator needs bool parameters matching enum names:

```text
Animator parameters:
- Idle (bool)
- Running (bool)
- Jumping (bool)
- Falling (bool)

Transitions:
- Any State → Idle: Idle == true
- Any State → Running: Running == true
- Any State → Jumping: Jumping == true
- Any State → Falling: Falling == true
```

### Serialization

`AnimatorEnumStateMachine<T>` is serializable for debugging in Inspector.

---

<a id="coroutinehandler"></a>

## CoroutineHandler

**What it does:** Singleton MonoBehaviour that provides a global coroutine host for non-MonoBehaviour classes.

**Problem it solves:** Coroutines require a MonoBehaviour to start. Static classes, plain C# objects, and ScriptableObjects can't start coroutines directly.

### When to Use

✅ **Use for:**

- Starting coroutines from static utility classes
- Coroutines in plain C# objects
- ScriptableObjects that need coroutines
- Global/scene-independent coroutines

❌ **Don't use for:**

- MonoBehaviours (just use StartCoroutine)
- Short-lived coroutines (might outlive the object)
- Frame-perfect timing (singleton has overhead)

### How to Use

```csharp
using WallstopStudios.UnityHelpers.Utils;

// From anywhere
CoroutineHandler.Instance.StartCoroutine(MyCoroutine());

IEnumerator MyCoroutine()
{
    yield return new WaitForSeconds(1f);
    Debug.Log("Done!");
}
```

### Lifetime

CoroutineHandler persists across scene loads (`DontDestroyOnLoad`), so coroutines survive scene transitions.

### Stopping Coroutines

```csharp
Coroutine routine = CoroutineHandler.Instance.StartCoroutine(MyCoroutine());
// ... later
CoroutineHandler.Instance.StopCoroutine(routine);
```

---

<a id="starttracker"></a>

## StartTracker

**What it does:** Simple component that tracks whether `MonoBehaviour.Start()` has been called.

**Problem it solves:** Sometimes you need to know if initialization (Start) has completed, especially in the editor or during complex initialization orders.

### When to Use

✅ **Use for:**

- Initialization order checking
- Conditional setup logic
- Editor tools validating scene state
- Testing initialization

❌ **Don't use for:**

- Production gameplay logic (architectural smell)
- Most scenarios (rethink if you need this)

### How to Use

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Add to GameObject
StartTracker tracker = gameObject.AddComponent<StartTracker>();

// Later, check if Start has been called
if (tracker.Started)
{
    // Initialization complete
}
```

---

<a id="matchcollidertosprite"></a>

## MatchColliderToSprite

Automatically syncs a `PolygonCollider2D` to the current sprite. By default it copies Unity's
physics shape, including any authored outline and any padding introduced by Unity's shape generator.
Enable **Trace Exactly** (`traceExactly`) to trace opaque art instead.

Leave the collider enabled when changing sprites. Disabling it can cause extra exit and enter
events for objects that stay in contact.

| Generated shape (default)                                                               | Exact art selected                                                       |
| --------------------------------------------------------------------------------------- | ------------------------------------------------------------------------ |
| ![Generated sprite collider mode](../../images/inspector/sprite-collider-generated.png) | ![Exact sprite art mode](../../images/inspector/sprite-collider-art.png) |

Choose according to what the opaque region means: for a prop, the opaque region is the thing and
the generated shape can be appropriate. For a collision map or mask, growing the opaque region
changes which space is available or which region a query answers for; choose exact tracing when
that growth is wrong. The component never infers this choice.

`alphaThreshold` selects the minimum opaque alpha byte (default 1). Alpha zero always stays
transparent, including with a threshold of zero. `minimumTracedArea` drops contours smaller than
the given area in traced pixels, for both islands and holes; the default zero preserves everything.
For example, 7 removes one-to-six-pixel specks and holes. Filtering intentionally changes the art.
Changes to these settings rebuild the collider even when the sprite stays the same.

Exact tracing follows pixel corners, merges straight runs, preserves holes, and joins diagonal
opaque pixels as one region. Contours can share a pixel corner; this does not add a band of area.
Points use the sprite's pivot and pixels per unit. Like the generated mode, this represents the
sprite's local geometry, without applying `SpriteRenderer.flipX`/`flipY`, Image layout, or tiled/sliced
renderer sizing. Apply the required transformation separately for those presentations.

In the Editor, PNG sprites are decoded directly from their source file without changing import
settings. This uses original source pixels even with Read/Write disabled, texture compression,
import downscaling, or atlas packing. A separate scale on each axis maps source pixels back into
sprite-local units; the area threshold therefore counts original source pixels. A source rectangle
that does not align with integer pixel corners fails explicitly instead of being resampled.

At runtime (and for non-PNG Editor sprites), the reader requires a readable, unpacked texture and
uses its imported pixel grid. To use unreadable or packed sprites in a player, generate the collider
in the Editor and disable the component before building. Disabled components preserve baked
colliders on startup. A failed exact read preserves the existing collider and logs a warning; it
does not silently substitute a generated shape. It retries when the sprite/settings change or
`RebuildCollider()` is called explicitly. For animated sprites, enable Read/Write and keep them unpacked,
or bake and manage the shapes yourself. Exact tracing allocates while rebuilding; unchanged frames
reuse the collider.

**In the Editor:** `OnValidate()` resolves only this component's references, including in Editor
Play Mode. It does not write the collider, so repeated validation during Undo/Redo cannot overwrite
the restored polygon. Inspector edits and the match button rebuild immediately, recording both the
component and the selected collider for Undo and prefab overrides. Regenerating geometry from editor
scripts requires calling the synchronous `RebuildCollider()` command. Raw `SerializedObject` edits
leave geometry unchanged until that command is called; record Undo for both objects before
rebuilding from your own tool. `Awake` and `Update` use the explicit command automatically. In
players, `OnValidate()` is an alias for rebuilding.

The reader and boundary tracer are also independent APIs:

```csharp
using System.Collections.Generic;
using UnityEngine;
using WallstopStudios.UnityHelpers.Utils;

public static class SpriteArtExample
{
    public static bool TryBuild(Sprite sprite, out List<Vector2[]> paths)
    {
        paths = null;
        return SpriteMaskReader.TryRead(sprite, out SpriteAlphaMask mask, out string error)
            && SpriteBoundaryTracer.TryTrace(mask, out paths, minimumArea: 7);
    }
}
```

`SpriteAlphaMask` exposes a bottom-left-first row-major boolean array, width, height, pivot in mask
pixels, and local units per pixel. Construct one yourself to trace a procedural mask without a
sprite. The tracer returns counterclockwise outer contours and clockwise holes; invalid dimensions,
nonfinite coordinates, or invalid area thresholds return `false` with no paths. Pixel scales must
be positive; tracing also fails if float precision collapses adjacent corners. Pixel storage is
caller-owned; do not mutate it concurrently with tracing.

**See:** [Editor Tools Guide - MatchColliderToSprite](../editor-tools/editor-tools-guide.md#matchcollidertosprite-editor)

---

<a id="polygoncollider2doptimizer"></a>

## PolygonCollider2DOptimizer

Reduces PolygonCollider2D point count using Douglas-Peucker simplification.

**See:** [Editor Tools Guide - PolygonCollider2DOptimizer](../editor-tools/editor-tools-guide.md#polygoncollider2doptimizer-editor)

---

## Best Practices

### General

- **One utility per GameObject**: Don't stack unrelated utilities on the same GameObject
- **Configure in Awake/Start**: Set properties before first Update
- **Remove when done**: Disable/destroy utilities that are no longer needed
- **Test in builds**: Some utilities behave differently in editor vs. builds (ChildSpawner)

### Performance

- **CircleLineRenderer**: Use sparingly, each instance updates line vertices
- **SpriteRendererSync**: Updates every LateUpdate, don't use for hundreds of sprites
- **MatchTransform**: Choose an appropriate update mode (FixedUpdate for physics, LateUpdate for camera)

### Architecture

- **CollisionProxy**: Great for composition, but don't overuse events everywhere
- **SpriteRendererMetadata**: Document ownership in team code (who can push/pop)
- **AnimatorEnumStateMachine**: Keep enum names matching Animator parameters

---

## Related Documentation

- [Math & Extensions](../utilities/math-and-extensions.md) - Extension methods used by utilities
- [Editor Tools Guide](../editor-tools/editor-tools-guide.md) - Editor components
- [Helpers Guide](../utilities/helper-utilities.md) - Non-component helper classes
