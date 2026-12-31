# Effects, Attributes, and Tags: Deep Dive

## TL;DR: What Problem This Solves

- **⭐ Build buff/debuff systems without writing custom code for every effect.**
- Data‑driven ScriptableObjects: designers create 100s of effects, programmers build the system once.
- **Reduces boilerplate with data-driven effect definitions; designers can iterate without code changes.**
- **Note:** Attributes are optional - use the system purely for tag-based state management and timed cosmetic effects.

### Data-Driven Effect Authoring

**The Problem - Hardcoded Effects:**

<!-- doc-sample: compiles -->

```csharp
public sealed class PlayerStats : MonoBehaviour { public float speed = 5f; }

// Every buff needs its own custom MonoBehaviour:

public class HasteEffect : MonoBehaviour
{
    private float duration = 5f;
    private float originalSpeed;
    private PlayerStats player;

    void Start()
    {
        player = GetComponent<PlayerStats>();
        originalSpeed = player.speed;
        player.speed *= 1.5f;  // Apply speed boost
    }

    void Update()
    {
        duration -= Time.deltaTime;
        if (duration <= 0)
        {
            player.speed = originalSpeed;  // Restore
            Destroy(this);
        }
    }
}

// 20 effects × 50 lines each = 1000 lines of repetitive code
// Designers can't create effects without programmer
```

**The Solution - Data-Driven:**

```csharp
// Programmers build system once (Unity Helpers provides this):
// - AttributesComponent base class
// - EffectHandler manages application/removal
// - ScriptableObject authoring

// Designers create effects in Editor (NO CODE):
// 1. Right-click → Create → Attribute Effect
// 2. Name: "Haste"
// 3. Add modification: Speed × 1.5
// 4. Duration: 5 seconds
// 5. Done!

// Apply at runtime (one line):
target.ApplyEffect(hasteEffect);
```

**Designer Workflow:**

1. Create the effect asset in the editor (no code)
2. Test in-game immediately
3. Tweak values and iterate freely
4. Create variations (Haste II, Haste III) by duplicating assets

**Impact:**

- **Reduced boilerplate**: Centralizes effect logic in a reusable system
- **Designer workflow**: Create and modify effects without code changes
- **Faster iteration**: Adjust values without recompiling
- **Maintainability**: All effects in one system vs. scattered scripts

Data‑driven gameplay effects that modify stats, apply tags, and drive cosmetic presentation.

This guide explains the concepts, how they work together, authoring patterns, recipes, best practices, and FAQs.

### Visual Reference

![Effects Pipeline](../../images/effects/effects-pipeline.svg)

![Attribute Resolution](../../images/effects/attribute-resolution.svg)

## Concepts

- `Attribute`: A dynamic numeric value with a base and a calculated current value. Current value applies all active modifications.
- `AttributeModification`: Declarative change to an `Attribute`. Actions: Addition, Multiplication, Override. Applied in that order. When several overrides are active, the one that was applied last wins.
- `AttributeEffect`: ScriptableObject asset bundling modifications, tags, cosmetic data, duration policy, periodic tick schedules, and optional runtime behaviours.
- `EffectHandle`: Opaque identifier for a specific application instance (for Duration/Infinite effects). Used to remove one stack.
- `AttributesComponent`: Base MonoBehaviour exposing modifiable `Attribute` fields (e.g., Health, Speed) on your character.
- `EffectHandler`: Component that applies/removes effects, tracks durations, forwards modifications to `AttributesComponent`, applies tags and cosmetics.
- `TagHandler`: Counts and queries string tags for gating gameplay (e.g., "Stunned"). Removes tags only when all sources are gone.
- `CosmeticEffectData`: Prefab‑like container with `CosmeticEffectComponent` behaviours; reused or instanced per effect application.

## How It Works

1. You author an `AttributeEffect` with modifications, tags, cosmetics, and duration.
2. You apply it to a GameObject: `EffectHandle? handle = target.ApplyEffect(effect);`
3. `EffectHandler` will:
   - Create an `EffectHandle` (for Duration/Infinite) and track expiration
   - Apply tags via `TagHandler` (counted; multiple sources safe)
   - Apply cosmetic behaviours (`CosmeticEffectData`)
   - Forward `AttributeModification`s to all `AttributesComponent`s on the GameObject
4. On removal (manual or expiration), all of the above are cleanly reversed.

Instant effects modify base values permanently and return `null` instead of a handle.

## Runtime effects and handles

For a timed hold such as a stun, use one definition and choose the duration at each application.
An existing `AttributeEffect` asset works. If the definition comes from code or loaded data,
an `EffectHandler` can own it for you. Create it once, after the owner has reached `Awake` in play mode.

```csharp
AttributeEffect stun = owner.CreateTransientEffect(
    "Stun",
    ModifierDurationType.Duration,
    new[] { "Stunned" },
    EffectStackingMode.Stack,
    duration: 3f
);

// One target, one definition, two independent timers.
if (target.TryApplyEffect(stun, 1f, out EffectHandle brief)
    && target.TryApplyEffect(stun, 5f, out EffectHandle longer))
{
    brief.Remove();
    // The five-second hold still owns its tag. The default remains three seconds.
    Debug.Assert(longer.IsActive);
}
```

Call these APIs on the main thread. `target` can be an `EffectHandler`, a `GameObject` or a component.
The extensions find or add the handler. For a runtime definition the target handler must also have
reached `Awake`. The factory copies the tag sequence, including duplicate counts. It returns `null`
for an unavailable owner, a blank name, unknown duration or stacking modes, a negative stack cap,
or a negative or nonfinite duration. Use zero for an unlimited stack cap.

Each factory call creates one hidden, unsaved `AttributeEffect`. Keep it and reuse it on any number
of targets. Destroying the owner removes its remaining applications on every target before releasing
the definition. Destroying a target first removes only that target's applications. Disabling a handler
does not destroy it. Leave destruction of these definitions to their owner. Authored assets keep
their usual lifetime, and instant changes remain permanent.

### Which applications return a handle?

| Result                               | `TryApplyEffect` | Output handle        | `ApplyEffect` |
| ------------------------------------ | ---------------- | -------------------- | ------------- |
| Accepted duration or infinite effect | `true`           | New or reused handle | Same handle   |
| Accepted instant effect              | `true`           | `default`            | `null`        |
| Refused request                      | `false`          | `default`            | `null`        |

Examples of refusal include a missing target or effect, a retiring handler or definition, and a
stack eviction that cannot make room. The overloads taking seconds require a `Duration` effect and
finite, nonnegative seconds. Zero expires on the next expiration pass. A callback can remove an
accepted application before the call returns. Use `handle.IsActive` or `handler.IsHandleActive(handle)`
for that exact application. `handler.IsEffectActive(effect)` checks the whole definition.

Keep a handle to call `Remove()` or `Dispose()` later. Copies, including handles obtained from
queries, all release the same application on its original target. Subsequent releases, releases
after expiry or target destruction, and releasing a default handle are safe. Removal callbacks
can still throw after cleanup. For a scoped hold, use `using` so the hold ends even on early return.

```csharp
if (target.TryApplyEffect(stun, 2f, out EffectHandle hold))
{
    using (hold)
    {
        PerformInterruptedAction();
    }
}
```

If you already use `ApplyEffect`, `using EffectHandle? hold = target.ApplyEffect(stun);` also releases
the handle on scope exit. Keep the nullable marker for the existing return type.

Only handles issued by an `EffectHandler` support self-removal. A direct attribute operation such
as `EffectHandle change = stat.Add(3f);` also returns a handle. Its `IsActive` is always false and
disposing it leaves the change in place. Call `stat.RemoveAttributeModification(change)` to undo it.

Use `Stack` for independent holds. `Ignore` and `Refresh` return the existing handle, so releasing
either copy ends it for all callers. `Ignore` leaves its timer alone. `Refresh` replaces the timer
only if `resetDurationOnReapplication` is enabled. In that case an application with seconds uses
the new value and one without seconds uses the existing definition's duration. `RefreshEffect`
restarts the last accepted override, or reads the current authored duration for an application
without an override. A shared custom stack key can reuse a handle from another definition. That
handle keeps its original definition and owner. `Replace` ends the prior applications first.
If a removal callback leaves a new application in that group, the outer replacement is refused.
An application in a different group does not interrupt the replacement.
If a removal callback changes the incoming definition to `Instant` during replacement or
stack eviction, eviction stops immediately. The request creates no handle and makes no
permanent changes. A later direct application uses the new instant definition.

You can apply an authored effect before the target's first `Awake`. Its changes take effect
immediately. Instant changes, tracked applications and refreshes include stat components
attached before the modifier phase starts, even from a behavior, tag or cosmetic callback.
Transient definitions require an awakened owner and target.

For synchronous cleanup, call `handler.RemoveAllEffects()` before destroying the handler or
target. Unity can skip `OnDestroy` if the object has never been active. Copies of a handle
become inactive when the handler is destroyed. The package then releases the old grants,
pooled tag lists and behavior clones even if the target never activates. This also covers
direct calls to `ForceApplyTags` and `ForceApplyAttributeModifications` with a handle.
A surviving component keeps its own contributions to a shared stat.

Each update polls up to 64 pending handlers, tag owners and stat components in total.
Activation can trigger additional cleanup. Removal callbacks run only while the original
GameObject survives. If you replace both handlers, cleanup still uses that GameObject and
leaves the new handler's tags intact.

If a clone's activation callback ends the hold, the handler discards the unfinished clone.
Behavior callbacks begin after all behavior clones are ready. Shared cosmetics receive removal
callbacks for the templates that started, even if a callback edits the definition.

### Removing a batch of effects

Use `target.RemoveEffects(selection)` to remove just the handles in a `List<EffectHandle>`
that belong to one target. The method leaves the list intact. A callback can clear the list
or add another handle without changing which applications this call visits.

When one system owns effects on several targets, use `EffectHandle.RemoveAllAndClear`
(unreleased). For example, an aura can release its own stacks when it ends and leave
another aura's stacks in place. Use a duration or infinite effect with `Stack` for this pattern.

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Tags;

public sealed class AuraGrants
{
    private readonly List<EffectHandle> _grants = new();

    public void Grant(EffectHandler target, AttributeEffect aura)
    {
        if (target != null && target.TryApplyEffect(aura, out EffectHandle grant) && grant.IsActive)
        {
            _grants.Add(grant);
        }
    }

