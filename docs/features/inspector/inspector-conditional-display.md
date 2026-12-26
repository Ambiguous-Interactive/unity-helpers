# Inspector Conditional Display (WShowIf)

**Show or hide fields dynamically based on runtime values.**

The `[WShowIf]` attribute creates dynamic inspector layouts that adapt to field values without writing custom PropertyDrawers. Perfect for reducing clutter, creating a contextual UI, and guiding designers toward valid configurations.

---

## Table of Contents

- [Basic Usage](#basic-usage)
- [Comparison Operators](#comparison-operators)
- [Supported Types](#supported-types)
- [Advanced Features](#advanced-features)
- [Best Practices](#best-practices)
- [Examples](#examples)

---

## Basic Usage

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public class WeaponConfig : MonoBehaviour
{
    public bool isRanged;

    [WShowIf(nameof(isRanged))]
    public float projectileSpeed = 10f;  // Only visible when isRanged == true

    [WShowIf(nameof(isRanged), inverse: true)]
    public float meleeRange = 2f;  // Only visible when isRanged == false
}
```

![Toggling isRanged checkbox and fields appearing/disappearing](../../images/inspector/conditional/basic-conditional-usage.gif)

> **Warning:** `[WShowIf(nameof(flag), true)]` shows the field while `flag` is **false**. A `bool` right
> after the name is `inverse`, not the value to match.

| You want the field to show while | Write                                    |
| -------------------------------- | ---------------------------------------- |
| `flag` is true                   | `[WShowIf(nameof(flag))]`                |
| `flag` is false                  | `[WShowIf(nameof(flag), inverse: true)]` |

---

## Parameters

```csharp
[WShowIf(string conditionField, params object[] expectedValues)]
[WShowIf(string conditionField, bool inverse, params object[] expectedValues)]
[WShowIf(string conditionField, WShowIfComparison comparison, params object[] expectedValues)]
[WShowIf(string conditionField, bool inverse, WShowIfComparison comparison, params object[] expectedValues)]
```

- `conditionField`: the field, property or method to evaluate
- `inverse`: `true` turns the result around
- `comparison`: how to compare, `Equal` by default
- `expectedValues`: the values to compare with

`conditionField` must contain a nonblank member name; null, empty, or whitespace-only names
throw `ArgumentException` when the attribute is constructed. Use `nameof` for direct members.
The name is preserved exactly, so whitespace around a member name is not trimmed.

For a field in a nested class, struct, list or array element, each condition first looks for a member on
the object that owns the field. A local computed property or method takes precedence over a serialized
field with the same name on the component or asset. If the local object has no such member, the
condition looks on the component or asset instead.

In Odin, a condition on a list or array controls the whole collection. By default, Unity applies the
attribute to each element. In a custom Unity inspector, call `WShowIfPropertyDrawer.ShouldShowProperty`
on the collection before drawing it. Fields inside each element still use that element's own values first.

---

## Comparison Operators

<!-- doc-sample: compiles -->

```csharp
public enum WShowIfComparison
{
    Equal,                  // ==
    NotEqual,               // !=
    GreaterThan,            // >
    GreaterThanOrEqual,     // >=
    LessThan,               // <
    LessThanOrEqual,        // <=
    IsNull,                 // == null
    IsNotNull,              // != null
    IsNullOrEmpty,          // string.IsNullOrEmpty or collection.Count == 0
    IsNotNullOrEmpty        // !string.IsNullOrEmpty and collection.Count > 0
}
```

---

### Equal / NotEqual

<!-- doc-sample: compiles -->

```csharp
public enum WeaponType { Melee, Ranged, Magic }

public WeaponType weaponType;

[WShowIf(nameof(weaponType), WShowIfComparison.Equal, WeaponType.Ranged)]
public int ammoCapacity = 30;

[WShowIf(nameof(weaponType), WShowIfComparison.NotEqual, WeaponType.Melee)]
public float castTime = 1f;  // Visible for Ranged or Magic
```

![Enum dropdown changing and different fields appearing](../../images/inspector/conditional/slightly-advanced-conditional-usage.gif)

---

### Numeric Comparisons

<!-- doc-sample: compiles -->

```csharp
public class Ability : ScriptableObject { }

[Range(0, 100)]
public int playerLevel = 1;

[WShowIf(nameof(playerLevel), WShowIfComparison.GreaterThan, 5)]
public Ability specialAbility;

[WShowIf(nameof(playerLevel), WShowIfComparison.GreaterThanOrEqual, 10)]
public Ability ultimateAbility;

[WShowIf(nameof(playerLevel), WShowIfComparison.LessThan, 5)]
public string tutorialMessage = "Level up to unlock abilities";
```

![Level slider showing fields appearing at different thresholds](../../images/inspector/conditional/player-level-filter.gif)

---

### Null Checks

<!-- doc-sample: compiles -->

```csharp
public GameObject targetPrefab;

[WShowIf(nameof(targetPrefab), WShowIfComparison.IsNotNull)]
public int spawnCount = 1;

[WShowIf(nameof(targetPrefab), WShowIfComparison.IsNull)]
public string warningMessage = "Assign a prefab to spawn!";
```

![Assigning prefab and spawn count field appearing](../../images/inspector/conditional/null-checks.gif)

---

### Collection Checks

<!-- doc-sample: compiles -->

```csharp
public List<GameObject> enemies;

[WShowIf(nameof(enemies), WShowIfComparison.IsNotNullOrEmpty)]
public float spawnInterval = 2f;

[WShowIf(nameof(enemies), WShowIfComparison.IsNullOrEmpty)]
public string hint = "Add enemies to the list";
```

---

## Supported Types

### Boolean

<!-- doc-sample: compiles -->

```csharp
public bool enableFeature;

[WShowIf(nameof(enableFeature))]
public float featurePower = 1.0f;
```

---

### Numeric (int, float, double, byte, short, long, etc.)

<!-- doc-sample: compiles -->

```csharp
public float health = 100f;

[WShowIf(nameof(health), WShowIfComparison.LessThanOrEqual, 30f)]
public Color lowHealthColor = Color.red;
```

---

### Enum

<!-- doc-sample: compiles -->

```csharp
public enum Difficulty { Easy, Normal, Hard }

public Difficulty difficulty;

[WShowIf(nameof(difficulty), WShowIfComparison.Equal, Difficulty.Hard)]
public float hardModeMultiplier = 2.5f;
```

---

### String

String values retain their literal contents. `IsNullOrEmpty` treats whitespace-only strings
as nonempty, `IsNotNullOrEmpty` accepts them, and equality compares them without trimming.

<!-- doc-sample: compiles -->

```csharp
public string playerName;

[WShowIf(nameof(playerName), WShowIfComparison.IsNotNullOrEmpty)]
public Sprite playerAvatar;

[WShowIf(nameof(playerName), WShowIfComparison.Equal, "admin")]
public bool debugMode;
```

---

### UnityEngine.Object (GameObject, Component, ScriptableObject, etc.)

<!-- doc-sample: compiles -->

```csharp
public AudioSource audioSource;

[WShowIf(nameof(audioSource), WShowIfComparison.IsNotNull)]
public AudioClip soundEffect;
```

---

### Collections (List, Array, IEnumerable)

<!-- doc-sample: compiles -->

```csharp
public GameObject[] spawnPoints;

[WShowIf(nameof(spawnPoints), WShowIfComparison.IsNotNullOrEmpty)]
public GameObject enemyPrefab;
```

---

## Advanced Features

### Inverse Logic

<!-- doc-sample: compiles -->

```csharp
public bool useCustomColor;

// Show when useCustomColor == false
[WShowIf(nameof(useCustomColor), inverse: true)]
public string colorPreset = "Default";

// Show when useCustomColor == true
[WShowIf(nameof(useCustomColor))]
public Color customColor = Color.white;
```

---

### Multiple Expected Values

<!-- doc-sample: compiles -->

```csharp
public enum GameState { MainMenu, Playing, Paused, GameOver }

public GameState state;

// Show when state is Playing OR Paused
[WShowIf(nameof(state), WShowIfComparison.Equal, GameState.Playing, GameState.Paused)]
public float gameTimer;

// Show when state is MainMenu OR GameOver
[WShowIf(nameof(state), WShowIfComparison.Equal, GameState.MainMenu, GameState.GameOver)]
public string menuText;
```

---

### Stacking Conditions

<!-- doc-sample: compiles -->

```csharp
public bool isEnabled;
public int level;

// Both conditions must be true (AND logic)
[WShowIf(nameof(isEnabled))]
[WShowIf(nameof(level), WShowIfComparison.GreaterThan, 5)]
public float advancedDamage;
```

**Note:** The field shows only when every `[WShowIf]` on it allows that (AND logic). For OR logic, name
one property that combines the conditions, as in
[Multiple Conditions Not Working](#multiple-conditions-not-working).

---

### Properties and Methods

<!-- doc-sample: compiles -->

```csharp
public class Enemy : MonoBehaviour
{
    public float health = 100f;

    // Property (computed)
    public bool IsAlive => health > 0f;

    // Show when IsAlive == true
    [WShowIf(nameof(IsAlive))]
    public float damageResistance = 0.5f;

    // Method (no parameters)
    public bool ShouldShowDebug() => Application.isEditor && Debug.isDebugBuild;

    [WShowIf(nameof(ShouldShowDebug))]
    public string debugInfo;
}
```

**Supported:**

- Instance fields, including private fields declared on a base class
- Readable instance properties without index parameters
- Non-generic, parameterless instance methods that return a value. If a method has overloads, only this form is eligible.

Keep getters and methods free of side effects. The Inspector can read them during both layout and repaint.
If a getter or method throws, Unity and Odin report a warning and ignore that condition for the draw.
Other conditions on the same field can still hide it. The Inspector retries the failing member on later draws.

---

## Best Practices

### 1. Use for Contextual Fields

```csharp
// ✅ GOOD: Fields only relevant in specific contexts
public enum AbilityType { Passive, Active, Toggle }

public AbilityType abilityType;

[WShowIf(nameof(abilityType), WShowIfComparison.Equal, AbilityType.Active)]
public float cooldown = 5f;

[WShowIf(nameof(abilityType), WShowIfComparison.Equal, AbilityType.Toggle)]
public float energyDrainPerSecond = 10f;

// ❌ BAD: Hiding core settings
[WShowIf(nameof(advancedMode))]
public float maxHealth = 100f;  // Always needed, shouldn't hide!
```

---

### 2. Provide Hints When Hidden

```csharp
// ✅ GOOD: Show hint when condition is false
public GameObject weaponPrefab;

[WShowIf(nameof(weaponPrefab), WShowIfComparison.IsNull)]
public string hint = "⚠️ Assign a weapon prefab above";

[WShowIf(nameof(weaponPrefab), WShowIfComparison.IsNotNull)]
public int weaponDamage = 10;

// ❌ BAD: No indication why fields are missing
[WShowIf(nameof(weaponPrefab), WShowIfComparison.IsNotNull)]
public int weaponDamage = 10;  // User may not realize they need to assign prefab
```

---

### 3. Avoid Deep Nesting

<!-- doc-sample: compiles -->

```csharp
// ✅ GOOD: Flat conditions
public bool featureA;
public bool featureB;

[WShowIf(nameof(featureA))]
public float settingA;

[WShowIf(nameof(featureB))]
public float settingB;

// ❌ BAD: Overly complex dependencies
public bool enableAdvanced;
public bool enableExperimental;
public bool enableDangerous;

[WShowIf(nameof(enableAdvanced))]
[WShowIf(nameof(enableExperimental))]
[WShowIf(nameof(enableDangerous))]
public float obscureSetting;  // Too many hoops to jump through!
```

---

### 4. Use Enums for Multi-State UI

```csharp
// ✅ GOOD: Clean enum-based visibility
public enum InputMode { Keyboard, Gamepad, Touch }

public InputMode inputMode;

[WShowIf(nameof(inputMode), WShowIfComparison.Equal, InputMode.Keyboard)]
public KeyCode actionKey = KeyCode.Space;

[WShowIf(nameof(inputMode), WShowIfComparison.Equal, InputMode.Gamepad)]
public string gamepadButton = "A";

[WShowIf(nameof(inputMode), WShowIfComparison.Equal, InputMode.Touch)]
public Vector2 touchRegion = new Vector2(100, 100);

// ❌ BAD: Boolean spaghetti
public bool useKeyboard;
public bool useGamepad;

[WShowIf(nameof(useKeyboard))]
public KeyCode actionKey;  // What if both are true?

[WShowIf(nameof(useGamepad))]
public string gamepadButton;
```

---

## Examples

### Example 1: Weapon Configuration

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public class Weapon : MonoBehaviour
{
    public enum WeaponType { Melee, Ranged, Magic }

    public WeaponType weaponType;

    [WShowIf(nameof(weaponType), WShowIfComparison.Equal, WeaponType.Melee)]
    public float meleeRange = 2f;

    [WShowIf(nameof(weaponType), WShowIfComparison.Equal, WeaponType.Melee)]
    public float swingSpeed = 1f;

    [WShowIf(nameof(weaponType), WShowIfComparison.Equal, WeaponType.Ranged)]
    public GameObject projectilePrefab;

    [WShowIf(nameof(weaponType), WShowIfComparison.Equal, WeaponType.Ranged)]
    public int maxAmmo = 30;

    [WShowIf(nameof(weaponType), WShowIfComparison.Equal, WeaponType.Magic)]
    public float manaCost = 15f;

    [WShowIf(nameof(weaponType), WShowIfComparison.Equal, WeaponType.Magic)]
    public ParticleSystem spellEffect;
}
```

![Switching weapon types and seeing different fields](../../images/inspector/conditional/weapon-switching.gif)

---

### Example 2: AI Configuration

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public class AIController : MonoBehaviour
{
    public bool enableAI = true;

    [WShowIf(nameof(enableAI), inverse: true)]
    public string disabledMessage = "AI is disabled";

    [WShowIf(nameof(enableAI))]
    public float detectionRange = 10f;

    [WShowIf(nameof(enableAI))]
    public float attackRange = 2f;

    [WShowIf(nameof(enableAI))]
    public bool canFlee = true;

    [WShowIf(nameof(canFlee))]
    [WShowIf(nameof(enableAI))]
    public float fleeHealthThreshold = 0.3f;
}
```

---

### Example 3: Level-Based Progression

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public sealed class Ability : ScriptableObject { }

public class PlayerProgression : MonoBehaviour
{
    public int level = 1;

    [WShowIf(nameof(level), WShowIfComparison.LessThan, 5)]
    public string beginnerTip = "Complete quests to level up";

    [WShowIf(nameof(level), WShowIfComparison.GreaterThanOrEqual, 5)]
    public Ability specialAbility;

    [WShowIf(nameof(level), WShowIfComparison.GreaterThanOrEqual, 10)]
    public Ability advancedAbility;

    [WShowIf(nameof(level), WShowIfComparison.GreaterThanOrEqual, 20)]
    public Ability ultimateAbility;

    [WShowIf(nameof(level), WShowIfComparison.GreaterThanOrEqual, 20)]
    public GameObject legendaryWeapon;
}
```

---

### Example 4: Multiplayer Settings

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public class MultiplayerConfig : MonoBehaviour
{
    public bool isHost = false;

    [WShowIf(nameof(isHost))]
    public int maxPlayers = 4;

    [WShowIf(nameof(isHost))]
    public string serverPassword;

    [WShowIf(nameof(isHost), inverse: true)]
    public string serverAddress = "localhost";

    [WShowIf(nameof(isHost), inverse: true)]
    public int serverPort = 7777;
}
```

---

### Example 5: Graphics Quality

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public class GraphicsSettings : MonoBehaviour
{
    public enum QualityLevel { Low, Medium, High, Ultra }

    public QualityLevel quality = QualityLevel.Medium;

    [WShowIf(nameof(quality), WShowIfComparison.GreaterThanOrEqual, QualityLevel.Medium)]
    public bool enableShadows = true;

    [WShowIf(nameof(quality), WShowIfComparison.GreaterThanOrEqual, QualityLevel.High)]
    public bool enableReflections = true;

    [WShowIf(nameof(quality), WShowIfComparison.Equal, QualityLevel.Ultra)]
    public bool enableRayTracing = false;

    [WShowIf(nameof(quality), WShowIfComparison.Equal, QualityLevel.Ultra)]
    public int antiAliasingLevel = 8;
}
```

---

## Troubleshooting

### Field Not Showing

**Problem:** Field doesn't appear when a condition should be true

**Solutions:**

1. Check field name spelling in `conditionField` parameter
2. Look in the Console for an error that names the condition (see [Condition Field Not Found](#condition-field-not-found))
3. Test with `inverse: true` to see if logic is inverted
4. Use `WShowIfComparison.Equal` explicitly instead of relying on default

---

### Condition Field Not Found

**Problem:** Error: "Failed to resolve conditional member 'X' on Y while evaluating 'X'."

**Solutions:**

1. Ensure the condition field exists and is spelled correctly
2. Check for a member of the same name on the nested object or its base classes, including private members
3. For properties, ensure they have a getter
4. For methods, ensure they take no parameters and return a value

---

### Multiple Conditions Not Working

**Problem:** Stacking `[WShowIf]` doesn't work as expected

**Behavior:** Stacked attributes create AND logic (all must be true)

**For OR logic:** Use a helper property

<!-- doc-sample: compiles -->

```csharp
public bool condition1;
public bool condition2;

public bool EitherCondition => condition1 || condition2;

[WShowIf(nameof(EitherCondition))]
public float myField;
```

---

## See Also

- **[Inspector Overview](./inspector-overview.md)** - Complete inspector features overview
- **[Inspector Grouping Attributes](./inspector-grouping-attributes.md)** - WGroup layouts
- **[Inspector Selection Attributes](./inspector-selection-attributes.md)** - Dropdowns and toggles
- **[Editor Tools Guide](../editor-tools/editor-tools-guide.md)** - Other editor utilities

---

**Next Steps:**

- Add conditional visibility to reduce inspector clutter
- Combine with `[WGroup]` for organized, dynamic layouts
- Use enums to create mode-based UIs
- Experiment with numeric comparisons for level/threshold-based features