    public void End()
    {
        EffectHandle.RemoveAllAndClear(_grants);
    }
}
```

If you keep one handle per key in a `Dictionary<TKey, EffectHandle>`, pass the dictionary to
`EffectHandle.RemoveAllAndClear` directly. Each handle identifies its own target. The method clears
the collection before any callbacks run, so a callback can record a new grant under the same key.
Leave the collection as it is after the call to keep those new grants.

Unity can remove an inactive handler before its first `Awake` without calling `OnDestroy`.
An owned batch releases that handler's pending grants immediately. A surviving target receives
its removal callbacks. Calling `Remove()` or `Dispose()` on an individual handle still skips
a destroyed handler.

Run either batch operation on the main thread. Both skip expired and repeated handles. If a
callback throws, the operation finishes the original selection and rethrows the first exception.
After visiting the selection, the handler tries to report the other failures in callback order
when the build and logging filters allow errors. This includes failures from the same handle.
Even if formatting an exception or writing a log fails, cleanup continues.

### Stats initialized after application

Suppose a shield grants 7 health and 5 armor. The health field starts at 100 and the armor
field is null when you apply the shield. Health rises to 107. If you later set armor to 50,
refreshing the shield leaves armor at 50. To collect the missing bonus, call the method
on the main thread, on the component that received the health bonus.

```csharp
stats.armor = new WallstopStudios.UnityHelpers.Tags.Attribute(50f);
int applied = stats.ApplyMissingAttributeModifications(handle);
```

The call returns 1. Health stays at 107, armor rises to 55 and the timer keeps its deadline.
Calling again returns 0. When the shield expires, the original stats return to 100 and 50.

The component uses the modifiers it captured at the first grant. Each modifier can apply once,
even if several target the same stat. Editing the definition or replacing a field that already
received a bonus does not transfer that bonus. If a subscriber throws, the exception reaches
the caller and a retry skips the bonuses that already took effect. Removing the handle from a
callback stops the remaining work. A component that received no bonuses has no grant to
complete and can still get its first grant on a regular refresh.

If you use `ForceApplyAttributeModifications` on a different GameObject, call
`ForceRemoveAttributeModifications(handle)` on that component to remove all its bonuses.
The handler cleans up only the components on its own GameObject.

## Authoring Guide

1. Define stats:

   ```csharp
   public class CharacterStats : AttributesComponent
   {
       public Attribute MaxHealth = 100f;
       public Attribute Speed = 5f;
       public Attribute AttackDamage = 10f;
       public Attribute Defense = 10f;
   }
   ```

2. Create an `AttributeEffect` asset (Project view → Create → Wallstop Studios → Unity Helpers → Attribute Effect):
   - modifications: e.g., `{ attribute: "Speed", action: Multiplication, value: 1.5f }`
   - durationType: `Duration` with `duration = 5`
   - resetDurationOnReapplication: true to refresh timer on re-apply
   - effectTags: e.g., `[ "Haste" ]`
   - cosmeticEffects: prefab with `CosmeticEffectData` + `CosmeticEffectComponent` scripts

3. Apply/remove at runtime:

   ```csharp
   GameObject player = ...;
   AttributeEffect haste = ...; // ScriptableObject reference
   EffectHandle? handle = player.ApplyEffect(haste);
   // ... later ...
   if (handle.HasValue)
   {
       player.RemoveEffect(handle.Value);
   }
   ```

4. Query tags anywhere:

   ```csharp
   if (player.HasTag("Stunned"))
   {
       // Disable input, play animation, etc.
   }
   ```

### Refresh and Tag Ownership During Callbacks

An effect removal callback can refresh another active duration effect through `RefreshEffect`,
`EnsureHandle`, or reapplication. The refreshed effect keeps its handle and remains active until
its new deadline, even when it was already selected for expiry in that update. A throwing callback
still allows other genuinely expired effects to finish removal before its exception is reported.

Each handle records the tags it actually applies. Changing or destroying the effect asset does
not change those active tags: handle queries and removal use the recorded identities. Duplicate
tags retain their individual counts, and literal whitespace tags remain valid. Application takes
a snapshot before callbacks; tags not yet applied do not appear in handle queries. Removal or a
failed application releases its recorded tags without decrementing tags owned by another handle.
Reapplying the same handle during a callback starts a new application; the interrupted application
cannot continue changing its tags or unwind the replacement.
Removal by tag also preserves newly tracked applications created by its callbacks, including
applications of the requested tag. The handle leaves tag queries before the first removal
callback. Each tag keeps its count until its turn. For example, when an effect grants both
`Stunned` and `Marked`, the `Stunned` removal callback can clear and reapply `Marked`. The
remaining cleanup removes only the old `Marked` count, even if the effect granted it twice.
When calling `RemoveTag`, any untracked copies of the requested tag are cleared after tracked
removals. Use a tracked application to renew that same tag from a removal callback.
If a callback calls `RemoveTag` with the same result list, each call restores its own handles
before returning or rethrowing a callback error. The outer result is empty if only untracked
copies matched. Copy the nested result inside the callback if you need it afterward.
Destroying the tag component during application or removal stops notifications for subsequent
tags and releases recorded ownership, even if the object has never been active.

## Understanding Attributes: What to Model and What to Avoid

**Important: Attributes are NOT required!** The Effects System works well when used solely for tag-based state management and cosmetic effects.

### What Makes a Good Attribute?

Attributes work best for values that are:

- **Primarily modified by the effects system** (buffs, debuffs, equipment)
- **Derived from a base value** (MaxHealth, Speed, AttackDamage, Defense)
- **Calculated values** where you need to see the result of all modifications

### What Makes a Poor Attribute?

**❌ DON'T use Attributes for "current" values like CurrentHealth, CurrentMana, or CurrentAmmo!**

**Why?** These values are frequently modified by multiple systems:

- Combat system subtracts health upon damage
- Healing system adds health
- Regeneration ticks add health over time
- Death system resets health to zero
- Save/load system restores health

**The Problem:**

```csharp
// ❌ BAD: CurrentHealth as an Attribute
public class PlayerStats : AttributesComponent
{
    public Attribute CurrentHealth = 100f; // DON'T DO THIS!
    public Attribute MaxHealth = 100f;     // This is fine
}

// Multiple systems modify CurrentHealth:
void TakeDamage(float damage)
{
    // Direct mutation bypasses the effects system
    playerStats.CurrentHealth.BaseValue -= damage;

    // Problem 1: If an effect was modifying CurrentHealth,
    //           it still applies! Now calculations are wrong.
    // Problem 2: If you remove an effect, it may restore
    //           the ORIGINAL base value, undoing damage taken.
    // Problem 3: Save/load becomes complicated - do you save
    //           base or current? What about active modifiers?
}
```

**The Solution - Separate Current and Max:**

```csharp
// ✅ GOOD: CurrentHealth is a regular field, MaxHealth is an Attribute
public class PlayerStats : AttributesComponent
{
    // Regular field - modified by combat/healing systems directly
    private float currentHealth = 100f;

    // Attribute - modified by buffs/effects
    public Attribute MaxHealth = 100f;

    public float CurrentHealth
    {
        get => currentHealth;
        set => currentHealth = Mathf.Clamp(value, 0, MaxHealth.Value);
    }

    protected override void Awake()
    {
        base.Awake();
        // Initialize current health to max
        currentHealth = MaxHealth.Value;

        // When max health changes, clamp current health
        OnAttributeModified += (attributeName, oldVal, newVal) =>
        {
            if (attributeName == nameof(MaxHealth))
            {
                // If max decreased, ensure current doesn't exceed new max
                if (currentHealth > newVal)
                {
                    currentHealth = newVal;
                }
            }
        };
    }
}

// Combat system can now safely modify current health
void TakeDamage(float damage)
{
    playerStats.CurrentHealth -= damage; // Simple and correct
}

// Effects system modifies max health
void ApplyHealthBuff()
{
    // MaxHealth × 1.5 (buffs max, current stays same)
    player.ApplyEffect(healthBuffEffect);
}
```

### Attribute Best Practices

**✅ DO use Attributes for:**

- **MaxHealth, MaxMana, MaxStamina** - caps that buffs modify
- **Speed, MovementSpeed** - continuous values modified by effects
- **AttackDamage, Defense, CritChance** - combat stats
- **CooldownReduction, CastSpeed** - multiplicative modifiers
- **CarryCapacity, JumpHeight** - gameplay parameters

**❌ DON'T use Attributes for:**

- **CurrentHealth, CurrentMana** - depleting resources with complex mutation
- **Position, Rotation** - physics/transform state
- **Inventory count, Currency** - discrete counts from multiple sources
- **Quest progress, Level** - progression state
- **Input state, UI state** - transient application state

### Saving and Loading an Attribute

Only `BaseValue` and `CurrentValue` are serialized (the active modifications are not), so the two
restore paths deliberately differ:

- **JSON** (`Serializer.JsonStringify` / `JsonDeserialize`) keeps the `CurrentValue` that was
  written. An attribute saved while buffed loads with the buff still in the number, because
  recalculating from a base value with no modifications would silently drop it.
- **Unity serialization** (a `[SerializeField]` on a `MonoBehaviour` or `ScriptableObject`)
  recalculates from the base value on the first read, because the modifications that produced the
  saved number belong to a session that has ended.

Call `ClearCache()` after a JSON load if you intend to rebuild the modifications yourself and want
the value to follow them.

The cache also follows the base value. Writing `BaseValue` through the Inspector, a prefab apply or
an undo assigns the field without running any code, so `CurrentValue` recalculates on the next read
rather than reporting a number computed from the old base.

### Why This Matters

When you use Attributes for frequently mutated "current" values:

1. **State conflicts** - The effects system and other systems fight over the value
2. **Save/load bugs** - Unclear whether to save base value or current value with modifiers
3. **Unexpected restorations** - Removing an effect may restore old base value, losing damage/healing
4. **Performance overhead** - Recalculating modifications on every damage tick
5. **Complexity** - Need to carefully coordinate between effects and direct mutations

**The Golden Rule:** If a value is modified by systems outside the effects system regularly (combat, regeneration, consumption), it should NOT be an Attribute. Use a regular field instead and let Attributes handle the maximums/limits.

## Using Tags WITHOUT Attributes

Applying a null or empty tag leaves tag state unchanged and emits no tag-added event.
Serialized tag keys preserve literal whitespace, including whitespace-only tags.
Buffered handle queries and handle enumeration extensions use those same literal keys.

Even without any Attributes, the Effects System is useful for tag-based state management and cosmetic effects.

### When to Use Tags Without Attributes

You should consider tag-only effects when:

- Managing categorical states ("Stunned", "Invisible", "InDialogue")
- Implementing temporary permissions ("CanDash", "CanDoubleJump")
- Coordinating system interactions ("InCombat", "InCutscene")
- Creating purely visual effects (particles, overlays) with timed lifetimes
- Building capability systems without numeric modifiers

### Example: Pure Tag Effects

```csharp
// No AttributesComponent needed!
public class StealthCharacter : MonoBehaviour
{
    [SerializeField] private AttributeEffect invisibilityEffect;
    [SerializeField] private AttributeEffect stunnedEffect;

    void Start()
    {
        // Apply invisibility for 5 seconds
        // InvisibilityEffect.asset:
        //   - durationType: Duration (5 seconds)
        //   - effectTags: ["Invisible", "Stealthy"]
        //   - modifications: (EMPTY - no attributes needed!)
        //   - cosmeticEffects: shimmer particles
        this.ApplyEffect(invisibilityEffect);
    }

    void Update()
    {
        // Check tags to gate behavior
        if (this.HasTag("Stunned"))
        {
            // Prevent all actions
            return;
        }

        // AI can't detect invisible characters
        if (!this.HasTag("Invisible"))
        {
            BroadcastPosition();
        }
    }
}
```

### Example: Tag Lifetimes for Cosmetics

Tags with durations provide automatic cleanup for visual effects:

<!-- doc-sample: compiles -->

```csharp
// Create a "ShowDamageIndicator" effect:
// DamageIndicator.asset:
//   - durationType: Duration (1.5 seconds)
//   - effectTags: ["DamageIndicator"]
//   - modifications: (EMPTY)
//   - cosmeticEffects: DamageNumbersPrefab

public class CombatFeedback : MonoBehaviour
{
    [SerializeField] private AttributeEffect damageIndicator;

    public void ShowDamage(float amount)
    {
        // Apply effect - cosmetic spawns automatically
        this.ApplyEffect(damageIndicator);

        // After 1.5 seconds, cosmetic is automatically cleaned up
        // No manual cleanup code needed!
    }
}
```

### Benefits of Tag-Only Usage

- ✅ **Simpler setup** - No AttributesComponent required
- ✅ **Automatic cleanup** - Duration-based tags clean up themselves
- ✅ **Reference counting** - Multiple sources work naturally
- ✅ **Cosmetic integration** - Visual effects lifecycle managed automatically
- ✅ **System decoupling** - Any system can query tags without dependencies

### Tag-Only Patterns

**1. Temporary Permissions:**

```csharp
// PowerUpEffect.asset:
//   - durationType: Duration (10 seconds)
//   - effectTags: ["CanDash", "CanDoubleJump", "PoweredUp"]
//   - modifications: (EMPTY)

public void GrantPowerUp()
{
    player.ApplyEffect(powerUpEffect);
    // Player now has special abilities for 10 seconds
}
```

**2. State Management:**

```csharp
// DialogueStateEffect.asset:
//   - durationType: Infinite
//   - effectTags: ["InDialogue", "InputDisabled"]

EffectHandle? dialogueHandle = player.ApplyEffect(dialogueState);
// ... dialogue system runs ...
player.RemoveEffect(dialogueHandle.Value);
```

**3. Visual-Only Effects:**

```csharp
// LevelUpEffect.asset:
//   - durationType: Duration (2 seconds)
//   - effectTags: ["LevelingUp"]
//   - cosmeticEffects: GlowParticles, LevelUpSound

player.ApplyEffect(levelUpEffect);
// Particles and sound play, then clean up automatically
```

## Cosmetic Effects - Complete Guide

Cosmetic effects handle the visual and audio presentation of effects. They provide a clean separation between gameplay logic (tags, attributes) and presentation (particles, sounds, UI).

When a cosmetic component is destroyed, it calls `OnRemoveEffect` for each tracked target that still exists. Cleanup uses a snapshot, so a removal callback can change the tracked targets without skipping the remaining callbacks.

### Architecture Overview

**Component Hierarchy:**

```text
CosmeticEffectData (Container GameObject/Prefab)
  └─ CosmeticEffectComponent (Base class - abstract)
       └─ Your custom implementations:
           - ParticleCosmeticEffect
           - AudioCosmeticEffect
           - UICosmeticEffect
           - AnimationCosmeticEffect
```

### Creating a Cosmetic Effect

### Step 1: Create a prefab with CosmeticEffectData

1. Create a new GameObject in the scene
2. Add Component → `CosmeticEffectData`
3. Add your custom cosmetic components (particle systems, audio sources, etc.)
4. Save as prefab
5. Reference this prefab in your `AttributeEffect.cosmeticEffects` list

### Step 2: Implement CosmeticEffectComponent subclasses

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Tags;

public class ParticleCosmeticEffect : CosmeticEffectComponent
{
    [SerializeField] private ParticleSystem particles;

    // RequiresInstance = true creates a new instance per application
    // RequiresInstance = false shares one instance across all applications
    public override bool RequiresInstance => true;

    // CleansUpSelf = true means you handle destruction yourself
    // CleansUpSelf = false means EffectHandler destroys the GameObject
    public override bool CleansUpSelf => false;

    public override void OnApplyEffect(GameObject target)
    {
        base.OnApplyEffect(target);

        // Attach cosmetic to target
        transform.SetParent(target.transform);
        transform.localPosition = Vector3.zero;

        // Start visual effect
        particles.Play();
    }

    public override void OnRemoveEffect(GameObject target)
    {
        base.OnRemoveEffect(target);

        // Stop particles
        particles.Stop();

        // If CleansUpSelf = false, GameObject is destroyed automatically
        // If CleansUpSelf = true, you must handle destruction
    }
}
```

### RequiresInstance: Shared vs Instanced

**RequiresInstance = false (Shared):**

- One cosmetic instance is reused for all applications
- Best for: UI overlays, status icons, shared audio managers
- Lower memory footprint
- All targets share the same cosmetic GameObject

```csharp
public class StatusIconCosmetic : CosmeticEffectComponent
{
    public override bool RequiresInstance => false; // SHARED

    [SerializeField] private Image iconImage;
    private int activeCount = 0;

    public override void OnApplyEffect(GameObject target)
    {
        base.OnApplyEffect(target);
        activeCount++;

        // Show icon if this is first application
        if (activeCount == 1)
        {
            iconImage.enabled = true;
        }
    }

    public override void OnRemoveEffect(GameObject target)
    {
        base.OnRemoveEffect(target);
        activeCount--;

        // Hide icon when no more applications
        if (activeCount == 0)
        {
            iconImage.enabled = false;
        }
    }
}
```

**RequiresInstance = true (Instanced):**

- New cosmetic instance created for each application
- Best for: Particles, per-effect animations, independent visuals
- Each application has an isolated state
- Higher memory cost, but full independence

<!-- doc-sample: compiles -->

```csharp
public class FireParticleCosmetic : CosmeticEffectComponent
{
    public override bool RequiresInstance => true; // INSTANCED

    [SerializeField] private ParticleSystem fireParticles;

    public override void OnApplyEffect(GameObject target)
    {
        base.OnApplyEffect(target);

        // Each instance is independent
        transform.SetParent(target.transform);
        transform.localPosition = Vector3.zero;
        fireParticles.Play();
    }
}
```

### CleansUpSelf: Automatic vs Manual Cleanup

**CleansUpSelf = false (Automatic - Default):**

- EffectHandler destroys the GameObject when an effect is removed
- Simplest option for most cases
- Immediate cleanup

<!-- doc-sample: compiles -->

```csharp
public class SimpleParticleEffect : CosmeticEffectComponent
{
    public override bool CleansUpSelf => false; // AUTOMATIC

    public override void OnRemoveEffect(GameObject target)
    {
        base.OnRemoveEffect(target);
        // GameObject destroyed automatically by EffectHandler
    }
}
```

**CleansUpSelf = true (Manual Cleanup):**

- You are responsible for destroying the GameObject
- Use when you need delayed cleanup (fade out animations, particle finish)
- More control over cleanup timing

<!-- doc-sample: compiles -->

```csharp
public class FadeOutEffect : CosmeticEffectComponent
{
    public override bool CleansUpSelf => true; // MANUAL

    [SerializeField] private float fadeOutDuration = 1f;
    private bool isRemoving = false;

    public override void OnRemoveEffect(GameObject target)
    {
        base.OnRemoveEffect(target);

        if (!isRemoving)
        {
            isRemoving = true;
            StartCoroutine(FadeOutAndDestroy());
        }
    }

    private IEnumerator FadeOutAndDestroy()
    {
        // Fade out over time
        float elapsed = 0f;
        SpriteRenderer sprite = GetComponent<SpriteRenderer>();
        Color originalColor = sprite.color;

        while (elapsed < fadeOutDuration)
        {
            elapsed += Time.deltaTime;
            float alpha = 1f - (elapsed / fadeOutDuration);
            sprite.color = new Color(originalColor.r, originalColor.g, originalColor.b, alpha);
            yield return null;
        }

        // Now safe to destroy
        Destroy(gameObject);
    }
}
```

### Complete Cosmetic Examples

#### Example 1: Buff Visual with Particles and Sound

<!-- doc-sample: compiles -->

```csharp
public class BuffCosmetic : CosmeticEffectComponent
{
    [SerializeField] private ParticleSystem buffParticles;
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip applySound;
    [SerializeField] private AudioClip removeSound;

    public override bool RequiresInstance => true;
    public override bool CleansUpSelf => false;

    public override void OnApplyEffect(GameObject target)
    {
        base.OnApplyEffect(target);

        // Position cosmetic on target
        transform.SetParent(target.transform);
        transform.localPosition = Vector3.zero;

        // Play effects
        buffParticles.Play();
        audioSource.PlayOneShot(applySound);
    }

    public override void OnRemoveEffect(GameObject target)
    {
        base.OnRemoveEffect(target);

        audioSource.PlayOneShot(removeSound);
        buffParticles.Stop();
        // Automatic cleanup after this
    }
}
```

#### Example 2: Status UI Overlay (Shared)

<!-- doc-sample: compiles -->

```csharp
public class StatusOverlayCosmetic : CosmeticEffectComponent
{
    [SerializeField] private SpriteRenderer overlaySprite;
    [SerializeField] private Color overlayColor = Color.red;

    public override bool RequiresInstance => false; // SHARED
    public override bool CleansUpSelf => false;

    private SpriteRenderer targetSprite;

    public override void OnApplyEffect(GameObject target)
    {
        base.OnApplyEffect(target);

        targetSprite = target.GetComponent<SpriteRenderer>();
        if (targetSprite != null)
        {
            // Tint the sprite
            targetSprite.color = overlayColor;
        }
    }

    public override void OnRemoveEffect(GameObject target)
    {
        base.OnRemoveEffect(target);

        if (targetSprite != null)
        {
            // Restore original color
            targetSprite.color = Color.white;
        }
    }
}
```

#### Example 3: Animation Trigger

<!-- doc-sample: compiles -->

```csharp
public class AnimationCosmetic : CosmeticEffectComponent
{
    [SerializeField] private string applyTrigger = "BuffApplied";
    [SerializeField] private string removeTrigger = "BuffRemoved";

    public override bool RequiresInstance => false;

    public override void OnApplyEffect(GameObject target)
    {
        base.OnApplyEffect(target);

        Animator animator = target.GetComponent<Animator>();
        if (animator != null)
        {
            animator.SetTrigger(applyTrigger);
        }
    }

    public override void OnRemoveEffect(GameObject target)
    {
        base.OnRemoveEffect(target);

        Animator animator = target.GetComponent<Animator>();
        if (animator != null)
        {
            animator.SetTrigger(removeTrigger);
        }
    }
}
```

### Combining Multiple Cosmetics

A single effect can have multiple cosmetic components with different behaviors:

```csharp
// PoisonEffect prefab:
//   - CosmeticEffectData
//   - PoisonParticles (RequiresInstance = true)  // One per stack
//   - PoisonStatusIcon (RequiresInstance = false) // Shared UI element
//   - PoisonAudioLoop (RequiresInstance = true)   // One audio loop per stack
```

### Cosmetic Lifecycle

#### Applying cosmetics

1. For each entry in `cosmeticEffects`, the handler uses the shared template unless a component requires an instance. Timed and infinite effects create a clone in that case. Instant effects log an error and skip that entry.
2. The handler calls `OnApplyEffect(target)` on each live component in order. If a callback removes the handle or throws, later components do not start.

#### Removing cosmetics

1. For a timed or infinite effect, the handler calls `OnRemoveEffect(target)` only on surviving components whose apply callback started for that handle. This includes a callback that cancelled the effect or threw. Adding a component to a template later does not give it a removal callback for earlier applications.
2. Each stack owns its callbacks. Cancelling a second stack before a component starts preserves that component’s work for the first stack.
3. Shared templates survive removal. The handler destroys each clone unless a component that started sets `CleansUpSelf` to true. That component must destroy the clone when it finishes.
4. If a `CleansUpSelf` getter throws, the handler checks the remaining components and rethrows the first exception after explicit removal.

### Best Practices

**Performance:**

- ✅ Prefer `RequiresInstance = false` when possible (lower overhead)
- ✅ Use object pooling for frequently spawned instanced cosmetics
- ✅ Keep `OnApplyEffect` and `OnRemoveEffect` lightweight
- ❌ Avoid expensive operations in these callbacks

**Architecture:**

- ✅ One responsibility per cosmetic component (particles, audio, UI separate)
- ✅ Store references in `OnApplyEffect`, use them in `OnRemoveEffect`
- ✅ Always call `base.OnApplyEffect()` and `base.OnRemoveEffect()`
- ❌ Don't access gameplay logic from cosmetics (maintain separation)

**Cleanup:**

- ✅ Use `CleansUpSelf = false` unless you need delayed cleanup
- ✅ If using `CleansUpSelf = true`, ensure you always destroy the GameObject
- ✅ Handle null targets gracefully (target may be destroyed early)
- ❌ Don't leak GameObjects by forgetting to clean up

## Recipes

### 1) Buff with % Speed for 5s (refreshable)

- Effect: Multiplication `Speed *= 1.5f`, `Duration=5`, `resetDurationOnReapplication=true`, tag `Haste`.
- Apply to extend: reapply before expiry to reset the timer.

### 2) Poison: "Poisoned" tag 10s with periodic damage

- periodicEffects: add a definition with `interval = 1s`, `maxTicks = 10`, and an empty `modifications` array (ticks drive behaviours)
- behaviors: attach a `PoisonDamageBehavior` that applies damage during `OnPeriodicTick` (sample below)
- durationType: Duration `10s` (or Infinite if the periodic schedule should drive expiry)
- effectTags: `[ "Poisoned" ]`
- cosmetics: particles + UI icon
- Optional: add an immediate modification for on-apply burst damage

<!-- doc-sample: compiles -->

```csharp
public sealed class PlayerHealth : MonoBehaviour
{
    public void ApplyDamage(float amount) { }
}

[CreateAssetMenu(menuName = "Combat/Effects/Poison Damage")]
public sealed class PoisonDamageBehavior : EffectBehavior
{
    [SerializeField]
    private float damagePerTick = 5f;

    public override void OnPeriodicTick(
        EffectBehaviorContext context,
        PeriodicEffectTickContext tickContext
    )
    {
        if (!context.Target.TryGetComponent(out PlayerHealth health))
        {
            return;
        }

        health.ApplyDamage(damagePerTick);
    }
}
```

Pair this with a health component that owns mutable current-health state instead of modelling `CurrentHealth` as an Attribute.

### Current Resource Ownership Pattern

For health, mana, stamina, ammo, shields, and similar resources, keep one component responsible for mutable current state and use Attributes only for caps or rates. This avoids hidden restore bugs when an effect expires.

```csharp
public sealed class PlayerHealth : AttributesComponent
{
    [SerializeField]
    private float currentHealth = 100f;

    public Attribute MaxHealth = 100f;

    public float CurrentHealth => currentHealth;

    public float NormalizedHealth =>
        MaxHealth.CurrentValue <= 0f ? 0f : currentHealth / MaxHealth.CurrentValue;

    protected override void Awake()
    {
        base.Awake();
        currentHealth = Mathf.Clamp(currentHealth, 0f, MaxHealth.CurrentValue);
        OnAttributeModified += HandleAttributeModified;
    }

    public void ApplyDamage(float amount)
    {
        if (amount <= 0f)
        {
            return;
        }

        SetCurrentHealth(currentHealth - amount);
    }

    public void ApplyHealing(float amount)
    {
        if (amount <= 0f)
        {
            return;
        }

        SetCurrentHealth(currentHealth + amount);
    }

    private void SetCurrentHealth(float value)
    {
        currentHealth = Mathf.Clamp(value, 0f, MaxHealth.CurrentValue);
    }

    private void HandleAttributeModified(string attributeName, float oldValue, float newValue)
    {
        if (attributeName == nameof(MaxHealth))
        {
            SetCurrentHealth(currentHealth);
        }
    }
}
```

| Resource concern  | Recommended owner                         | Reason                                                          |
| ----------------- | ----------------------------------------- | --------------------------------------------------------------- |
| Current value     | Gameplay component field/property         | Damage, healing, save/load, and UI use explicit APIs            |
| Maximum value     | `Attribute`                               | Buffs, equipment, and effects can modify the cap                |
| Regeneration rate | `Attribute`                               | Effects commonly modify rates or multipliers                    |
| Damage over time  | `EffectBehavior` calling the resource API | The effect schedules the tick; the resource still owns mutation |

### 3) Equipment Aura: +10 Defense while equipped

- durationType: Infinite
- modifications: Addition `{ attribute: "Defense", value: 10f }`
- Apply on equip, store the handle, remove on unequip.

### 4) One‑off Permanent Bonus

- durationType: Instant (returns null)
- modifications: Addition or Override on base value (no handle; cannot be removed).

### 5) Stacking Multiple Instances

- Set `stackingMode` on the effect asset to control reapplication:
  - `Stack` keeps separate handles (respecting `maximumStacks`, trimming the oldest when the cap is reached).
  - `Refresh` reuses the first handle; set `resetDurationOnReapplication = true` if the timer should reset on reapplication.
  - `Replace` removes existing handles and adds a new one if the group is still empty after removal callbacks.
  - `Ignore` returns the existing handle and keeps its timer.
- Use `stackGroup = CustomKey` with a shared `stackGroupKey` when different assets should share a stack identity.
  Nonempty keys preserve literal text, including whitespace-only keys; null and empty keys use each asset's identity.
- Inspect active stacks with `EffectHandler.GetEffectStackCount(effect)` or tag counts for debugging and UI.
- An `OnEffectRemoved` subscriber that re-applies the same effect can leave a `Stack` eviction no
  smaller than it started. `ApplyEffect` then returns `null` and logs a warning rather than
  registering a handle past `maximumStacks`. `TryApplyEffect` reports `false` in that case.

### 6) Shared vs. Instanced Cosmetics

- In `CosmeticEffectData`, set a component’s `RequiresInstance = true` for per‑application instances (e.g., particles).
- Keep `RequiresInstance = false` for shared presenters (e.g., status icon overlay).

### Periodic Tick Payloads

- Populate the `periodicEffects` list on an `AttributeEffect` to schedule damage/heal-over-time, resource regen, or scripted pulses without external coroutines.
- Each definition supports `initialDelay`, `interval`, and `maxTicks` (0 = infinite) plus its own `AttributeModification` bundle applied on every tick.
- Periodic payloads run only for Duration/Infinite effects; they automatically stop after `maxTicks` or when the effect handle is removed.
- Removing the source during a field lookup cancels that change and the rest of the tick. Earlier changes in the same tick stay applied.
- Combine multiple definitions for mixed cadences (e.g., fast minor regen + slower burst heals).

Periodic schedules preserve their initial delay and cadence at large finite clocks. Repeated
processing at an unchanged clock does not create new due ticks; an overdue schedule can still
consume its backlog, bounded to 32 ticks per definition per pass. Ticks include the exact scheduled
boundary, and moving the finite clock backward leaves the phase unchanged. Intervals below 0.01
seconds use that minimum; negative initial delays use zero.

The number of ticks does not depend on the frame rate. When a Duration effect ends, every tick that was
due before the end runs first, without the limit of 32. Later ticks never run, also when the frame ends
long after the effect.

A tick at the end runs only when it is the last one that `maxTicks` allows. A higher `maxTicks` is only
a safety limit and adds no tick. For example, a duration of 5 with an interval of 1, all in seconds:

- `initialDelay` 0 without `maxTicks` gives 5 ticks: at 0, 1, 2, 3 and 4.
- `initialDelay` 1 without `maxTicks` gives 4 ticks: at 1, 2, 3 and 4.
- `initialDelay` 1 with `maxTicks` 5 gives 5 ticks: at 1, 2, 3, 4 and 5.
- `initialDelay` 1 with `maxTicks` 100 gives 4 ticks: at 1, 2, 3 and 4.

"At the end" includes a tick that is due just before it: by less than a frame at 60 FPS and less than 5% of
the interval. So an interval of 0.333 gives 3 ticks in a duration of 1, as an interval of a third does.

Refreshing or reapplying an existing handle preserves its periodic phase and tick count. Removing
it and applying a fresh handle starts a new schedule. Initial delay and interval are captured when
the handle is created; changes to `maxTicks` remain live. Nonfinite timing retains its existing
comparison behavior.

### Effect Behaviours

- Attach `EffectBehavior` ScriptableObjects to the `behaviors` list for per-handle runtime logic.
- The system clones behaviours on application and calls `OnApply`, `OnTick` (each frame), `OnPeriodicTick` (after periodic payloads fire), and `OnRemove`.
- Behaviours are ideal for integrating bespoke systems (e.g., camera shakes, AI hooks, quest tracking) while keeping designer-authored effects data-driven.
- Keep behaviours stateless or store per-handle state on the cloned instance; clean up in `OnRemove`.

### Removal Is Two-Phase

Removing an effect happens in two steps, and callbacks only ever run in the second.

1. **Detach.** The handle leaves every index the handler keeps -- active effects, stack group,
   expiration, periodic schedule, behaviours and cosmetics -- before a single line of your code runs.
2. **Notify and release.** Attribute modifications are removed, then tags, then cosmetics, then
   `OnEffectRemoved`, then `EffectBehavior.OnRemove` on each cloned behaviour.

What that buys you:

- **Queries tell the truth from inside teardown.** `IsEffectActive`, `GetEffectStackCount` and
  `GetActiveEffects` all report the handle as gone by the time your first callback runs.
- **Removing twice is a no-op**, and so is removing a handle that was never applied. A callback that
  calls `RemoveEffect` on its own handle -- directly, or through `RemoveAllEffects` -- returns
  immediately instead of recursing.
- **Component removal finishes before attribute notifications.** Each component detaches the old handle and removes all its modifiers before the first notification. Removing that handle again does nothing. A notification that reapplies the same component handle keeps the new modifiers.
- **Missing stats skip only their own modifier.** Each component skips a modifier if its name is null, empty or unknown, or if the named field holds null. Instant, timed, infinite and periodic effects still apply the other modifiers in order. Subscriber exceptions still propagate.
- **Cleanup follows the original stats.** Each component snapshots the temporary modifications before its first notification. A health bonus comes off the original health stat even if you later edit the effect to grant armor, unload the definition or replace the health field. Other stacks and direct changes stay in place. Destroying the component releases its tracked bonuses without notifying its subscribers. If the first field callback destroys the recipient, no later field notification runs on it. Instant changes and periodic payloads remain permanent.
- **Components can share a stat.** When two components share one `Attribute`, removing either component leaves the other component's changes in place. Calling `Attribute.RemoveAttributeModification(handle)` directly still removes every change on that stat made with the handle.
- **Each component reuses up to 128 idle grant snapshots**, each with room for up to 512 modifiers. After warm-up the same workload can reuse that storage. Larger bursts and definitions still apply in full, but can allocate again on repeated use. The limits apply only to idle storage.
- **Reapplying during ordinary removal can give you a new handle.** `RemoveAllEffects` leaves the new effect active. Destruction closes the handler to new applications before removal callbacks run. If an eviction callback destroys the target, the interrupted application stops too.
- **Attribute cancellation stops the periodic payload.** If an attribute notification removes the owning effect, remaining modifications, other components and later periodic definitions do not run. Changes already applied before cancellation remain.
- **Self-removal stops the rest of the pass.** A behaviour that removes its own handle from `OnTick`
  or `OnPeriodicTick` gets no further tick callbacks for that handle this frame, and neither do the
  other behaviours cloned alongside it.
- **Removal continues after a callback throws.** The handler runs the remaining cleanup phases before
  rethrowing the first exception on explicit removal. If an application callback throws after the
  handler registers a new handle, the handler releases that handle before propagating the exception.
  The original exception reaches the caller even if the callback destroyed the definition and
  cleanup also throws.
- **Refresh preserves each component’s first grant.** A new stats component or one that
  received no bonuses can collect its bonuses on refresh. If health received a bonus while
  armor was null, restoring armor and refreshing keeps the health bonus alone.
  To add the missing armor bonus, call
  [`stats.ApplyMissingAttributeModifications(handle)`](#stats-initialized-after-application)
  after initializing the field.
- **A failed refresh keeps the earlier effect.** If a callback throws, the handler restores the
  original deadline and removes the bonuses, tags and cosmetics this refresh added. A stats
  component that missed its bonuses can receive them on the next application. For example, if
  the health callback throws before armor is applied, the temporary health bonus comes off.
  After you fix the callback, retrying applies both bonuses once. A callback can still remove
  the handle, replace a grant or refresh the timer. The handler preserves those changes and
  rethrows the original exception after cleanup.
- **One throwing subscriber does not strand its siblings.** Removal isolates each
  `AttributesComponent`, attribute modification, tag, cosmetic component and behaviour.
  Every modification comes off and every tag's count drops even when the first notification throws.
  During application and ticking, the first exception stops the rest of that pass.

```csharp
public override void OnPeriodicTick(EffectBehaviorContext context, PeriodicEffectTickContext tick)
{
    if (3 <= tick.executedTicks)
    {
        // Safe from inside the callback. This behaviour and its siblings receive OnRemove before
        // control returns here, and no further ticks are delivered for this handle.
        context.handler.RemoveEffect(context.handle);
    }
}
```

## Best Practices

- Use Addition for flat changes; Multiplication for percentage changes; Override sparingly (wins last).
- Use the Attribute Metadata Cache generator to power editor dropdowns for `attribute` names and avoid typos.
- Centralize tag strings as constants to prevent mistakes and improve refactor safety.
- Prefer shared cosmetics where feasible; instantiate only when the state must be isolated per application.
- If reapplication should refresh timers, set `resetDurationOnReapplication = true` on the effect.

### Type-Safe Effect References with Enums

Instead of managing effects through inspector references or Resources.Load calls, consider using an enum-based registry for centralized, type-safe access to all your effects:

**The Pattern:**

<!-- doc-sample: compiles -->

```csharp
// 1. Define an enum for all your effects
public enum EffectType
{
    HastePotion,
    StrengthBuff,
    PoisonDebuff,
    ShieldBuff,
    FireDamageOverTime,
}

// 2. Create a centralized registry
public class EffectRegistry : ScriptableObject
{
    [System.Serializable]
    private class EffectEntry
    {
        public EffectType type;
        public AttributeEffect effect;
    }

    [SerializeField] private EffectEntry[] effects;
    private Dictionary<EffectType, AttributeEffect> effectLookup;

    private void OnEnable()
    {
        effectLookup = effects.ToDictionary(e => e.type, e => e.effect);
    }

    public AttributeEffect GetEffect(EffectType type)
    {
        return effectLookup.TryGetValue(type, out AttributeEffect effect)
            ? effect
            : null;
    }
}

// 3. Usage - type-safe and refactorable
public class PlayerAbilities : MonoBehaviour
{
    [SerializeField] private EffectRegistry effectRegistry;

    public void DrinkHastePotion()
    {
        // Compiler ensures this effect exists
        AttributeEffect haste = effectRegistry.GetEffect(EffectType.HastePotion);
        this.ApplyEffect(haste);

        // Typos are caught at compile time
        // effectRegistry.GetEffect(EffectType.HastPotoin); // ❌ Won't compile
    }
}
```

**Using DisplayName for Editor-Friendly Names:**

<!-- doc-sample: compiles -->

```csharp
using System.ComponentModel;

public enum EffectType
{
    [Description("Haste Potion")]
    HastePotion,

    [Description("Strength Buff (10s)")]
    StrengthBuff,

    [Description("Poison DoT")]
    PoisonDebuff,

    [Description("Shield (+50 Defense)")]
    ShieldBuff,
}

// Custom PropertyDrawer can display Description in inspector
// Or use Unity's [InspectorName] attribute in Unity 2021.2+:
// [InspectorName("Haste Potion")] HastePotion,
```

**Cached Name Pattern for Performance:**

If you're doing frequent lookups or displaying effect names in UI, cache the enum-to-string mappings:

```csharp
public static class EffectTypeExtensions
{
    private static readonly Dictionary<EffectType, string> DisplayNames = new()
    {
        { EffectType.HastePotion, "Haste Potion" },
        { EffectType.StrengthBuff, "Strength Buff" },
        { EffectType.PoisonDebuff, "Poison" },
        { EffectType.ShieldBuff, "Shield" },
    };

    public static string GetDisplayName(this EffectType type)
    {
        return DisplayNames.TryGetValue(type, out string name)
            ? name
            : type.ToString();
    }
}

// Usage in UI
void UpdateEffectTooltip(EffectType effectType)
{
    tooltipText.text = effectType.GetDisplayName();
    // No allocations, no typos, refactor-safe
}
```

**Benefits:**

- ✅ **Type safety** - Compiler catches typos and missing effects
- ✅ **Refactoring** - Rename effects across the entire codebase reliably
- ✅ **Autocomplete** - IDE suggests all available effects
- ✅ **Performance** - Dictionary lookup avoids Resources.Load overhead
- ✅ **No magic strings** - Effect references are code symbols, not brittle strings

**Drawbacks:**

- ⚠️ **Centralization** - All effects must be registered in the enum and registry
- ⚠️ **Designer friction** - Programmers must add enum entries for new effects
- ⚠️ **Scalability** - With 100+ effects, enum becomes unwieldy (consider categories)
- ⚠️ **Asset decoupling** - Effects are tied to code enum, harder to add via mods/DLC

**When to Use:**

- ✅ Small to medium projects (< 50 effects)
- ✅ Programmer-driven effect creation
- ✅ Need strong refactoring safety
- ✅ Want compile-time validation

**When to Avoid:**

- ❌ Designer-driven workflows (they can't add enum entries)
- ❌ Modding/DLC systems (effects defined outside codebase)
- ❌ Very large effect catalogs (enums become bloated)
- ❌ Rapid prototyping (slows iteration)

---

**Integration with Unity Helpers' Built-in Enum Utilities:**

Unity Helpers includes `EnumDisplayNameAttribute` and `ToCachedName()` extensions for cached enum labels. You can use these for better performance:

```csharp
using WallstopStudios.UnityHelpers.Core.Attributes;
using WallstopStudios.UnityHelpers.Core.Extension;

public enum EffectType
{
    [EnumDisplayName("Haste Potion")]
    HastePotion,

    [EnumDisplayName("Strength Buff (10s)")]
    StrengthBuff,

    [EnumDisplayName("Poison DoT")]
    PoisonDebuff,
}

// High-performance cached display name (zero allocation after first call)
void UpdateEffectTooltip(EffectType effectType)
{
    tooltipText.text = effectType.ToDisplayName(); // Uses EnumDisplayNameCache<T>
}

// Or use ToCachedName() for the enum's field name without attributes
void LogEffect(EffectType effectType)
{
    Debug.Log($"Applied: {effectType.ToCachedName()}"); // Uses EnumNameCache<T>
}
```

**Performance characteristics:**

- `ToDisplayName()`: O(1) lookup, zero allocations (array-based for enums ≤256 values)
- `ToCachedName()`: O(1) lookup, zero allocations, thread-safe with concurrent dictionary
- Both use aggressive inlining and avoid boxing

This eliminates the need to manually maintain a `DisplayNames` dictionary as shown in the earlier example; the package already provides optimized caching infrastructure.

## API Reference

### AttributeEffect Query Methods

**Checking for Tags:**

```csharp
// Check if effect has a specific tag
bool hasTag = effect.HasTag("Haste");

// Check if effect has any of the specified tags
bool hasAny = effect.HasAnyTag(new[] { "Haste", "Speed", "Boost" });
bool hasAnyFromList = effect.HasAnyTag(myTagList); // IReadOnlyList<string> overload
```

**Checking for Attribute Modifications:**

```csharp
// Check if effect modifies a specific attribute
bool modifiesSpeed = effect.ModifiesAttribute("Speed");

// Get all modifications for a specific attribute
using var lease = Buffers<AttributeModification>.List.Get(out List<AttributeModification> mods);
effect.GetModifications("Speed", mods);
foreach (AttributeModification mod in mods)
{
    Debug.Log($"Action: {mod.action}, Value: {mod.value}");
}
```

### TagHandler Query Methods

**Basic Tag Queries:**

```csharp
// Check if a single tag is active
if (player.HasTag("Stunned"))
{
    DisableInput();
}

// Check if any of the tags are active
if (player.HasAnyTag(new[] { "Stunned", "Frozen", "Sleeping" }))
{
    PreventMovement();
}

// Check if all tags are active
if (player.HasAllTags(new[] { "Wet", "Grounded" }))
{
    ApplyElectricShock();
}

// Check if none of the tags are active
if (player.HasNoneOfTags(new[] { "Invulnerable", "Untargetable" }))
{
    AllowDamage();
}
```

**Tag Count Queries:**

```csharp
// Get the active count for a tag
if (player.TryGetTagCount("Poisoned", out int stacks) && stacks >= 3)
{
    TriggerCriticalPoisonWarning();
}

// Get all active tags
List<string> activeTags = player.GetActiveTags();
foreach (string tag in activeTags)
{
    Debug.Log($"Active tag: {tag}");
}
```

You can pass a reusable list to `GetActiveTags`, `GetHandlesWithTag`, or `GetActiveEffects`.
Each query clears that list before returning, including when the target has no matching handler
or the requested tag is empty. Reusing one list across targets therefore cannot leave the previous
target's tags or effect handles in the result.

**Collection Type Support:**

All tag query methods support multiple collection types with optimized implementations:

- `IReadOnlyList<string>` (optimized with index-based iteration)
- `List<string>`
- `HashSet<string>`
- `SortedSet<string>`
- `Queue<string>`
- `Stack<string>`
- `LinkedList<string>`
- Any `IEnumerable<string>`

```csharp
// Example with different collection types
HashSet<string> immunityTags = new() { "Invulnerable", "Immune" };
if (player.HasAnyTag(immunityTags))
{
    PreventDamage();
}

List<string> crowdControlTags = new() { "Stunned", "Rooted", "Silenced" };
if (player.HasNoneOfTags(crowdControlTags))
{
    EnableAllAbilities();
}
```

### EffectHandler Query Methods

**Effect State Queries:**

```csharp
// Check if a specific effect is currently active
if (effectHandler.IsEffectActive(hasteEffect))
{
    ShowHasteIndicator();
}

// Get the stack count for an effect
int hasteStacks = effectHandler.GetEffectStackCount(hasteEffect);
Debug.Log($"Haste stacks: {hasteStacks}");

// Get remaining duration for a specific effect instance
if (effectHandler.TryGetRemainingDuration(effectHandle, out float remaining))
{
    UpdateDurationUI(remaining);
}
```

Duration effects track the authored duration or a [per-application override](#runtime-effects-and-handles). They expire
when elapsed time reaches that duration, including at large finite clock values. Reapplication
keeps the original start unless its reset policy allows a refresh. Small clock offsets remain
significant beside very large lifetimes. Remaining-duration queries retain small positive
countdowns, round to the nearest float, and report zero once the duration has elapsed; `Infinite`
effects have no tracked countdown. Clock sampling
still follows Unity's `Time.time`, so expiry occurs on the first sampled frame at or after the
lifetime, and a clock moving backward extends the countdown.

**Effect Manipulation:**

```csharp
// Refresh an effect's duration
if (effectHandler.RefreshEffect(effectHandle))
{
    Debug.Log("Effect duration refreshed");
}

// Refresh effect ignoring reapplication policy
effectHandler.RefreshEffect(effectHandle, ignoreReapplicationPolicy: true);
```

## FAQ

Q: Should I use an Attribute for CurrentHealth?

- **No!** Use Attributes for values primarily modified by the effects system (MaxHealth, Speed, AttackDamage). CurrentHealth is modified by multiple systems (combat, healing, regeneration) and should be a regular field. See "Understanding Attributes: What to Model and What to Avoid" section above for details. Mixing direct mutations with effect modifications causes state conflicts and save/load bugs.

Q: Why didn't I get an `EffectHandle`?

- `ApplyEffect` returns `null` for an instant change or a refusal. [Use `TryApplyEffect`](#which-applications-return-a-handle) to tell them apart.

Q: Do modifications stack across multiple effects?

- Yes. Each `Attribute` applies all active modifications ordered by action: Addition → Multiplication → Override.

Q: How do I remove just one instance of an effect?

- Keep the `EffectHandle` and call `handle.Remove()` or pass it to `RemoveEffect(handle)`.

Q: Can a callback remove or re-apply an effect while that effect is being removed?

- Yes. See [Removal Is Two-Phase](#removal-is-two-phase) above. The handle is detached before any callback runs, so removing it again is a no-op, queries report it inactive, and reapplying can produce a new independent handle while the handler is alive.

Q: Two systems apply the same tag. Who owns removal?

- The tag is reference‑counted. Each application increments the count; removal decrements it. The tag is removed when the count reaches 0.

Q: When should I use tags vs. checking stats?

- Use tags to represent categorical states (e.g., Stunned/Poisoned/Invulnerable) independent of numeric values. Check stats for numeric thresholds or calculations.

Q: How do I check if an effect modifies a specific attribute?

- Use `effect.ModifiesAttribute("AttributeName")` to check if an effect contains modifications for a specific attribute, or `effect.GetModifications("AttributeName", buffer)` to retrieve all modifications for that attribute.

Q: How do I query tag counts or check multiple tags at once?

- Use `TryGetTagCount(tag, out int count)` to get the active count for a tag, `HasAllTags(tags)` to check if all tags are active, or `HasNoneOfTags(tags)` to check if none are active.

## Troubleshooting

- Attribute name doesn’t apply
  - Ensure the `attribute` field matches a public/private `Attribute` field name on an `AttributesComponent` subclass.
  - Regenerate the Attribute Metadata Cache to update editor dropdowns.

- Effect didn’t clean up cosmetics
  - Confirm `RequiresInstance` is set correctly and components either clean up themselves (`CleansUpSelf`) or are destroyed by `EffectHandler`.

- Duration didn’t refresh on reapplication
  - Set `resetDurationOnReapplication = true` on the `AttributeEffect`.

- "defines periodic or behaviour data but is Instant"
  - An `Instant` effect returns no handle, so its `periodicEffects` and `behaviors` can never run.
    Either give the effect a `Duration`/`Infinite` duration type or clear those lists. The message
    appears in the Inspector when the effect is edited, and once per effect on the first
    application.

- "has an unassigned CosmeticEffectData entry"
  - A slot in the effect's `Cosmetic Effects` list is empty. Empty slots cannot be instanced and are
    skipped; remove the slot or assign a prefab.

- A saved attribute loads without its buff
  - JSON keeps the written `CurrentValue`; Unity serialization recalculates from the base value.
    See [Saving and Loading an Attribute](#saving-and-loading-an-attribute).

## Advanced Scenarios: Beyond Buffs and Debuffs

While the Effects System handles traditional buff/debuff mechanics well, it can also be used to build **capability systems** that drive complex gameplay decisions across your entire codebase. This section explores advanced patterns that use tags extensively for architectural purposes.

### Understanding the Capability Pattern

**The Problem with Flags:**

Many developers start with hardcoded boolean flags:

```csharp
// ❌ OLD WAY: Scattered boolean flags
public class PlayerController : MonoBehaviour
{
    public bool isInvulnerable;
    public bool canDash;
    public bool hasDoubleJump;
    public bool isInvisible;
    // 50+ booleans later...

    void TakeDamage(float damage)
    {
        if (isInvulnerable) return;
        // ...
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space) && canDash)
            Dash();
    }
}

// Problems:
// 1. Every system needs direct references to check flags
// 2. Adding temporary effects requires custom timers
// 3. Multiple sources granting same capability = conflicts
// 4. No centralized place to see what capabilities exist
// 5. Difficult to debug "why can't I do X?"
```

**The Solution - Tag-Based Capabilities:**

```csharp
// ✅ NEW WAY: Tag-based capability system
public class PlayerController : MonoBehaviour
{
    void TakeDamage(float damage)
    {
        // Any system can grant "Invulnerable" tag
        if (this.HasTag("Invulnerable")) return;
        // ...
    }

    void Update()
    {
        // Check capability before allowing action
        if (Input.GetKeyDown(KeyCode.Space) && this.HasTag("CanDash"))
            Dash();
    }
}

// Benefits:
// 1. Decoupled - systems query tags, don't need direct references
// 2. Multiple sources work automatically (reference-counted)
// 3. Temporary effects are free - just apply/remove tag
// 4. Debuggable - inspect TagHandler to see all active tags
// 5. Designer-friendly - add capabilities via ScriptableObjects
```

### When to Use This Pattern

✅ **Well-suited for:**

- **State management** - "Stunned", "Invisible", "Invulnerable", "Flying"
- **Capability gating** - "CanDash", "CanDoubleJump", "CanCastSpells"
- **System coordination** - "InCombat", "InCutscene", "InDialogue"
- **Permission systems** - "HasQuestItem", "UnlockedArea", "CompletedTutorial"
- **AI behavior** - "Aggressive", "Fleeing", "Alerted", "Patrolling"
- **Complex gameplay** - "Burning", "Wet", "Electrified" (element interactions)

❌ **Not ideal for:**

- **Simple one-off checks** - If you only check in one place, a boolean is fine
- **Continuous numeric values** - Use Attributes for health, speed, damage
- **Performance-critical inner loops** - Cache tag checks outside hot paths

### Pattern 1: Invulnerability System

**The Problem:** Many different sources need to grant invulnerability (power-ups, cutscenes, dash moves, debug mode). Without tags, you need complex logic to track all sources.

**The Solution:**

```csharp
// === Setup (done once by programmer) ===

// 1. Create invulnerability effects as ScriptableObjects
// DashInvulnerability.asset:
//   - durationType: Duration (0.3 seconds)
//   - effectTags: ["Invulnerable", "Dashing"]
//   - cosmeticEffects: flash sprite white

// PowerStarInvulnerability.asset:
//   - durationType: Duration (10 seconds)
//   - effectTags: ["Invulnerable", "PowerStar"]
//   - cosmeticEffects: rainbow sparkles + music

// DebugInvulnerability.asset:
//   - durationType: Infinite
//   - effectTags: ["Invulnerable", "Debug"]
//   - cosmeticEffects: debug overlay

// === Usage (everywhere in codebase) ===

// Combat system
public class CombatSystem : MonoBehaviour
{
    public void TakeDamage(GameObject target, float damage)
    {
        // One simple check - doesn't care WHY they're invulnerable
        if (target.HasTag("Invulnerable"))
        {
            Debug.Log("Target is invulnerable!");
            return;
        }

        // Apply damage...
    }
}

// Player dash ability
public class DashAbility : MonoBehaviour
{
    [SerializeField] private AttributeEffect dashInvulnerability;

    public void Dash()
    {
        // Grant 0.3s of invulnerability during dash
        this.ApplyEffect(dashInvulnerability);
        // Automatically removed after 0.3s
    }
}

// Debug menu
public class DebugMenu : MonoBehaviour
{
    [SerializeField] private AttributeEffect debugInvulnerability;
    private EffectHandle? debugHandle;

    public void ToggleInvulnerability()
    {
        if (debugHandle.HasValue)
        {
            player.RemoveEffect(debugHandle.Value);
            debugHandle = null;
        }
        else
        {
            debugHandle = player.ApplyEffect(debugInvulnerability);
        }
    }
}

// Cutscene controller
public class CutsceneController : MonoBehaviour
{
    [SerializeField] private AttributeEffect cutsceneInvulnerability;
    private EffectHandle? cutsceneHandle;

    void StartCutscene()
    {
        // Prevent player from taking damage during cutscenes
        cutsceneHandle = player.ApplyEffect(cutsceneInvulnerability);
    }

    void EndCutscene()
    {
        if (cutsceneHandle.HasValue)
            player.RemoveEffect(cutsceneHandle.Value);
    }
}

// AI system
public class EnemyAI : MonoBehaviour
{
    void ChooseTarget()
    {
        // Don't waste time attacking invulnerable targets
        List<GameObject> validTargets = allTargets
            .Where(t => !t.HasTag("Invulnerable"))
            .ToList();

        // Attack closest valid target...
    }
}
```

**Why This Works:**

- ✅ **Multiple sources** - Dash, power-ups, debug mode all grant invulnerability independently
- ✅ **Reference-counted** - All sources must end before invulnerability is removed
- ✅ **Decoupled** - The combat system doesn't know about dash, debug, or cutscene systems
- ✅ **Designer-friendly** - Create new invulnerability sources without code changes
- ✅ **Debuggable** - Inspect TagHandler to see exactly why someone is invulnerable

**Common Pitfall to Avoid:**

```csharp
// ❌ DON'T: Check multiple specific tags
if (target.HasTag("DashInvulnerable") ||
    target.HasTag("PowerStarInvulnerable") ||
    target.HasTag("DebugInvulnerable"))
{
    // Now you need to update this everywhere you add a new invulnerability source!
}

// ✅ DO: Check one general capability tag
if (target.HasTag("Invulnerable"))
{
    // Works with all current and future invulnerability sources
}
```

### Pattern 2: Complex AI Decision-Making

**The Problem:** AI needs to make decisions based on complex state (player stealth, environmental conditions, buffs, etc.). Without a unified system, you end up with brittle if/else chains.

**The Solution:**

```csharp
// === Setup effects that grant capability tags ===

// Stealth.asset:
//   - effectTags: ["Invisible", "Stealthy"]
//   - modifications: (none - just tags)

// InWater.asset:
//   - effectTags: ["Wet", "Swimming"]
//   - modifications: Speed × 0.5

// OnFire.asset:
//   - effectTags: ["Burning", "OnFire"]
//   - modifications: Health + (-5 per second)

// === AI uses tags to make sound decisions ===

public class EnemyAI : MonoBehaviour
{
    public void UpdateAI()
    {
        GameObject player = FindPlayer();

        // 1. Visibility checks
        if (player.HasTag("Invisible"))
        {
            // Can't see invisible targets - use last known position
            PatrolToLastKnownPosition();
            return;
        }

        // 2. Threat assessment
        if (player.HasTag("Invulnerable") && player.HasTag("PowerStar"))
        {
            // Player is powered up - flee!
            Flee(player.transform.position);
            return;
        }

        // 3. Environmental awareness
        if (this.HasTag("Burning"))
        {
            // On fire - prioritize finding water
            GameObject water = FindNearestWater();
            if (water != null)
            {
                MoveTowards(water.transform.position);
                return;
            }
        }

        // 4. Tactical decisions
        if (player.HasTag("Stunned") || player.HasTag("Slowed"))
        {
            // Player is vulnerable - aggressive pursuit
            AggressiveAttack(player);
            return;
        }

        // 5. Element interactions
        if (this.HasTag("Wet") && player.HasTag("ElectricWeapon"))
        {
            // We're wet and player has electric weapon - dangerous!
            MaintainDistance(player, minDistance: 10f);
            return;
        }

        // Default behavior
        ChaseAndAttack(player);
    }

    // Helper: Check multiple conditions easily
    bool CanEngageInCombat()
    {
        // Can't fight if we're stunned, fleeing, or in a cutscene
        return !this.HasTag("Stunned") &&
               !this.HasTag("Fleeing") &&
               !this.HasTag("InCutscene");
    }
}
```

**Why This Works:**

- ✅ **Readable** - AI logic is self-documenting ("if player is invisible")
- ✅ **Extensible** - Add new capabilities without modifying AI code
- ✅ **Composable** - Combine multiple tags for complex conditions
- ✅ **Testable** - Apply tags in tests to verify AI behavior
- ✅ **Designer-friendly** - Designers can create new effects that AI automatically responds to

### Pattern 3: Permission and Unlock Systems

**The Problem:** Games have many gated systems (abilities, areas, features). Tracking all unlockables with individual booleans becomes unwieldy.

**The Solution:**

```csharp
// === Setup unlock effects ===

// UnlockDoubleJump.asset:
//   - durationType: Infinite (permanent unlock)
//   - effectTags: ["CanDoubleJump", "HasUpgrade"]

// QuestKeyItem.asset:
//   - durationType: Infinite
//   - effectTags: ["HasKeyItem", "CanEnterDungeon"]

// TutorialComplete.asset:
//   - durationType: Infinite
//   - effectTags: ["TutorialComplete", "CanAccessMultiplayer"]

// === Usage throughout game systems ===

// Ability system
public class PlayerAbilities : MonoBehaviour
{
    void Update()
    {
        // Jump
        if (Input.GetKeyDown(KeyCode.Space))
        {
            if (isGrounded)
            {
                Jump();
            }
            // Double jump only works if unlocked
            else if (this.HasTag("CanDoubleJump") && !hasUsedDoubleJump)
            {
                Jump();
                hasUsedDoubleJump = true;
            }
        }

        // Dash
        if (Input.GetKeyDown(KeyCode.LeftShift))
        {
            if (this.HasTag("CanDash"))
            {
                Dash();
            }
            else
            {
                ShowMessage("Unlock dash ability first!");
            }
        }
    }
}

// Level gate
public class DungeonGate : MonoBehaviour
{
    void OnTriggerEnter2D(Collider2D other)
    {
        GameObject player = other.gameObject;

        if (player.HasTag("HasKeyItem"))
        {
            // Has the key - open gate
            OpenGate();
        }
        else
        {
            // Missing key - show hint
            ShowMessage("You need the Ancient Key to enter.");
        }
    }
}

// UI system
public class MainMenuUI : MonoBehaviour
{
    [SerializeField] private Button multiplayerButton;

    void Update()
    {
        // Disable multiplayer until tutorial is complete
        multiplayerButton.interactable = player.HasTag("TutorialComplete");
    }
}

// Save system
public class SaveSystem : MonoBehaviour
{
    public SaveData CreateSaveData(GameObject player)
    {
        // Save all permanent unlocks
        var saveData = new SaveData
        {
            unlockedAbilities = new List<string>()
        };

        // Check all capability tags
        if (player.HasTag("CanDoubleJump"))
            saveData.unlockedAbilities.Add("DoubleJump");

        if (player.HasTag("CanDash"))
            saveData.unlockedAbilities.Add("Dash");

        if (player.HasTag("HasKeyItem"))
            saveData.unlockedAbilities.Add("KeyItem");

        return saveData;
    }

    public void LoadSaveData(GameObject player, SaveData saveData)
    {
        // Reapply permanent unlocks
        foreach (string ability in saveData.unlockedAbilities)
        {
            AttributeEffect unlock = LoadUnlockEffect(ability);
            player.ApplyEffect(unlock);
        }
    }
}
```

**Why This Works:**

- ✅ **Persistent** - Infinite duration effects work like permanent flags
- ✅ **Serializable** - Easy to save/load by checking tags
- ✅ **Discoverable** - Inspect TagHandler to see all unlockables
- ✅ **No hardcoded strings** - Create unlock effects as assets
- ✅ **Prevents duplication** - Reference-counting handles multiple unlock sources

### Pattern 4: Elemental Interaction Systems

**The Problem:** Complex element systems (wet + electric = shock, burning + ice = extinguish) require tracking multiple states and their interactions.

**The Solution:**

```csharp
// === Setup element effects ===

// Wet.asset:
//   - durationType: Duration (10 seconds)
//   - effectTags: ["Wet", "ConductsElectricity"]
//   - cosmeticEffects: water drips

// Burning.asset:
//   - durationType: Duration (5 seconds)
//   - effectTags: ["Burning", "OnFire"]
//   - modifications: Health + (-5 per second)
//   - cosmeticEffects: fire particles

// Frozen.asset:
//   - durationType: Duration (3 seconds)
//   - effectTags: ["Frozen", "Immobilized"]
//   - modifications: Speed × 0

// Electrified.asset:
//   - durationType: Duration (4 seconds)
//   - effectTags: ["Electrified", "Stunned"]
//   - modifications: Speed × 0

// === Interaction system ===

public class ElementalInteractions : MonoBehaviour
{
    [SerializeField] private AttributeEffect wetEffect;
    [SerializeField] private AttributeEffect burningEffect;
    [SerializeField] private AttributeEffect frozenEffect;
    [SerializeField] private AttributeEffect electrifiedEffect;

    public void OnEnvironmentalEffect(GameObject target, string effectType)
    {
        switch (effectType)
        {
            case "Water":
                // Apply wet
                target.ApplyEffect(wetEffect);

                // Water puts out fire
                if (target.HasTag("Burning"))
                {
                    target.RemoveEffects(target.GetHandlesWithTag("Burning"));
                    CreateSteamParticles(target.transform.position);
                }
                break;

            case "Fire":
                // Fire dries wet targets
                if (target.HasTag("Wet"))
                {
                    target.RemoveEffects(target.GetHandlesWithTag("Wet"));
                    CreateSteamParticles(target.transform.position);
                }
                else
                {
                    // Set on fire if dry
                    target.ApplyEffect(burningEffect);
                }
                break;

            case "Ice":
                // Ice freezes wet targets (stronger effect)
                if (target.HasTag("Wet"))
                {
                    target.ApplyEffect(frozenEffect);
                    target.RemoveEffects(target.GetHandlesWithTag("Wet"));
                }
                break;

            case "Electric":
                // Electric shocks wet targets
                if (target.HasTag("Wet"))
                {
                    // Extra damage and stun
                    target.ApplyEffect(electrifiedEffect);
                    target.TakeDamage(20f); // Bonus damage
                    CreateElectricParticles(target.transform.position);
                }
                break;
        }
    }

    public float CalculateElementalDamageMultiplier(GameObject attacker, GameObject target)
    {
        float multiplier = 1f;

        // Fire does extra damage to frozen targets (they thaw)
        if (attacker.HasTag("FireWeapon") && target.HasTag("Frozen"))
            multiplier *= 1.5f;

        // Electric does massive damage to wet targets
        if (attacker.HasTag("ElectricWeapon") && target.HasTag("Wet"))
            multiplier *= 2.0f;

        // Ice does extra damage to burning targets (extinguish)
        if (attacker.HasTag("IceWeapon") && target.HasTag("Burning"))
            multiplier *= 1.5f;

        return multiplier;
    }
}
```

**Why This Works:**

- ✅ **Composable** - Elements interact naturally through tags
- ✅ **Discoverable** - All active elements visible in TagHandler
- ✅ **Designer-friendly** - Create new elements without code changes
- ✅ **Debuggable** - See the exact element state at any moment
- ✅ **Extensible** - Add new elements and interactions easily

### Pattern 5: State Machine Replacement

**The Problem:** Traditional state machines become complex with many states and transitions. Tags can represent state more flexibly.

**Traditional Approach:**

```csharp
// ❌ OLD WAY: Rigid state machine
public enum PlayerState
{
    Idle,
    Walking,
    Running,
    Jumping,
    Attacking,
    Stunned,
    // What if player is jumping AND attacking?
    // What if player is attacking AND stunned?
    // Need combinatorial explosion of states!
}

private PlayerState currentState;

void Update()
{
    switch (currentState)
    {
        case PlayerState.Stunned:
            // Can't do anything when stunned
            return;

        case PlayerState.Attacking:
            // Can't move while attacking
            // But what if we want to allow movement during some attacks?
            break;

        // 50 more cases...
    }
}
```

**Tag-Based Approach:**

```csharp
// ✅ NEW WAY: Flexible tag-based state
void Update()
{
    // States can overlap naturally
    bool isGrounded = CheckGrounded();
    bool isMoving = Input.GetAxis("Horizontal") != 0;

    // Check capabilities, not rigid states
    if (this.HasTag("Stunned") || this.HasTag("Frozen"))
    {
        // Can't act while crowd-controlled
        return;
    }

    // Movement
    if (isMoving && !this.HasTag("Immobilized"))
    {
        Move();

        // Can attack while moving (if not attacking already)
        if (Input.GetButtonDown("Fire1") && !this.HasTag("Attacking"))
        {
            Attack();
        }
    }

    // Jumping
    if (Input.GetButtonDown("Jump") && isGrounded)
    {
        if (this.HasTag("CanJump") && !this.HasTag("Jumping"))
        {
            Jump();
        }
    }

    // Special abilities
    if (Input.GetButtonDown("Dash"))
    {
        if (this.HasTag("CanDash") && !this.HasTag("Dashing"))
        {
            Dash();
        }
    }
}

// Actions apply tags to themselves
void Attack()
{
    // Apply "Attacking" tag for duration of attack
    this.ApplyEffect(attackingEffect); // 0.5s duration
    // Play animation...
}

void Dash()
{
    // Apply multiple tags during dash
    this.ApplyEffect(dashingEffect);
    // Effect grants: ["Dashing", "Invulnerable", "FastMovement"]
    // All removed automatically after duration
}
```

**Why This Works:**

- ✅ **Composable** - Multiple states can be active simultaneously
- ✅ **Flexible** - Easy to add conditional behavior based on tags
- ✅ **No spaghetti** - Avoid complex state transition logic
- ✅ **Self-documenting** - Tag names describe what's happening
- ✅ **Designer-friendly** - Add new states via ScriptableObjects

### Pattern 6: Debugging and Cheat Codes

**The Problem:** Debug tools and cheat codes need to temporarily grant capabilities without affecting production code.

**The Solution:**

```csharp
public class DebugConsole : MonoBehaviour
{
    [SerializeField] private AttributeEffect godModeEffect;
    [SerializeField] private AttributeEffect noclipEffect;
    [SerializeField] private AttributeEffect unlockAllEffect;

    private Dictionary<string, EffectHandle?> activeDebugEffects = new();

    void Update()
    {
        // God mode (invulnerable + infinite resources)
        if (Input.GetKeyDown(KeyCode.F1))
        {
            ToggleDebugEffect("GodMode", godModeEffect);
        }

        // Noclip (fly through walls)
        if (Input.GetKeyDown(KeyCode.F2))
        {
            ToggleDebugEffect("Noclip", noclipEffect);
        }

        // Unlock all abilities
        if (Input.GetKeyDown(KeyCode.F3))
        {
            ApplyDebugEffect("UnlockAll", unlockAllEffect);
        }
    }

    void ToggleDebugEffect(string name, AttributeEffect effect)
    {
        if (activeDebugEffects.TryGetValue(name, out EffectHandle? handle) && handle.HasValue)
        {
            player.RemoveEffect(handle.Value);
            activeDebugEffects.Remove(name);
            Debug.Log($"Debug: {name} OFF");
        }
        else
        {
            EffectHandle? newHandle = player.ApplyEffect(effect);
            activeDebugEffects[name] = newHandle;
            Debug.Log($"Debug: {name} ON");
        }
    }

    void ApplyDebugEffect(string name, AttributeEffect effect)
    {
        player.ApplyEffect(effect);
        Debug.Log($"Debug: Applied {name}");
    }
}

// GodMode.asset:
//   - durationType: Infinite
//   - effectTags: ["Invulnerable", "InfiniteResources", "Debug"]
//   - modifications: Health × 999, Stamina × 999

// Noclip.asset:
//   - durationType: Infinite
//   - effectTags: ["Noclip", "Flying", "Debug"]
//   - cosmeticEffects: ghost transparency

// UnlockAll.asset:
//   - durationType: Infinite
//   - effectTags: ["CanDoubleJump", "CanDash", "CanWallJump", "Debug"]
```

**Why This Works:**

- ✅ **Non-invasive** - Debug code doesn't pollute production code
- ✅ **Discoverable** - Inspect TagHandler to see active debug effects
- ✅ **Reusable** - Same effects can be used by actual gameplay
- ✅ **Safe** - Easy to ensure debug effects don't ship (check for "Debug" tag)

### Comparison to Other Approaches

| Approach               | Pros                                    | Cons                                                  |
| ---------------------- | --------------------------------------- | ----------------------------------------------------- |
| **Boolean Flags**      | Simple, fast                            | Not composable, hard to debug, scattered              |
| **Enums**              | Type-safe, clear options                | Rigid, can't combine states                           |
| **Bitflags**           | Combinable, fast                        | Limited to 64 states, not designer-friendly           |
| **State Machines**     | Structured, predictable                 | Complex with many states, rigid transitions           |
| **Tag System (this!)** | Flexible, composable, designer-friendly | Slightly slower than booleans, strings less type-safe |

**When to Use Tags vs Attributes:**

| Use Case                 | Solution                      | Example                                 |
| ------------------------ | ----------------------------- | --------------------------------------- |
| **Binary state**         | Tag                           | "Invulnerable", "CanDash"               |
| **Numeric value**        | Attribute                     | Health, Speed, Damage                   |
| **Temporary state**      | Tag with Duration             | "Stunned" for 3 seconds                 |
| **Stacking bonuses**     | Attribute with Multiplication | Speed × 1.5 from multiple haste effects |
| **Category membership**  | Tag                           | "Enemy", "Friendly", "Neutral"          |
| **Resource management**  | Attribute                     | Stamina, Mana                           |
| **Permission/unlock**    | Tag with Infinite duration    | "CanEnterDungeon", "TutorialComplete"   |
| **Complex interactions** | Multiple Tags                 | "Wet" + "Electrified" = shocked         |

### Best Practices for Capability Systems

1. **Namespace your tags** - Use prefixes to avoid conflicts

   ```csharp
   // ✅ Good: Clear categories
   "Status_Stunned"
   "Ability_CanDash"
   "Quest_HasKeyItem"
   "Element_Burning"

   // ❌ Bad: Ambiguous
   "Stunned"  // Status or ability?
   "Fire"     // On fire or has fire weapon?
   ```

2. **Create tag constants** - Avoid string typos

   ```csharp
   public static class GameplayTags
   {
       // States
       public const string Invulnerable = "Invulnerable";
       public const string Stunned = "Stunned";
       public const string Invisible = "Invisible";

       // Capabilities
       public const string CanDash = "CanDash";
       public const string CanDoubleJump = "CanDoubleJump";

       // Elements
       public const string Burning = "Burning";
       public const string Wet = "Wet";
       public const string Frozen = "Frozen";
   }

   // Usage
   if (player.HasTag(GameplayTags.Invulnerable))
   {
       // Compiler will catch typos!
   }
   ```

3. **Document tag meanings** - Keep a central registry

   ```csharp
   /// Tags Registry
   /// ===================================
   /// Invulnerable - Cannot take damage from any source
   /// Stunned - Cannot perform any actions (move, attack, cast)
   /// InCombat - Currently engaged in combat (prevents resting, saving)
   /// Invisible - Cannot be seen by AI or targeted
   /// CanDash - Has unlocked dash ability
   /// CanDoubleJump - Has unlocked double jump ability
   /// Wet - Conducts electricity, prevents fire, can be frozen
   /// Burning - Takes fire damage over time, can ignite others
   ```

4. **Use effect tags for multiple purposes**

   ```csharp
   // effectTags serve multiple purposes:
   // - Internal organization (removable via GetHandlesWithTag + RemoveEffects)
   // - Gameplay queries (checked via HasTag)
   // - Effect identification and categorization

   // Example effect:
   // HastePotion.asset:
   //   - effectTags: ["Haste", "Potion", "Buff", "MovementBuff"]
   //   - Use "Haste" for gameplay queries (player.HasTag("Haste"))
   //   - Use "Potion" for finding/removing all potions
   //   - Use "Buff" for UI categorization
   ```

5. **Test tag combinations** - Verify interactions work correctly

   ```csharp
   [Test]
   public void TestInvulnerability_MultipleSourcesStack()
   {
       GameObject player = CreateTestPlayer();

       // Apply invulnerability from two sources
       EffectHandle? dash = player.ApplyEffect(dashInvulnerability);
       EffectHandle? powerup = player.ApplyEffect(powerupInvulnerability);

       Assert.IsTrue(player.HasTag("Invulnerable"));

       // Remove one source - should still be invulnerable
       player.RemoveEffect(dash.Value);
       Assert.IsTrue(player.HasTag("Invulnerable"));

       // Remove second source - now vulnerable
       player.RemoveEffect(powerup.Value);
       Assert.IsFalse(player.HasTag("Invulnerable"));
   }
   ```

## Performance Notes

- Attribute field discovery is cached (and can be precomputed by the Attribute Metadata Cache generator).
- Tag queries provide overloads for lists to minimize allocations; prefer `IReadOnlyList<string>` overloads in hot paths.
- Cosmetics can be a significant cost; prefer shared presenters when possible.
- An `AttributeEffect` authoring mistake is reported once per effect, not once per application.

---

Related:

- README section: "Effects, Attributes, and Tags"
- Attribute Metadata Cache (Editor Tools) for dropdowns and performance

## Odin Base Configuration

With the `odininspector` package installed, `AttributeEffect` inherits from Odin’s
`SerializedScriptableObject`. Add `WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES` to
**Player Settings > Other Settings > Scripting Define Symbols** for each build
target to use Unity’s `ScriptableObject` base instead. This also switches both
singleton families to Unity bases while keeping Odin drawers available.
Changing this setting requires recompilation.

Before switching existing assets, migrate any fields that rely on Odin serialization
to Unity-supported representations. See [Odin migration](../../guides/odin-migration-guide.md)
and [singleton configuration](../utilities/singletons.md#odin-compatibility).
