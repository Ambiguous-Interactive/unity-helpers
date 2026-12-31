# Core Math & Extensions

## TL;DR: Why Use These

- Small helpers that fix everyday math and Unity annoyances: safe modulo, wrapped indices, approximate equality, bounds math, color utilities, and more.
- Copy/paste examples and diagrams show intent; use as building blocks in hot paths.

This guide summarizes the math primitives and extension helpers in this package and shows how to apply them effectively, with examples, performance notes, and practical scenarios.

Contents

- [Numeric helpers](#numeric-helpers): Positive modulo, wrapped arithmetic, approximate equality, clamping
  - [Second-order springs](#second-order-springs) for motion that follows a target
- [Geometry](#geometry): Lines, ranges, parabolas, point-in-polygon, polyline simplification
- [Unity extensions](#unity-extensions): Rect/Bounds conversions, RectTransform bounds, camera bounds, bounds aggregation
- [Color utilities](#color-utilities): Averaging (LAB/HSV/Weighted/Dominant), hex conversion
- [Collections](#collections): IEnumerable helpers, buffering, infinite sequences
- [Strings](#strings): Casing, encoding/decoding, distance
- [Direction helpers](#directions): Enum conversions and operations
- [Enum helpers](#enum-helpers): Zero-allocation flag checks, cached names, display names
- [Random generators](#random-generators): Weighted selection, vector generation, subset sampling
- [Async/Coroutine interop](#asynccoroutine-interop): Bridge Unity AsyncOperation with async/await
- [Best Practices](#best-practices)

<a id="numeric-helpers"></a>

## Numeric Helpers

`WallMath.IsFinite` checks `float`, `double`, `Vector2`, `Vector3`, `Vector4`, and `Color` values.
The same overloads work as extensions, such as `position.IsFinite()`. Vectors require every
component to be finite. Colors include alpha by default; `color.IsFinite(includeAlpha: false)`
checks RGB only. NaN and either infinity return false; finite extremes and subnormal values remain
valid. These checks allocate no managed memory.

- Positive modulo and wrap-around arithmetic
  - Use `PositiveMod` to ensure non-negative modulo results for indices and cyclic counters.
  - Use `WrappedAdd`/`WrappedIncrement` for ring buffer indexes and cursor navigation.
  - Both come in `int`, `long`, `float` and `double`, so an angle or a normalized phase wraps with the
    same call a ring-buffer cursor does. Every one of them returns a value in `[0, max)` for any
    input, including sums that overflow their own type.

Example:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Helper;

int i = -1;
i = i.PositiveMod(5); // 4
i = i.WrappedAdd(2, 5); // 1

float angle = -30f;
float normalized = angle.PositiveMod(360f); // 330f

float heading = 350f;
heading = heading.WrappedAdd(20f, 360f); // 10f

double phase = 0.9;
phase = phase.WrappedAdd(0.2, 1.0); // 0.1
```

Diagram (wrap-around on a ring of size 5):

```text
Index:   0   1   2   3   4
           ↖           ↙
            \  +2 from 4  => 1

Start at 4, add 2 → 6 → 6 % 5 = 1
```

- Approximate equality
  - `float.Approximately(rhs, tolerance)` and `double.Approximately` add a magnitude-scaled fudge factor.

Example:

<!-- doc-sample: compiles -->

```csharp
bool close = 0.1f.Approximately(0.10001f, 0.0001f); // true
```

- Generic `Clamp`
  - `Clamp<T>(min, max)` works for any `IComparable<T>`.

### Second-order springs

A spring follows a moving target and can overshoot it. Use `SecondOrderFloat` for a single
value, `SecondOrderVector2` or `SecondOrderVector3` for a position and `SecondOrderAngle`
for a heading in degrees. Store the spring in a mutable field so its position, velocity
and previous target persist between frames. A new spring starts at zero. Call `Reset`
once to start elsewhere.

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Math;

SecondOrderSettings tuning = new(3f, 0.3f, 0.5f);
SecondOrderVector2 follower = default;
follower.Reset(Vector2.zero);

// First frame of a target moving right at 3 units per second.
Vector2 next = follower.Step(tuning, 0.1f, new Vector2(0.3f, 0f));
// next.x is about 0.139336
```

You can share one serializable `SecondOrderSettings` instance across many springs. Each
property limits its value when read, leaving the serialized value intact. NaN uses the
default. Infinities use the nearest limit.

| Setting     | Range        | Default | Effect                                                                    |
| ----------- | ------------ | ------- | ------------------------------------------------------------------------- |
| `Frequency` | 0.01–1000 Hz | 3 Hz    | Higher frequencies follow the target faster.                              |
| `Damping`   | 0–100        | 1       | Zero sustains oscillation, 1 is critical and higher values settle slowly. |
| `Response`  | -10 to 10    | 0       | With damping, negative values pull back and positive values react sooner. |

`Step` takes seconds and returns the new position. The three-argument overload assumes
the target moved in a straight line from its previous sample over that time. With constant
velocity and unchanged tuning, subdividing the same path gives the same result up to
rounding. **A sampled jump spans the first frame**, so its result depends on frame length.
For example, start at zero and use the tuning above for a tenth of a second. Compare one
step with ten or a hundred equal steps covering that same interval. The table shows the
spring's final position.

| Target                                | One step | Ten steps | A hundred steps |
| ------------------------------------- | -------: | --------: | --------------: |
| Moves uniformly from 0 to 0.3         | 0.139336 |  0.139336 |        0.139336 |
| First sample is 1 and stays there     | 0.464453 |  0.988548 |        1.035946 |
| Held at 1 with explicit zero velocity | 0.953979 |  0.953979 |        0.953979 |

Expand a serialized `SecondOrderSettings` field in the Inspector to preview a step
from 0 to 1. The curve shows the spring position. The gold line marks the target at 1.
Try a negative `Response` with some damping to see the spring pull back before it rises.
The axes adjust to fit the motion, so check the time at the right when you change
`Frequency`. An asterisk means the preview uses a runtime limit or default. It leaves
the saved numbers alone. If the selected objects have different settings, the Inspector
shows **Mixed settings** in place of a single curve.

The preview follows the middle row of the table. It calls the three-argument
`SecondOrderFloat.Step` with a target of 1 for 120 equal intervals. The first interval
covers the jump. Divide the displayed duration by 120 to get the frame length.
Resizing the Inspector leaves the sample times unchanged.

If you know the target velocity in units per second, pass it as a fourth argument.
It defines a straight segment ending at the target. Both overloads save that endpoint
for the next sample and allocate no managed memory after warmup.

- `Reset(rest)` snaps to a new position, clears velocity and starts the next segment there.
- `Kick(velocity)` adds an impulse without moving the target.
- `Confine(lowest, highest)` clamps each component and removes only outward velocity at a limit.
  Inverted limits leave the spring unchanged.
- `SecondOrderAngle` wraps positions into `[0, 360)` and uses the shortest arc between samples.
  A half turn goes in the positive direction. Supply degrees per second to follow complete turns.
  Each step also uses the shortest offset to the target. If the spring falls more than half a turn
  behind, a new sample can change which direction it follows. Use `Confine(350f, 370f)` to allow
  ten degrees on either side of zero.

Keep the tuning steady when comparing frame rates. Abruptly switching between very low and very
high frequencies with little damping can amplify rounding errors over many turns.

Missing settings, nonpositive time and nonfinite motion inputs leave the spring unchanged.
A step that overflows resets the whole spring to its target. A kick that overflows has no effect.

<a id="geometry"></a>

### Restart Schedules (`Sequences`)

`Sequences.Luby` returns the 1-based Luby restart multiplier, a power of two:
1, 1, 2, 1, 1, 2, 4, 1, and so on. It suits search restarts and retry schedules whose run-time
distribution is unknown. The span overload fills a precomputed schedule once.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Helper;

long second = Sequences.Luby(2); // 1
long seventh = Sequences.Luby(7); // 4
Span<long> schedule = stackalloc long[8];
Sequences.Luby(schedule); // 1, 1, 2, 1, 1, 2, 4, 1
```

`Luby` returns `0` for an index below one. `Sequences.TryLuby` returns `false` and a zero value,
so callers can distinguish the sentinel without an exception.

## Geometry

### Line2D: 2D line segment operations

**Why it exists:** Provides 2D line segment math for collision detection, ray-casting, and geometric queries.

**When to use:**

- Ray-casting for bullets, lasers, or line-of-sight checks
- Detecting if paths cross obstacles
- Click detection near edges or borders
- Finding closest points on paths or walls

**When NOT to use:**

- For 3D geometry (use Line3D instead)
- For curves or arcs (lines are always straight)

Example:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Math;
var a = new Line2D(new Vector2(0,0), new Vector2(2,0));
var b = new Line2D(new Vector2(1,-1), new Vector2(1,1));
bool hit = a.Intersects(b); // true
```

Diagram (segment intersection):

```text
y↑           b.to (1,1)
 |             │
 |             │  b
 |   a ────────┼────────▶ x
 |         (1,0)×  ← intersection
 |             │
 |             │
 +─────────────┼────────
               b.from (1,-1)
```

**Getting the exact intersection point:**

```csharp
var wall = new Line2D(new Vector2(0, 0), new Vector2(10, 0));
var ray = new Line2D(playerPos, targetPos);

if (wall.TryGetIntersectionPoint(ray, out Vector2 hitPoint))
{
    // Spawn bullet impact effect at exact hitPoint
    Instantiate(sparksPrefab, hitPoint, Quaternion.identity);
}
```

**Circle intersection (bullets hitting circular enemies):**

`Intersects` answers whether any part of the segment is inside or on the circle. Use
`TryGetIntersectionPoint` when you need the first point on the circumference, ordered from
`bulletStart` toward `bulletEnd`. A path wholly inside the circle intersects its area but does not
cross its circumference.
`TryGetIntersectionPoint` rejects negative radii, while `Intersects` compares against the squared
radius, so a negative radius behaves like its absolute value.

```csharp
var bulletPath = new Line2D(bulletStart, bulletEnd);
var enemy = new Circle(enemyPosition, enemyRadius);

if (bulletPath.TryGetIntersectionPoint(enemy, out Vector2 hitPoint))
{
    impactEffect.transform.position = hitPoint;
    enemy.TakeDamage(bulletDamage);
}
```

**Closest point on line (snapping to paths):**

```csharp
var path = new Line2D(pathStart, pathEnd);
Vector2 snappedPosition = path.ClosestPointOnLine(mouseWorldPos);
// Use for UI snapping, path following, or grid alignment
```

**Performance tip:** Use `DistanceSquaredToPoint` instead of `DistanceToPoint` when comparing distances (avoids expensive square root):

```csharp
// Fast distance comparison (no sqrt)
float distSq = line.DistanceSquaredToPoint(point);
if (distSq < thresholdSquared)
{
    // Point is within threshold
}
```

---

### Line3D: 3D line segment operations

**Why it exists:** Extends Line2D concepts to 3D space for sphere intersection, bounding box clipping, and skew line distance.

**When to use:**

- 3D ray-casting for weapons, lasers, or grappling hooks
- Visibility checks between 3D objects
- Cable/rope collision detection
- Finding closest approach between moving objects

**When NOT to use:**

- For 2D games (use Line2D instead)
- For complex curved paths (lines are always straight)

Basic operations:

```csharp
using WallstopStudios.UnityHelpers.Core.Math;

var ray = new Line3D(gunBarrel.position, hitPoint);
var enemyBounds = new BoundingBox3D(enemy.bounds);

// Check if ray hits enemy bounding box
if (ray.Intersects(enemyBounds))
{
    enemy.TakeDamage(bulletDamage);
}
```

**Closest points between two 3D lines (skew lines):**

_Problem:_ In 3D, two lines might not actually intersect (imagine two pipes that pass by each other). This finds the closest approach.

```csharp
var ropeA = new Line3D(ropeAStart, ropeAEnd);
var ropeB = new Line3D(ropeBStart, ropeBEnd);

if (ropeA.TryGetClosestPoints(ropeB, out Vector3 pointOnA, out Vector3 pointOnB))
{
    float separation = Vector3.Distance(pointOnA, pointOnB);
    if (separation < 0.1f)
    {
        // Ropes are touching or tangled
    }
}
```

**Sphere intersection (force fields, explosions):**

```csharp
var laserBeam = new Line3D(laserStart, laserEnd);
var shield = new Sphere(shieldCenter, shieldRadius);

if (laserBeam.Intersects(shield))
{
    float distance = laserBeam.DistanceToSphere(shield);
    // distance == 0 means line passes through sphere
    // distance > 0 means line misses sphere
}
```

---

### Comparing shapes: `Equals` is exact, `ApproximatelyEquals` is not

`Circle`, `Sphere`, `Line2D` and `Line3D` compare every component exactly, so anything `Equals`
reports equal also shares a hash code and survives a `Dictionary` or `HashSet` round trip. An
approximate `Equals` cannot: the hash would still be computed from the exact bits, and a value could
vanish from the set it had just been added to.

For a shape that was computed rather than authored, state the tolerance:

```csharp
Circle measured = FitCircle(samples);
Circle expected = new Circle(new Vector2(5f, 10f), 3f);

bool close = measured.ApproximatelyEquals(expected, 1e-4f);
```

Every component -- both centre axes and the radius, or every endpoint coordinate -- must agree within
the tolerance, and the tolerance is the whole of the permitted difference: nothing proportional to
the magnitudes is added on top, so `tolerance: 0f` is an exact comparison whether the values are near
zero or near a million. A negative, infinite, or NaN tolerance is not a comparison anyone meant to
make, so it returns `false` rather than being coerced to something.

A non-finite component -- an infinite radius, a NaN endpoint -- compares exactly instead. Identical
infinities are approximately equal and mismatched ones never are, so a shape is always approximately
equal to itself.

---

### Range<T>: Numeric ranges with flexible boundaries

**Why it exists:** Solves the "is this value in a valid range" problem with clear, readable code and support for different boundary conditions.

**When to use:**

- Validating user input (is health between 0-100?)
- Time windows (is this event during business hours?)
- Array bounds checking with custom inclusivity
- Overlap detection (do these time slots conflict?)

**When NOT to use:**

- For single comparisons (just use `if (x >= min && x <= max)`)
- When you don't care about boundary inclusivity

Example:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Math;
var r = Range<int>.Inclusive(0, 10);
bool inside = r.Contains(10); // true (10 is included)
```

**Choosing the right inclusivity:**

<!-- doc-sample: compiles -->

```csharp
// [0, 10] - both endpoints included (closed interval)
var healthRange = Range<int>.Inclusive(0, 10);
healthRange.Contains(0);  // true
healthRange.Contains(10); // true

// [0, 10) - start included, end excluded (common for indices)
var arrayRange = Range<int>.InclusiveExclusive(0, 10);
arrayRange.Contains(0);  // true
arrayRange.Contains(10); // false (typical for array[0..10))

// (0, 1) - neither endpoint included (open interval)
var normalized = Range<float>.Exclusive(0f, 1f);
normalized.Contains(0f); // false
normalized.Contains(0.5f); // true
normalized.Contains(1f); // false
```

**Overlap detection:**

<!-- doc-sample: compiles -->

```csharp
var morningShift = Range<int>.Inclusive(9, 13);  // 9am-1pm
var afternoonShift = Range<int>.Inclusive(13, 17); // 1pm-5pm

bool conflict = morningShift.Overlaps(afternoonShift); // true (overlap at 1pm)

var morningWithoutEnd = Range<int>.InclusiveExclusive(9, 13);
bool halfOpenConflict = morningWithoutEnd.Overlaps(afternoonShift); // false

var openWindow = Range<float>.Exclusive(0f, 1f);
bool sameWindow = openWindow.Overlaps(openWindow); // true
```

Touching intervals overlap only when both include the shared endpoint. A zero-width interval
contains a point only when both ends are inclusive; other zero-width intervals and inverted
public bounds never overlap. The comparison uses endpoint ordering without searching for
representable values between distinct bounds of an arbitrary `T`.

**Date ranges:**

```csharp
var january = Range<DateTime>.Inclusive(
    new DateTime(2025, 1, 1),
    new DateTime(2025, 1, 31)
);

if (january.Contains(someDate))
{
    // Event happened in January
}
```

---

### Parabola: Projectile trajectories and smooth curves

**Why it exists:** Provides parabolic math for projectile motion, jump arcs, and smooth animation curves without writing quadratic equations by hand.

**When to use:**

- Throwing/shooting projectiles (grenades, arrows, basketballs)
- Character jump arcs
- Camera dolly movements along smooth paths
- Particle fountain effects

**When NOT to use:**

- For straight-line motion (use Vector3.Lerp)
- For complex curves with multiple peaks (parabola has only one peak)
- When gravity/physics simulation is already handling it

Example:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Math;

var p = new Parabola(maxHeight: 5f, length: 10f);
if (p.TryGetValueAtNormalized(0.5f, out float y))
{
    // y == 5 (at the peak)
}
```

Diagram (normalized parabola):

```text
y↑          * vertex (0.5, 5)
 |        *
 |      *
 |    *
 |  *
 |*           *
 +────────*────────▶ x (t from 0..1)
 0        0.5       1
```

**Custom coefficients (when you have a specific equation):**

<!-- doc-sample: compiles -->

```csharp
// Create parabola from equation y = -0.5x² + 5x
var p = Parabola.FromCoefficients(a: -0.5f, b: 5f, length: 10f);
```

**Performance tip:** Use `GetValueAtUnchecked` when you know the input is in range (skips bounds checking):

```csharp
// In a tight loop updating many projectiles
for (int i = 0; i < projectiles.Length; i++)
{
    float x = projectiles[i].distanceTraveled;
    if (x >= 0 && x <= parabola.Length)
    {
        float y = parabola.GetValueAtUnchecked(x); // No bounds check
        projectiles[i].position.y = y;
    }
}
```

Construction requires positive finite height and length, and finite nonzero coefficients that fit
in `float`. `FromCoefficients` also rejects nonfinite coefficients and unrepresentable heights.
Intermediate arithmetic uses `double` so large finite dimensions do not overflow prematurely.
Coefficient validation allows rounding proportional to the endpoint terms at large scales.
The `TryGetValueAt` methods return `false` with a `NaN` output for nonfinite coordinates, out-of-range
positions or a nonfinite result. `GetValueAtUnchecked` retains unchecked arithmetic and may return
`NaN` or infinity.

**Normalized vs Absolute coordinates:**

```csharp
// Normalized: Use when working with 0-1 interpolation (animations)
float t = animationTime / totalDuration; // 0-1
parabola.TryGetValueAtNormalized(t, out float y);

// Absolute: Use when working with world-space coordinates
float worldX = transform.position.x;
parabola.TryGetValueAt(worldX, out float worldY);
```

---

### Point-in-Polygon: Test if points are inside shapes

**Why it exists:** Detects whether a point lies inside an irregular polygon, solving the "did the player click this shape" problem.

**When to use:**

- Click detection in irregular UI shapes or game zones
- Testing if characters are inside territory boundaries
- Checking if waypoints are in walkable areas
- Testing if 3D points project inside mesh faces

**When NOT to use:**

- For circles (use `Vector2.Distance(point, center) <= radius`)
- For rectangles (use `Rect.Contains`)
- For complex 3D volumes (use Collider.bounds or raycasts)

**Important:** This uses the ray-casting algorithm: it counts how many times a ray from the point crosses polygon edges. Odd count = inside, even count = outside.

2D polygon test:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Math;

Vector2[] zoneShape = new Vector2[]
{
    new(0, 0), new(10, 0), new(10, 5), new(5, 10), new(0, 5)
};

Vector2 clickPos = Camera.main.ScreenToWorldPoint(Input.mousePosition);

if (PointPolygonCheck.IsPointInsidePolygon(clickPos, zoneShape))
{
    Debug.Log("Clicked inside the zone!");
}
```

3D polygon with plane projection:

<!-- doc-sample: compiles -->

```csharp
// Test if 3D point is inside a 3D triangle (projects onto plane)
Vector3[] triangleFace = new Vector3[]
{
    new(0, 0, 0), new(5, 0, 0), new(2.5f, 5, 0)
};
Vector3 faceNormal = Vector3.forward; // Must be normalized

Vector3 testPoint = new Vector3(2.5f, 2f, 1f); // Will project onto z=0 plane

if (PointPolygonCheck.IsPointInsidePolygon(testPoint, triangleFace, faceNormal))
{
    Debug.Log("Point projects inside triangle");
}
```

**Zero-allocation version for hot paths:**

```csharp
// Use ReadOnlySpan to avoid heap allocations
Span<Vector2> vertices = stackalloc Vector2[4]
{
    new(0, 0), new(1, 0), new(1, 1), new(0, 1)
};

bool inside = PointPolygonCheck.IsPointInsidePolygon(clickPos, vertices);
// No GC allocations when using ReadOnlySpan
```

**Edge cases to know:**

- Points exactly on polygon edges may return inconsistent results (floating-point precision issues)
- Assumes simple (non-self-intersecting) polygons
- Winding order (clockwise vs counter-clockwise) doesn't matter
- For 3D: all polygon vertices must be coplanar for accurate results

---

- Polyline simplification (Douglas–Peucker)
  - `Simplify` (float epsilon) and `SimplifyPrecise` (double tolerance) reduce vertex count while preserving shape.
  - When a destination list is supplied to `SimplifyPrecise`, the result uses that list even for
    null, empty, one-point, or two-point inputs. Both methods also accept the input list as the
    destination, replacing its contents with the simplified path.
  - `SimplifyPrecise` leaves out points with a `NaN` or infinite coordinate between the first and
    last point.

Example:

```csharp
using WallstopStudios.UnityHelpers.Core.Helper;
List<Vector2> simplified = LineHelper.Simplify(points, epsilon: 0.1f);
```

Diagram (original vs simplified):

```text
Original:     *----*--*---*--*-----*
Simplified:   *-----------*--------*

Fewer vertices within epsilon of the original polyline.
```

Visual:
![Polyline Simplification](../../images/utilities/math/polyline-simplify.svg)

Convex hull (monotone chain / Jarvis examples used by helpers):

```text
Points:     ·  ·   ·
          ·      ·   ·
            ·  ·

Hull:     ┌───────────┐
          │           │
          └───────┬───┘
                  └─┐
```

Visual:
![Convex Hull](../../images/spatial/convex-hull.svg)

Edge Cases Gallery

![Geometry Edge Cases](../../images/utilities/math/geometry-edge-cases.svg)

<a id="unity-extensions"></a>

## Unity Extensions

- Rect/Bounds conversions, RectTransform world bounds
- Camera `OrthographicBounds`
- Bounds aggregation from collections
- Pointer coordinates across overlay, camera, and world-space canvases
- RectTransform-to-collider synchronization and density-aware drag thresholds
- Sprites referenced by an `AnimationClip`, with or without their curve bindings (editor-only)

Example:

```csharp
Rect r = rectTransform.GetWorldRect();
Bounds view = Camera.main.OrthographicBounds();
```

### Pointer Coordinates

`TryGetWorldPoint` and `TryGetLocalPoint` resolve a `PointerEventData` position for a
`RectTransform`. A valid current raycast on that exact rectangle wins, followed by its press
raycast; hits on other objects are ignored. The world helper returns the hit and the local helper
transforms it into the target rectangle's coordinates. Otherwise, the screen position is clamped
to the visible display and projected onto the rectangle. A target canvas uses its own world camera
ahead of any camera from a different pointer hit. Screen Space - Overlay canvases ignore raycast
world positions and use Unity's camera-free conversion.

For a world-space canvas without an assigned camera, pass a fallback camera:

```csharp
if (eventData.TryGetLocalPoint(panel, gameplayCamera, out Vector2 localPoint))
{
    handle.anchoredPosition = localPoint;
}
```

The fallback overloads use the canvas camera, the target's press and current raycast module
cameras, the press and enter event cameras, the supplied fallback, then `Camera.main`.
An overlay canvas still uses no camera. Destroyed cameras are skipped. The original overloads
keep their existing camera selection and do not search for `Camera.main`.

```csharp
public void OnDrag(PointerEventData eventData)
{
    if (eventData.TryGetLocalPoint(panel, out Vector2 localPoint))
    {
        handle.anchoredPosition = localPoint;
    }
}
```

Both methods return `false` for a missing event or rectangle, a non-finite raycast hit, or a screen
conversion that cannot reach the rectangle's plane. Their output is the default vector on failure.

### UI Bounds and Drag Thresholds

`RectTransform.TrySyncBoxCollider2D` copies the rectangle's local size and pivot-derived center to a
`BoxCollider2D` on the same GameObject. It changes only the collider's `size` and `offset`, and
returns `false` when either Unity object is missing or destroyed or belongs to a different object.

`UnityExtensions.CalculatePixelDragThreshold` scales a baseline threshold above the reference DPI
without reducing it on low-density or unreported displays. Use the wrapper to apply the current
display's value:

```csharp
eventSystem.TryApplyPixelDragThresholdForCurrentDpi(baseThreshold: 10);
```

Fractional results round to the nearest integer using midpoint-to-even. Invalid DPI and reference
values preserve the non-negative baseline, and an overflowing result is clamped to `int.MaxValue`.

<a id="sprites-from-an-animationclip"></a>

### Sprites from an AnimationClip

Editor-only. `GetSpritesFromClip()` yields every sprite a clip references, in binding then keyframe
order. That is the right answer when a clip drives one renderer, and the wrong one when it drives
several: a clip animating a **child's** `SpriteRenderer` is indistinguishable from one animating the
root's, so measuring the returned sprites in the root's local space produces a plausible, wrong
result rather than an empty one.

`GetSpriteFramesFromClip()` keeps the binding, so the caller can tell them apart:

```csharp
foreach ((EditorCurveBinding binding, Sprite sprite) in clip.GetSpriteFramesFromClip())
{
    Debug.Log($"{binding.path}/{binding.propertyName} -> {sprite.name}");
}
```

When you only want one object's frames, filter at the call instead:

```csharp
// The root's SpriteRenderer, which is what UnityExtensions.SpriteBindingProperty names.
IEnumerable<Sprite> frames = clip.GetSpritesFromClip(
    string.Empty,
    UnityExtensions.SpriteBindingProperty,
    typeof(SpriteRenderer)
);

// A child, by its transform path relative to the animated root.
IEnumerable<Sprite> childFrames = clip.GetSpritesFromClip("Shadow");
```

A `null` filter matches anything, so `GetSpritesFromClip(null, null, null)` is the unfiltered walk.
`type` is matched exactly: a subclass of the type you name does not match.
Filters reject unrelated bindings before loading their keyframe arrays. Enumeration
remains deferred: edits made before enumeration are visible, and each enumeration
reads the current clip. Results retain binding and keyframe order, including repeated sprites.

Diagrams:

- RectTransform world rect (axis-aligned bounds of rotated UI):

```text
   • corner         ┌───────────────┐
      ╲             │   AABB (r)    │
       ╲  rotated   │   ┌──────┐    │
        ╲ rectangle │  ╱│ UI  ╱│    │
         •          │ ╱ └────╱─┘    │
                    └───────────────┘
```

- Orthographic camera bounds (centered on camera):

```text
            ┌──────── view (Bounds) ────────┐
            │           height=2*size      │
            │         ┌────────────────┐    │
   near ───▶│         │   camera FOV   │    │◀── far
            │         └────────────────┘    │
            └────────────────────────────────┘
```

<a id="ui-toolkit-extensions"></a>

## UI Toolkit Extensions

`VisualElementExtensions` answers two questions UI Toolkit leaves to the caller.

### Is this element actually drawn?

```csharp
if (!menuRoot.IsShown())
{
    return;
}
```

`IsShown()` walks to the root, because `display: None` removes a whole subtree: an element with its
own `DisplayStyle.Flex` under a hidden ancestor is not drawn, and asking only the element answers
`true`. It walks `element.hierarchy.parent` rather than `element.parent`, because the second one is
the _logical_ tree. On Unity `6000.4.6f1`, a child added to a `ScrollView` is three links
from it in the hierarchy and one link from it logically, and `display` applies down the hierarchy,
so the logical walk skips containers that can hide the child.

`IsShown()` reads the inline style the caller assigned, which is immediate. `IsShownResolved()`
reads `resolvedStyle`, which takes USS into account but is produced by the panel's style pass. Both
walk to the root: `resolvedStyle.display` is **not** inherited, so hiding an ancestor leaves every
descendant still reporting `Flex`.

### Where is keyboard focus, and did my `Focus()` do anything?

```csharp
if (!closeButton.TryFocus())
{
    // Focus() would have returned silently here.
}

VisualElement focused = panelRoot.FocusedElement();
bool mine = focused.IsWithin(panelRoot);
```

`Focus()` reports nothing: called on an element with no focus controller (one detached from a
panel, or one that is not focusable), it returns having done nothing. `TryFocus()` asks the panel
afterwards and returns the answer. A descendant counts, because `delegatesFocus` makes a container
hand focus to a child.

`IsWithin()` exists because Unity's own `VisualElement.Contains` is **strict**:
`element.Contains(element)` is `false`. The question "is the focused element one of mine" has to
answer yes when the focused element _is_ the one you own, so use `IsWithin` for that and `Contains`
when you specifically want strict descent.

| Method                      | Answers                                                              |
| --------------------------- | -------------------------------------------------------------------- |
| `element.IsShown()`         | Nothing on the hierarchy chain has an inline `display: None`         |
| `element.IsShownResolved()` | The same, through `resolvedStyle` (USS included, needs a style pass) |
| `element.IsWithin(scope)`   | `element` is `scope` or sits beneath it                              |
| `element.FocusedElement()`  | The panel's focused element, or `null` off-panel                     |
| `element.TryFocus()`        | Focus was requested **and** landed on it or inside it                |

<a id="color-utilities"></a>

## Color Utilities

- Averaging methods:
  - LAB: perceptually accurate
  - HSV: preserves vibrancy
  - Weighted: luminance-aware
  - Dominant: bucket-based mode

Example:

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;
Color avg = sprite.GetAverageColor(ColorAveragingMethod.LAB);
string html = avg.ToHex();
```

Alpha and backdrop helpers keep the RGB channels independent from opacity:

```csharp
Color faded = color.ScaleAlpha(0.5f);        // half the existing alpha
Color opaque = color.WithAlpha(1f);          // replace the alpha
Color overCard = color.BlendOver(card, 0.6f); // blend toward card, keep color's alpha
```

`BlendOver` lerps linear values and converts back to gamma when the project uses the Linear color
space. At `0` it returns the backdrop's RGB, and at `1` it returns the foreground's RGB. The
foreground's alpha is preserved in every case. It reads `QualitySettings.activeColorSpace`, so call
it on the main thread.

Dominant color example (bucket-based):

```csharp
// Emphasize palette extraction (posterized sprites, UI swatches)
var dominant = pixels.GetAverageColor(ColorAveragingMethod.Dominant, alphaCutoff: 0.05f);
```

Diagram (dominant buckets):

```text
RGB space buckets → counts
 [R][G][B] …  [R+Δ][G][B]  …  [R][G+Δ][B]  …
          ↑ pick max bucket centroid as dominant
```

<a id="8-bit-channels-and-normalized-floats"></a>

### 8-bit Channels and Normalized Floats

`ColorQuantization` is the one place a `Color` channel becomes a `Color32` channel and back. Three
operations look interchangeable and are not, which is the mistake described in
[Should you normalize RGB values by 255 or 256?](https://30fps.net/pages/255-vs-256-division/):
"one should never mix the encode and decode steps of the two quantizers."

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Helper;

float channel = ColorQuantization.ToNormalized(128);      // decode: 128 / 255
byte encoded = ColorQuantization.ToByte(0.5f);            // encode: 128, same answer Unity gives
byte cutoff = ColorQuantization.ToThresholdByte(0.5f);    // compare: 127
```

| Method            | Rounding | Use it for                                       |
| ----------------- | -------- | ------------------------------------------------ |
| `ToNormalized`    | exact    | Reading a stored `Color32` channel as a float    |
| `ToByte`          | nearest  | Writing a float channel out as 8 bits            |
| `ToThresholdByte` | floor    | Comparing stored channels against a float cutoff |

`ToByte` rounds rather than truncates, so `Color.ToHex()` returns the same string as Unity's own
`ColorUtility.ToHtmlStringRGBA()` and the same bytes as the `Color32` that color casts to.
Truncating instead doubles the mean quantization error and makes `FF` unreachable for any channel
short of exactly `1.0`.

`ToThresholdByte` is deliberately not `ToByte`. It answers "which channels satisfy
`channel / 255f <= cutoff`", and only flooring reproduces that comparison exactly. Rounding
misclassifies the channel sitting on the boundary, which is how two callers of the same alpha cutoff
end up disagreeing about which pixels are transparent.

All three clamp: values outside `[0, 1]` saturate and `NaN` encodes to `0`.

#### `ChannelStep` is a step size, not a decode

`ColorQuantization.ChannelStep` is `1f / 255f`, the distance between two adjacent channels. It is
there to scale a tolerance expressed in channels, which is how `WallMath` uses it. It is **not** how you
decode:

```csharp
float wrong = channel * ColorQuantization.ChannelStep;   // multiply by a rounded reciprocal
float right = ColorQuantization.ToNormalized(channel);   // a true division
```

Those disagree by one ULP on **126 of the 256 channels**, measured on `6000.4.6f1`. `ToNormalized`
divides, which is bit-for-bit what Unity's own `Color32` to `Color` conversion gives you and what
every `/ 255f` in your own code gives you, so a pixel is classified the same way whichever decoder
reaches it first. A decoder that rounds differently from its callers is precisely the mistake this
type exists to prevent.

### Readable Text on Any Background

`ColorContrast` answers "can this be read against that?" the way
[WCAG](https://www.w3.org/TR/WCAG21/#contrast-minimum) defines it.

```csharp
using WallstopStudios.UnityHelpers.Core.Helper;

Color visibleButton = ColorContrast.Composite(buttonColor, panelColor);
Color label = ColorContrast.ReadableTextColor(visibleButton); // black or white, whichever wins
float ratio = ColorContrast.ContrastRatio(visibleButton, label);
bool readable = ratio >= ColorContrast.MinimumReadableRatio;  // 4.5:1, WCAG AA body text
```

`ContrastRatio` measures opaque colors. Use `Composite` first when a color is translucent. It
applies the foreground alpha over an opaque background and returns the visible opaque color.

The tempting shortcut, thresholding the familiar `0.299r + 0.587g + 0.114b` luma, measures perceived
brightness, and brightness is not contrast. Contrast is a ratio between two colors' _relative
luminance_, computed on linearized channels with different weights. The two disagree most on saturated
greens and cyans, which is exactly where a button palette lives: on `rgb(0, 0.937, 0)` the luma rule
picks white at **1.58:1** where black gives **13.32:1**.

`ReadableTextColor` has no threshold to tune. It computes both candidate ratios and returns the winner.
Every channel is bounded before it is linearized, so an HDR or NaN color yields a luminance in `[0, 1]`
and a ratio in `[1, 21]` rather than nonsense.

### Resampling a Texture

`TextureResampling` is the matching single rule for scaling: where a destination pixel samples the
source, and how colors of different opacity are allowed to mix. `TextureScale`, the Image Blur tool
and the sprite sheet extractor's previews all go through it. `TextureScale` processes rows on the
calling thread in Web players and `SINGLE_THREADED` builds.

```csharp
using WallstopStudios.UnityHelpers.Core.Helper;

float ratio = (float)sourceWidth / destinationWidth;

// Bilinear: a coordinate in source pixel centers. Integer part picks the first of two
// pixels to blend; fractional part is the weight toward the second.
float coordinate = TextureResampling.BilinearSourceCoordinate(x, ratio, sourceWidth - 1);

// Nearest neighbor: the single source pixel a destination pixel's center falls inside.
int index = TextureResampling.NearestSourceIndex(x, ratio, sourceWidth - 1);
```

A destination pixel covers a range of the source, and its sample belongs in the middle of that range.
Mapping index straight onto index instead shifts the image half a destination texel toward the
origin, so an upscale never reaches the source's last pixel and a symmetric image stops downscaling
symmetrically.

```csharp
// Blend premultiplied, so an invisible pixel cannot tint a visible one.
Color blended = /* your filter over TextureResampling.Premultiply(...) values */;
Color straight = /* the same filter over the original colors */;
Color result = TextureResampling.Unpremultiply(blended, straight);
```

Interpolating straight color gives a fully transparent texel's RGB the same weight as a visible one,
which is why a red sprite beside a transparent green background acquires a yellow edge. Premultiplying
weights each color by its own opacity. It is exactly the identity on an opaque image, so only images
that are wrong today change. `Unpremultiply` takes the straight-color result as a fallback because an
all-transparent neighborhood cannot have its alpha divided back out; that keeps a fully transparent
image's RGB intact instead of flattening it to black.

<a id="collections"></a>

## Collections

### Sort Unity Objects by Name

Call `SortByName()` on the main thread to reorder a list or array in place. For example,
`Item`, `Item2`, `Item10` and `Item1Z` sort in that order even when the input order changes.
`UnityObjectNameComparer<T>.Instance` uses the same rules.

- Compare prefixes without regard to case. Only a final run of ASCII digits counts as a number.
  The entire name is the prefix when there is no such run.
- Within a prefix, put the plain name first and compare numbered names by value.
  Leading zeros do not change the value. Long timestamps work without conversion to an integer.
- Break ties by asset or scene path in the editor and then by Unity object identity.
  Identity can change between sessions, so use a persistent key for saved order.
- Null and destroyed entries compare equal and sort before live entries.
  An unloaded reference that Unity treats as null sorts before the reloaded asset, even if their IDs match.

### Value Enumeration

See [avoiding enumerator boxing](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/enumeration-audit.md) to choose a traversal,
handle null sources and understand allocation limits.

`WAsValueEnumerable` provides a lazy value view over `IEnumerable<T>`, including
`IReadOnlyList<T>` and `IReadOnlyCollection<T>` sources. Arrays, exact `List<T>` and
exact `HashSet<T>` instances avoid boxing their enumerators. Null and default views
are empty. The view does not copy the collection or read its count or indexer.

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Core.Extension;

public static class CollectionSum
{
    public static int Sum(IEnumerable<int> source)
    {
        int result = 0;
        foreach (int item in source.WAsValueEnumerable())
        {
            result += item;
        }
        return result;
    }
}
```

Starting with 3.7.1, the unity-helpers extensions use the `W` prefix so both namespaces can
be imported together. `source.AsValueEnumerable()` continues to select ZLinq, including its
query operators; `source.WAsValueEnumerable()` selects the unity-helpers traversal view.
Rename unity-helpers extension calls from 3.7.0 to `WAsValueEnumerable` or
`WAsValueDictionaryEnumerable`. The original names remain ordinary static factories on
`IEnumerableExtensions`, so explicit static calls and compiled callers keep working, but they do
not participate in extension-method lookup.

`WAsValueDictionaryEnumerable` provides the same lazy behavior for
`IEnumerable<KeyValuePair<TKey, TValue>>`, including dictionary interfaces. Exact
`Dictionary<TKey, TValue>` instances use their concrete value enumerator. Derived dictionaries keep their interface protocol. Other sources, including sorted
dictionaries, keep their original enumerator and its allocations. Use `WAsValueEnumerable`
for pair arrays, lists and hash sets.

Use `ValueEnumerable<T>.RequireSource` or
`ValueDictionaryEnumerable<TKey, TValue>.RequireSource` when a null sequence must retain its
enumeration failure. Creating the view stays lazy; acquiring its enumerator raises the original
null-source failure. Generated protobuf formatters use these factories for interface-declared
collections, keeping custom protocols and concrete struct receivers.

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Core.Extension;

public static class DictionaryTotal
{
    public static int Sum(IReadOnlyDictionary<string, int> source)
    {
        int result = 0;
        foreach (KeyValuePair<string, int> entry in source.WAsValueDictionaryEnumerable())
        {
            result += entry.Value;
        }
        return result;
    }
}
```

Custom sequences, derived collections and other collection types use their own
`GetEnumerator`, `MoveNext`, `Current` and `Dispose` behavior, including exceptions and
allocations. Lists, hash sets and exact dictionaries retain their mutation checks. Array enumeration observes
changes to array elements. Early exit still disposes the enumerator. Copies of a fallback
enumerator share the source's lifetime; use each enumerator within one `foreach` or
`using` scope. Read `Current` only after a successful `MoveNext`.

Keep direct enumeration of concrete collections and strings when it already uses a value
enumerator or indexed traversal. This view removes boxing for the supported collection
shapes; it does not remove allocations performed by custom enumerators or loop bodies.

### IEnumerable Helpers

**Infinite cycling:**

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

// Cycle through elements endlessly for repeating patterns
var colors = new[] { Color.red, Color.blue, Color.green };
foreach (var color in colors.Infinite())
{
    // Loops forever: red, blue, green, red, blue, green...
    if (shouldStop) break;
}
```

**Partition into chunks:**

```csharp
// Split large collections into fixed-size batches
var items = Enumerable.Range(0, 100);
foreach (var batch in items.Partition(10))
{
    // Process 10 items at a time
    ProcessBatch(batch); // batch is a List<int> of size 10
}

// Return each pooled list when its batch is finished.
foreach (PooledResource<List<int>> batch in items.PartitionPooled(10))
{
    using (batch)
    {
        ProcessBatch(batch.resource);
    }
}
```

`PartitionPooled` reuses lists; its enumerator still allocates. Dispose each batch before
advancing unless you need to retain it. Disposing the enumerator returns all outstanding lists,
even when the source throws during cleanup. Source cleanup exceptions are suppressed so they
cannot replace an exception from your batch processing.

**Shuffled (non-destructive):**

```csharp
// Get shuffled copy without modifying original
var shuffled = items.Shuffled();
// Original list unchanged
```

`OrderBy`, `Ordered`, and `Shuffled` build their returned `List<T>` directly when the source exposes
an `ICollection<T>` count. Other sources use a pooled staging list so the returned list has capacity
for its actual element count instead of retaining growth headroom. Each source is enumerated once,
and `Shuffled` keeps the same random draw order.

### IList Operations

**Remove O(1) by swapping with last element:**

```csharp
// Fast removal when order doesn't matter (particle systems, entity lists)
List<Enemy> enemies = GetActiveEnemies();
enemies.RemoveAtSwapBack(3); // Swaps enemy[3] with last enemy, then removes
// Avoids O(n) shift operation of List.RemoveAt by swapping with last element
```

The operation requires a resizable list. On a fixed-size `IList<T>` such as an array or
`ArraySegment<T>`, it throws `NotSupportedException` without changing the backing storage.

#### Append a range

`IListExtensions.AddRange` appends in source order. Passing the destination itself duplicates its
original elements once, including when it is a `Collection<T>` or a `SerializableList<T>` held as
`IList<T>`:

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using System.Collections.ObjectModel;
using WallstopStudios.UnityHelpers.Core.Extension;

IList<int> spawnOrder = new Collection<int> { 1, 2, 3 };
spawnOrder.AddRange(spawnOrder);
// spawnOrder: [1, 2, 3, 1, 2, 3]
```

For exact `List<T>` and `SerializableList<T>` sources, `SerializableList<T>` uses its bulk append
operation, which also supports another wrapper sharing the same backing list. Other sources retain
their enumeration and disposal behavior, including derived lists with custom enumerators. The destination can still grow its capacity. Fixed-size or read-only lists
reject nonempty appends, and a null source throws `ArgumentNullException`. If an iterator throws,
items yielded before the failure can remain in the destination. Materialize a deferred query over
the destination before appending it; arbitrary aliased iterators are not snapshots.

#### Rotate by any signed position

Positive `RotateLeft` positions move elements left; negative positions move them right. Both list
and span overloads normalize the position before changing direction, including `int.MinValue`:

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Extension;

int[] turnOrder = { 0, 1, 2, 3, 4 };
turnOrder.AsSpan().RotateLeft(int.MinValue);
// turnOrder: [2, 3, 4, 0, 1]
```

Empty and single-element inputs remain unchanged. A null `IList<T>` remains a no-op. Span and
array rotation work in place; other list shapes use the existing pooled scratch path in `Shift`.

**Partition (split by predicate):**

<!-- doc-sample: compiles -->

```csharp
var numbers = new List<int> { 1, 2, 3, 4, 5, 6 };
var (evens, odds) = numbers.Partition(n => n % 2 == 0);
// evens: [2, 4, 6]
// odds: [1, 3, 5]
```

**Custom sorting:**

```csharp
// GhostSort: Hybrid sort algorithm for medium-sized lists
largeList.GhostSort(); // Uses IComparable<T>

// Custom comparison function
list.Sort((a, b) => a.priority.CompareTo(b.priority));
```

### Span Operations

`Span<T>` is not an `IList<T>`, so a caller holding a `stackalloc` buffer or a slice could reach none
of the above. `SpanExtensions` covers it.

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

// A shared table must not be mutated, so it was copied first -- and the copy was the allocation.
static readonly Direction[] Navigable = { Direction.North, Direction.South, Direction.East, Direction.West };

Span<Direction> directions = stackalloc Direction[Navigable.Length];
((ReadOnlySpan<Direction>)Navigable).TryCopyShuffled(directions, random);
// Nothing allocated. `Navigable` is untouched.
```

**They consume the random source draw for draw exactly as their `IList` siblings do**, because they
are the same body: `IList<T>.Shuffle` reaches `Span<T>.Shuffle` for its array fast path and for its
pooled write-back path alike, and `IList<T>.Shift` reaches `Span<T>.Shift` the same way. So a project
with seeded, reproducible generation can move a shuffle onto a stack buffer and get byte-identical
output -- which is the property that decides whether the move is possible at all.

| Method                                                       | Notes                                                                       |
| ------------------------------------------------------------ | --------------------------------------------------------------------------- |
| `Shuffle(random)`                                            | Fisher-Yates in place, same draws as the `IList` sibling                    |
| `TryCopyShuffled(destination, random)`                       | Shuffles a copy; false for a short destination, writing and drawing nothing |
| `TryGetRandomElement(out element, random)`                   | False for an empty span                                                     |
| `TrySwap(indexA, indexB)`                                    | False for an index outside the span, writing nothing                        |
| `Fill(factory)`                                              | Index-driven fill; a null factory writes nothing                            |
| `Shift(amount)`, `RotateLeft(n)`, `RotateRight(n)`           | Three reversals; the amount is normalized, so any integer is well-defined   |
| `IndexOf(predicate)`, `LastIndexOf(predicate)`               | Predicate search, `-1` for no match or a null predicate                     |
| `TryFindAll(destination, state, predicate, out written)`     | The non-allocating `FindAll`                                                |
| `TryPartition(matching, notMatching, state, predicate, ...)` | The non-allocating `Partition`                                              |

Nothing here throws. An index, a bound or a destination that cannot work is reported, which is why
there is no throwing span counterpart to `IList<T>.GetRandomElement` or `IList<T>.Swap`.

`TryFindAll` refuses differently from `TryCopyShuffled` on purpose: it keeps whatever already fit and
reports the count, so a caller can grow the buffer and retry. Counting first to leave the destination
pristine would run the predicate twice per element. `TryPartition` instead requires both destinations
to be at least as long as the source -- either side can take every element -- so its refusal writes
nothing.

A `Span<T>` cannot be captured by a lambda or held across an `await` or a `yield`. A predicate passed
as an argument is fine, but one that closes over caller state allocates, so every predicate-taking
method has a `TState` overload that keeps the lambda `static`:

```csharp
Span<int> even = stackalloc int[values.Length];
((ReadOnlySpan<int>)values).TryFindAll(even, 2, static (v, d) => v % d == 0, out int written);
```

`Span<T>` already carries `Fill(T)`, `Reverse()`, `Clear()` and `MemoryExtensions.IndexOf(T)`, so this
type deliberately does not shadow them. A `ReadOnlySpan<T>` receiver needs an explicit cast at this
language version, because an extension receiver takes no user-defined conversion.

#### Sorting a Span

All 18 list sorting algorithms also accept `Span<T>`, including stack buffers and array slices.
Pass an explicit `SortAlgorithm` to `Sort`, or use the named methods such as `GrailSort`,
`InsertionSort`, `PatternDefeatingQuickSort`, and `YamSort`.

<!-- doc-sample: compiles -->

```csharp
using System;
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Core.Extension;

Span<int> values = stackalloc int[] { 7, 2, 5, 2 };
values.Sort(Comparer<int>.Default, SortAlgorithm.Grail);
values.InsertionSort(Comparer<int>.Default);
```

These overloads use the same algorithm kernels and comparer as the list methods, preserving
ordering and stability guarantees. They sort the span in place without a full-length copy;
the selected algorithm may rent its usual scratch buffers. Cold pools can allocate. Only the
supplied slice is written, so elements outside it remain untouched. Empty and single-element
spans do not rent a buffer or call the comparer.

An invalid algorithm throws `InvalidEnumArgumentException`, including for an empty span.
The sort does not catch comparer exceptions: they propagate, and the span contents are then
unspecified. The explicit algorithm argument keeps `Sort(comparer)` available to the framework
without an ambiguous extension call.

For small or nearly sorted spans, use `values.InsertionSortInPlace(comparer)` to avoid the
copy and buffer rent. It keeps equal elements in their original order. It does not catch
comparer exceptions either; they propagate, and the span contents are then unspecified.

### Dictionary Helpers

**Thread-safe get-or-create:**

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

// Thread-safe for ConcurrentDictionary
var value = dict.GetOrAdd(key, () => new ExpensiveObject());

// Read-only version (doesn't modify dict)
var value = readOnlyDict.GetOrElse(key, defaultValue);
```

**Merge dictionaries:**

<!-- doc-sample: compiles -->

```csharp
var defaults = new Dictionary<string, int> { ["health"] = 100, ["mana"] = 50 };
var overrides = new Dictionary<string, int> { ["health"] = 150 };

var merged = defaults.Merge(overrides);
// Result: { ["health"] = 150, ["mana"] = 50 }
```

`ContentEquals` checks that each dictionary can find every entry in the other using its own
key comparer. For two `Dictionary<TKey, TValue>` instances, the same pairs of keys must match
under both comparers. Two null values compare equal. If only one dictionary ignores case, a key
spelled differently in the two dictionaries makes the result false in either direction.

```csharp
// Compare dictionary contents (not just references)
bool same = dict1.ContentEquals(dict2); // Compares all key-value pairs
```

### Bounds from Collections

Bounds from points example:

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

// Compute BoundsInt for occupied grid cells
Vector3Int[] positions = GetOccupiedCells();
BoundsInt? area = positions.GetBounds(inclusive: false);
if (area is BoundsInt b)
{
    // b contains all positions
}
```

Bounds aggregation example:

<!-- doc-sample: compiles -->

```csharp
// Merge many Bounds (e.g., from Renderers)
Renderer[] renderers = GetComponentsInChildren<Renderer>();
Bounds? merged = renderers.Select(r => r.bounds).GetBounds();
if (merged is Bounds totalBounds)
{
    // totalBounds encompasses all renderers
}
```

### NaN containment behavior

An early rejection that a `NaN` skips does not make a predicate accept. For explicit `NaN`
coordinates and extents, these predicates return false through their final comparisons:

| Predicate family                                               | Why NaN is harmless here                                                                                                             |
| -------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------ |
| `FastContains2D` for points and bounds                         | The final upper-bound comparisons return false. Z is deliberately ignored.                                                           |
| `FastIntersects2D`, `Overlaps2D`, `FastIntersects`             | A NaN center or extent propagates to both limits; final overlap comparisons return false.                                            |
| `FastContains3D`, `FastContainsHalfOpen3D`, `FastIntersects3D` | Final comparisons return false for NaN points, bounds or tolerance.                                                                  |
| `BoundingBox3D.Contains` and `Intersects`                      | Acceptance requires ordered comparisons on every axis. The constructor also rejects NaN endpoints; infinite limits remain supported. |
| Spatial hash distance rejection                                | Inserted points and query centers are validated before distance comparisons; infinite query radii remain supported.                  |
| `BoundsInt` and integer cell coordinates                       | Integer values cannot represent NaN.                                                                                                 |

The bounds predicates require ordered comparisons at both ends, so they also reject bounds whose
infinite center and extent produce just one NaN limit. Spatial tree range and nearest queries also exclude elements with NaN
distances, including whole-node range shortcuts. `RTree3D` excludes authored bounds with NaN edges
or inverted limits from its index while retaining its original `elements` snapshot.

A 2D predicate intentionally ignores a NaN Z coordinate. These are predicate contracts, not a
promise that arbitrary geometry arithmetic repairs invalid inputs.

<a id="strings"></a>

## Strings

### Case Conversions

**Why it exists:** Automatically convert between common programming case styles without writing regex or manual parsing.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

string input = "XMLHttpRequest";

input.ToPascalCase();  // "XmlHttpRequest"
input.ToCamelCase();   // "xmlHttpRequest"
input.ToSnakeCase();   // "xml_http_request"
input.ToKebabCase();   // "xml-http-request"
input.ToTitleCase();   // "Xml Http Request"
```

Smart tokenization handles mixed cases intelligently.

### Slugs

**Why it exists:** a case conversion is not a slug. `ToKebabCase` keeps punctuation and accents, so
`"Café Menu -- 50% Off!"` becomes `"café-menu-50%-off!"`, not something you can put in a URL, a
filename, or an addressable key.

<!-- doc-sample: compiles -->

```csharp
"Level 10: The Descent".Slugify();  // "level-10-the-descent"
"Café Menu -- 50% Off!".Slugify();  // "cafe-menu-50-off"
"PlayerHPMax".Slugify();            // "player-hp-max"
```

The result is only lowercase ASCII letters, digits and single hyphens, with no hyphen at either end.

Accents fold to their ASCII base rather than being dropped, so `"Café"` keeps all four of its letters
and slugs to `"cafe"`. Characters with no ASCII form (emoji, and ideographic scripts such as CJK)
are removed, so **a string written entirely in such a script slugs to empty**. Check for that rather
than assuming a non-empty input yields a non-empty slug.

Use `IsSlug()` or `TryValidateSlug(out string reason)` to validate an identifier without changing
it. They accept nonempty lowercase ASCII letters and digits separated by single hyphens. Empty
results from `Slugify` are not valid identifiers. Validation returns a reason for invalid input and
null on success; it does not normalize uppercase letters, whitespace, or accents.

### String Utilities

**Levenshtein Distance (edit distance):**

<!-- doc-sample: compiles -->

```csharp
// Calculate how many edits to transform one string into another
string a = "kitten";
string b = "sitting";
int distance = a.LevenshteinDistance(b); // 3 edits
// Use for: fuzzy matching, spell correction, search suggestions

// Ignore case without creating lower-case copies
int sameWord = "Kitten".LevenshteinDistance("KITTEN", ignoreCase: true); // 0 edits

// Compare part of a string without creating a substring
string candidate = "Open Scene";
int lastWord = candidate.AsSpan(5).LevenshteinDistance("scene", ignoreCase: true); // 0 edits
```

The distance compares UTF-16 code units. `ignoreCase` compares each unit by its invariant upper-case form, so
the result does not depend on the player's language. It does not combine letters: `ß` and `SS` are two edits
apart. Comparisons do not allocate once the array pool is warm.

**Base64 encoding:**

<!-- doc-sample: compiles -->

```csharp
string text = "Hello, World!";
string encoded = text.ToBase64();       // "SGVsbG8sIFdvcmxkIQ=="
string decoded = encoded.FromBase64();  // "Hello, World!"
```

`FromBase64` returns empty text for malformed Base64 or invalid UTF-8. Its temporary byte array stays
inside the call and returns to the pool in `finally`, without disposal-lease bookkeeping.

**String analysis:**

<!-- doc-sample: compiles -->

```csharp
bool isNum = "12345".IsNumeric();         // true
bool isAlpha = "Hello".IsAlphabetic();    // true
bool isAlphaNum = "Hello123".IsAlphanumeric(); // true
```

**Truncate with ellipsis:**

```csharp
string long = "This is a very long string";
string short = long.Truncate(10); // "This is a..."
```

### Encoding Helpers

<!-- doc-sample: compiles -->

```csharp
// UTF-8 conversions
byte[] bytes = "Hello".GetBytes();
string text = bytes.GetString();
```

<a id="directions"></a>

## Directions

- Conversions between enum and vectors; splitting flag sets; combining

Example:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;
Vector2Int v = Direction.NorthWest.AsVector2Int(); // (-1, 1)
```

<a id="enum-helpers"></a>

## Enum Helpers

**Why it exists:** Standard C# enum operations cause boxing allocations and are slow in hot paths. These helpers solve performance problems.

Enum numeric conversion uses a checked span containing exactly one local enum value.
It preserves signed extension for all eight underlying integer types, including undefined values,
aliases, and flag combinations. Cached names and `HasFlagNoAlloc` use the same conversion.
The implementation does not use unchecked memory-access helpers.

### Opt-In Generated Fast Path

Add `[WEnumHelpers]` to a source enum and the package's enum generator emits concrete overloads
for the same helper names. Concrete call sites then bind to typed casts and literal name tables;
no registry, reflection, or call-site rewrite is involved.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Attributes;
using WallstopStudios.UnityHelpers.Core.Extension;

[WEnumHelpers]
public enum FastState
{
    None = 0,
    MainMenu = 1,
    Playing = 2,
    Paused = 3
}

public static class FastStateExample
{
    public static string Describe()
    {
        FastState state = FastState.Playing;
        return state.ToCachedName();
    }
}
```

The generated class lands in the enum's namespace, so import that namespace to bring the overloads
into scope. A type alias such as `using FastState = MyGame.FastState;` makes the enum visible but
does not import `MyGame`'s extension methods, so the call falls back to the generalized path.
Generation is optional: without the attribute, and for every unsupported shape, the generalized
helpers remain the fallback.

Generation applies to enums the compiler can see in your compilation. It does **not** apply to
enums in already-compiled assemblies or enums created at runtime through `Reflection.Emit`; those
continue through the generalized path. The generator also skips and reports `WENUM001` for enums
nested in generic types, private or protected nested enums, and obsolete-error enum types.

Generated calls return the same text as generic calls. A name the compiler cannot know is left to
the runtime cache: any value with more than one name, and every member of a `[Flags]` enum with two
names for zero. Reading a value from the generated table does not start that cache on Unity Mono;
the first value outside the table does.

Generic call sites cannot select a concrete overload:

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Extension;

static string Describe<T>(T value) where T : unmanaged, Enum
{
    return value.ToCachedName();
}
```

That call keeps using `EnumNameCache<T>`; use a concrete call site where the fast path matters.
For the measured hot-path and cold-start differences, see
[Enum Helper Performance](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/enum-helpers-performance.md).

### Formatting Into a Span

`TryFormatCachedName` writes the same cached name into a caller-owned buffer. After an enum's
generated or cached table is initialized, declared values reuse that text without allocating; an
undefined value, an uncached flag combination or a value of an enum with aliases may allocate its
first formatted string.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Extension;

Span<char> buffer = stackalloc char[32];
if (DayOfWeek.Monday.TryFormatCachedName(buffer, out int written))
{
    string text = buffer.Slice(0, written).ToString();
}
```

### Zero-Allocation Flag Checking

**The problem:** Standard `HasFlag()` boxes both enums, causing GC pressure.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

[Flags]
public enum Permissions
{
    None = 0,
    Read = 1,
    Write = 2,
    Execute = 4
}

Permissions userPerms = Permissions.Read | Permissions.Write;

// ❌ BAD: Causes boxing allocations
if (userPerms.HasFlag(Permissions.Write)) { }

// ✅ GOOD: Zero allocations
if (userPerms.HasFlagNoAlloc(Permissions.Write)) { }
```

Use `HasFlagNoAlloc` in:

- Per-frame checks
- Hot loops
- Frequently-called methods
- Performance-critical code paths

### Enumerating Declared Flags

`flags.GetUniqueFlags()` returns a `UniqueFlagsEnumerator<T>` struct that walks every non-zero
declared value whose bits are all set in `flags`, in `EnumValues<T>.Values` order. Aliases and
declared composite values are yielded exactly as declared, zero is skipped, and input bits that no
member declares are ignored. After cache initialization, `foreach` allocates nothing; the
enumerator exposes `Current`, `MoveNext`, `GetEnumerator()`, and value equality.

When several members share a value, `GetUniqueFlags()` yields that value once per member. Use
`flags.GetDistinctFlags()` to visit each value once, in the same order and still including declared
composites. With `Move = 1`, `Walk = 1`, `Drop = 2` and `Both = 3`, the mask 3 yields 1, 1, 2, 3 from
`GetUniqueFlags()` and 1, 2, 3 from `GetDistinctFlags()`.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Extension;
using WallstopStudios.UnityHelpers.Core.Helper;

[Flags]
public enum AccessFlags
{
    None = 0,
    Read = 1,
    Write = 2,
    Execute = 4
}

AccessFlags mask = AccessFlags.Read | AccessFlags.Execute;
foreach (AccessFlags flag in mask.GetUniqueFlags())
{
    Console.WriteLine(flag.ToDisplayName());
}

int total = 0;
foreach (AccessFlags flag in mask.GetDistinctFlags())
{
    total += (int)flag; // An alias never adds its value twice.
}

AccessFlags all = EnumValues<AccessFlags>.AllFlags;
```

### Cached Enum Values and Name Ordering

`EnumValues<T>.Values` in `WallstopStudios.UnityHelpers.Core.Helper` exposes a
`ReadOnlySpan<T>` cached once per enum type. Reading and iterating the view allocates
nothing after initialization. Values use the unsigned numeric ordering of
`Enum.GetValues`, including repeated values for aliases; an empty enum returns an
empty span. Call `ToArray()` when you need your own mutable copy.

`EnumNameComparer<T>.Instance` orders values by `ToCachedName()` using ordinal,
case-sensitive comparison, independent of the current culture. Aliases compare
equal because they share the same numeric value and cached name. Undefined values
and flags combinations follow `ToCachedName()` formatting. Name-cache initialization
may allocate; warmed comparisons of declared values do not. Undefined values and
flags combinations outside the bounded name cache may allocate on every comparison.

```csharp
foreach (DayOfWeek day in EnumValues<DayOfWeek>.Values)
{
    Debug.Log(day.ToCachedName());
}

DayOfWeek[] days = EnumValues<DayOfWeek>.Values.ToArray();
Array.Sort(days, EnumNameComparer<DayOfWeek>.Instance);
```

`EnumValues<T>` supports generic callers constrained to `struct, Enum`;
`EnumNameComparer<T>` requires an unmanaged enum for cached name lookup. A span
cannot be stored in a class field or kept across an `await` or coroutine yield;
retrieve the view where you use it.

`EnumValues<T>.IsDefined(value)` checks declared membership without boxing or per-call
reflection. It uses a bounded array window for dense enums and binary search for sparse enums.
Aliases are declared values; undeclared flags combinations are not. Cache initialization may allocate.

`EnumValues<T>.AllFlags` returns the bitwise OR of every declared value bit pattern, or `default`
for an empty enum. Aliases do not change the mask, and signed members contribute their
sign-extended bits.

`EnumNameCache<T>.TryParse(ReadOnlySpan<char>, out T, StringComparison comparison = StringComparison.Ordinal)`
accepts declared
names only. It does not trim whitespace, parse numbers, or combine comma-separated flags names.
A declared composite flags name is accepted. Parsing scans cached names without allocating.
With `ignoreCase: true`, comparisons use ordinal case folding; names that differ only by case
and identify different values are ambiguous and fail. Failure sets the output to `default`.

`EnumNameCache<T>.TryParseWithFallback(ReadOnlySpan<char>, out T, bool ignoreCase = false)` and its
`StringComparison` overload try that declared-name fast path without allocating first. On a miss
they fall back to the runtime's `Enum.TryParse` rules for numeric text (including undefined
values), surrounding whitespace, and comma-separated flag names; failure returns false and resets
the output to `default`. Undefined comparisons fail closed. Culture comparisons parse declared
names only; fallback applies only to `Ordinal` and `OrdinalIgnoreCase`. Ambiguous
case-insensitive declared names still fail instead of delegating to the runtime, including names
surrounded by whitespace or inside comma-separated flag lists. `TryParse` remains
declared-name-only.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Helper;
using WallstopStudios.UnityHelpers.Core.Extension;

bool declared = EnumValues<DayOfWeek>.IsDefined(DayOfWeek.Monday);
bool parsed = EnumNameCache<DayOfWeek>.TryParse("Monday".AsSpan(), out DayOfWeek day);
bool numeric = EnumNameCache<DayOfWeek>.TryParse("1".AsSpan(), out _); // false
bool folded = EnumNameCache<DayOfWeek>.TryParse(
    "monday".AsSpan(), out _, StringComparison.OrdinalIgnoreCase);
bool numericFallback = EnumNameCache<DayOfWeek>.TryParseWithFallback(
    "1".AsSpan(), out DayOfWeek monday);
bool foldedFallback = EnumNameCache<DayOfWeek>.TryParseWithFallback(
    " monday ".AsSpan(), out _, ignoreCase: true);
```

When the enum is known only as a `Type`, use `EnumValues.Of(type)` or
`EnumValues.TryGetValues(type, out Array values)`. Both return the same shared array
for that type, in framework unsigned numeric order with aliases kept. **Never modify
this array**; use `(Array)values.Clone()` for an owned copy. Cache publication is safe
across threads, including the `SINGLE_THREADED` build profile. Concurrent first reads
may allocate discarded candidate arrays before one value is published.

`Of(null)` throws `ArgumentNullException`; non-enum types throw `ArgumentException`.
`TryGetValues` returns false and a null array for null or non-enum types and for
`ArgumentException`, `InvalidOperationException`, or `NotSupportedException` while
reading metadata or values. Other exceptions propagate. Failed reads do not publish
a cache entry. Prefer `EnumValues<T>.Values` when `T` is known at compile time.

Use `EnumValues.GetNames(type)` for a read-only view of the cached names. Each name matches
the value at the same index in `EnumValues.Of(type)`. Both use unsigned numeric order, which can
differ from source order. Aliases keep separate entries. For example, a dropdown can show both
names for the same saved value. Call `ToArray()` if you need to sort or edit the labels.
Reading names does not box the enum's values, except for one value that checks what the runtime
supports. The first `TryParse` call for that type boxes them once, and later calls return the same
boxed objects.

For a menu that follows the order in the enum declaration, use
`EnumValues.GetNamesInDeclarationOrder(type)`. This cached, read-only view keeps aliases and
uses reflection order if the runtime cannot read metadata tokens. For example, given
`enum Priority { High = 2, Low = 1 }`, the menu starts with `High`. The value-aligned
`GetNames` view starts with `Low`. Use `TryParse` to look up the selected menu name.

`GetNames` checks its argument like `Of`. Use `EnumValues.TryGetNames(type, out var names)`
when the type might be missing or unsupported. It returns false with an empty span if the
runtime cannot read both names and values. An enum with no declared names returns true
with an empty span. A reflection wrapper such as `TypeDelegator` shares the underlying
enum's names and values, so the labels still match the values for signed enums.

#### Runtime-Type Parsing and Coercion

`EnumValues.TryParse(Type enumType, ReadOnlySpan<char> name, bool ignoreCase, out object value)`
matches declared names on a type known only at runtime. Aliases with one value are accepted;
names that differ only by case and identify distinct values are ambiguous and fail.
Use `EnumValues.TryParseWithFallback` to read saved settings that also allow numbers,
surrounding whitespace or comma-separated names. A declared name reuses the cached boxed
value. On a miss, the runtime parser can allocate and accepts numbers within the underlying
type's range, including undeclared values. A case-insensitive match must identify a single
value for each token, even inside a list. Both parsers return false and set the output to
null for invalid input or an unsupported type.

`EnumValues.TryFromInteger(Type enumType, long value, out object result)` creates any value the
underlying type can hold. It returns false and null for out-of-range values, a null type or a non-enum type.

`ValueCoercion.TryCoerce(Type target, object input, out object value)` handles loosely typed
configuration values: same-type values pass through, strings parse with the invariant culture,
enums accept a declared name or a numeric string, `bool` accepts `true`/`false`, and other
`IConvertible` inputs use `Convert.ChangeType`. Null is accepted for reference and nullable
targets. Unsupported conversions return false and never throw.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Helper;

Type days = typeof(DayOfWeek);
ReadOnlySpan<string> labels = EnumValues.GetNames(days);
bool found = EnumValues.TryParse(days, "Monday".AsSpan(), false, out object parsed);
bool number = EnumValues.TryParseWithFallback(days, " 1 ".AsSpan(), false, out object monday);
bool flags = EnumValues.TryParseWithFallback(
    typeof(AttributeTargets), "field, property".AsSpan(), true, out object targets);
bool created = EnumValues.TryFromInteger(typeof(DayOfWeek), 1, out object numeric);
bool converted = ValueCoercion.TryCoerce(typeof(float), "1.5", out object coerced);
```

### Fast Enum-to-String Conversion

**The problem:** `enum.ToString()` is slow (reflection) and allocates every call.

<!-- doc-sample: compiles -->

```csharp
public enum GameState { MainMenu, Playing, Paused, GameOver }

GameState state = GameState.Playing;

// ❌ SLOW: Uses reflection every time
string name = state.ToString();

// ✅ FAST: Cached in array/dictionary after first call
string cached = state.ToCachedName();
// Subsequent calls are O(1) lookups with zero allocation
```

Performance: ToCachedName uses cached lookups to avoid repeated allocations and string conversions after the first call.

The cache picks its strategy from how far apart the enum's members are, not how many
there are: members within 256 of each other get a direct array index, anything wider
gets a dictionary. Negative members count normally toward that span, so
`enum Direction { Left = -1, None = 0, Right = 1 }` is three slots wide, not billions.

For `[Flags]` enums with nonnegative declared values, `ToCachedName()` extends the array from zero
through the bitwise OR of those values when the result is below 256. The first lookup formats each unnamed
combination with the runtime's general enum format. Later lookups reuse the string.

Other `[Flags]` enums also keep combined names when their members use at most eight distinct bits,
however far apart those bits are. With `Move = 1` and `Hold = 512`, `Move | Hold` is formatted once
and then reused. The cache holds at most 256 combinations and is created by the first one you read.
A flags enum with more than eight distinct bits, or a value with a bit no member declares, is
formatted again on every call and allocates each time. If you read such values often, keep the
strings yourself.

`ToCachedName()` always equals `value.ToString("G")` on the backend you run on, for every declared
value and for small and wide enums. When two members share a value, the backend chooses the name and
backends can differ, so do not hard-code which one you expect. On Unity Mono, a `[Flags]` enum
with two names for zero also formats its other members with one of those names, such as `No, A`.
Every declared name still parses to its value.

To read saved `ToCachedName()` text back, use `EnumNameCache<T>.TryParseWithFallback`. The strict
`EnumNameCache<T>.TryParse` accepts one declared name, so it rejects combined text such as `No, A`.

The boolean `ignoreCase` overload remains available and selects ordinal or ordinal-ignore-case
comparison. Undefined `StringComparison` values return false.

### Display Names for UI

**The problem:** Enum values often need different names in UI than in code.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Attributes;

public enum Difficulty
{
    [EnumDisplayName("Easy Mode")]
    Easy,

    [EnumDisplayName("Normal")]
    Medium,

    [EnumDisplayName("NIGHTMARE MODE!!!")]
    Hard
}

Difficulty current = Difficulty.Hard;
string displayName = current.ToDisplayName(); // "NIGHTMARE MODE!!!"
// Falls back to enum name if attribute not present
```

Use for:

- Dropdown labels in UI
- Localization keys
- User-facing text that doesn't match code names

When members share a value, the first label you declare supplies the text. If none of them has a
label, the first declared name does. A null label counts as no label. For example, with `OldName = 1`
and `[EnumDisplayName("Nice")] NewName = 1`, the value 1 displays as `Nice` in either order. This
holds for small and wide enums, for combined flags, and with or without `[WEnumHelpers]`.

For `[Flags]` enums, an exact declared member always wins, including a declared composite or
`None`. Other combinations select the fewest declared non-zero flags that cover every bit, breaking
ties by the earliest declared flags, and emit their display names in declaration order joined with
`", "`. A bounded search limits pathological overlap; if its budget is exhausted, composition still
emits a deterministic covering set of declared flags. If no declared flags cover every bit, or zero
has no declared member, the result falls back to `value.ToString("G")`. Small flag enums whose declared bitwise OR fits the 256-slot cache window
cache composed strings; wide or sparse enums compose per call without growing a cache.

Call `TryGetDeclaredDisplayName` when only a declared member may supply the text, for example to
look up one command's label and handle combinations yourself. It returns `true` and the
`ToDisplayName` text for every declared value, including aliases, zero and declared composites. It
returns `false` and `null` for anything else, even after `ToDisplayName` has composed that
combination. Neither result allocates once the caches exist.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Attributes;
using WallstopStudios.UnityHelpers.Core.Extension;

[Flags]
public enum Command
{
    None = 0,

    [EnumDisplayName("Interact")]
    Talk = 1,

    [EnumDisplayName("Hold or Drop")]
    Pickup = 512
}

Command both = Command.Talk | Command.Pickup;
bool declared = Command.Pickup.TryGetDeclaredDisplayName(out string label); // true, "Hold or Drop"
bool combined = both.TryGetDeclaredDisplayName(out string none); // false, null
string composed = both.ToDisplayName(); // "Interact, Hold or Drop"
string general = both.ToCachedName(); // "Talk, Pickup"
```

<a id="random-generators"></a>

## Random Generators

**Why it exists:** Unity's `Random` class is limited and not suitable for all scenarios. These extensions provide additional random generation capabilities.

![Random Generators Overview](../../images/utilities/random/random-generators.svg)

### Weighted Random Selection

**The problem:** Selecting items based on probability weights (loot tables, spawn chances).

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

// Items with different drop chances
var loot = new[]
{
    (item: "Common Sword", weight: 50),
    (item: "Rare Shield", weight: 30),
    (item: "Epic Helmet", weight: 15),
    (item: "Legendary Ring", weight: 5)
};

IRandom rng = PRNG.Instance;
string drop = rng.NextWeighted(loot); // More likely to get Common Sword

// Get index instead of value
int dropIndex = rng.NextWeightedIndex(loot.Select(x => x.weight));
```

Weights must be finite. Array and tuple selection reject negatives and nonfinite `float` totals;
list selection retains its finite-negative-as-zero behavior and sums in `double`. All forms reject
`NaN` and infinity before consuming a random draw. `NextBool(probability)` accepts only `[0, 1]`.

For overflow-safe double spans, seeded exponential-race selection, unique weighted subsets,
allocation-free caller scratch, validation rules, and cross-runtime near-tie behavior, see the
[weighted span APIs](./random-generators.md#weighted-span-selection).

### Vector and Quaternion Generation

**Uniform random vectors:**

```csharp
// Random point in rectangle
Vector2 point = rng.NextVector2(minX, maxX, minY, maxY);

// Random point inside circle
Vector2 inCircle = rng.NextVector2InRange(radius);

// Random point ON sphere surface (uniform distribution)
Vector3 onSphere = rng.NextVector3OnSphere(radius);
// Uses Marsaglia's method for true uniform distribution

// Random rotation (uniform distribution)
Quaternion rotation = rng.NextQuaternion();
// Uses Shoemake's algorithm
```

### Color Generation

```csharp
// Random opaque color; each channel is drawn from the half-open range [0, 1)
Color color = rng.NextColor();

// Random color in HSV range (for similar hues)
Color tint = rng.NextColorInRange(
    baseColor: Color.red,
    hueVariance: 0.1f,
    saturationVariance: 0.2f,
    valueVariance: 0.2f
);
```

`NextColorInRange` varies hue, saturation and value around `baseColor` and returns the result with
`baseColor`'s alpha. Hue is an angle, so it wraps: a base hue of 0 varies onto both sides of the
0/1 seam. Saturation and value are clamped to `[0, 1]`, so an HDR base color comes back with its
intensity clamped. A variance of zero pins that channel to the base color, a negative variance is
read as its magnitude, and a variance that is not a finite number is read as zero.

### Subset Sampling

**Reservoir sampling**: Pick k random items from a large collection without loading it all into memory:

```csharp
// Select 5 random enemies from potentially huge list
IEnumerable<Enemy> allEnemies = GetAllEnemiesInWorld();
List<Enemy> randomFive = rng.NextSubset(allEnemies, k: 5);
// O(n) time, uses reservoir sampling for uniform probability
```

### Random Utilities

```csharp
bool coinFlip = rng.NextBool();              // 50/50
bool biasedFlip = rng.NextBool(0.7f);        // 70% true
int sign = rng.NextSign();                   // Randomly -1 or +1
```

## Async/Coroutine Interop

**Why it exists:** Unity's `AsyncOperation` and coroutines don't natively support modern async/await patterns. This bridges the gap.

### Await AsyncOperation (Unity < 2023.1)

**The problem:** Unity's AsyncOperations (scene loading, asset loading) don't support `await`.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;
using UnityEngine.SceneManagement;

// ✅ Now you can await scene loading
async Task LoadGameScene()
{
    var operation = SceneManager.LoadSceneAsync("GameLevel");
    await operation;

    Debug.Log("Scene loaded!");
}
```

**Note:** Unity 2023.1+ has built-in await support, but this works in older versions.

### Convert AsyncOperation to Task

```csharp
// As Task
Task task = asyncOperation.AsTask();
await task;

// As ValueTask (reduces allocations for short operations)
ValueTask valueTask = asyncOperation.AsValueTask();
await valueTask;
```

### Run Task as Coroutine

**The problem:** You have async/await code (from a library, or your own), but need to run it in a Unity coroutine context.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

async Task<string> DownloadDataAsync()
{
    // Some async operation (HttpClient, database, etc.)
    await Task.Delay(1000);
    return "Downloaded data";
}

// In MonoBehaviour
IEnumerator Start()
{
    // ✅ Convert Task to IEnumerator
    return DownloadDataAsync().AsCoroutine();
}
```

Tuple overloads accept callbacks with two or three arguments. They allocate an iterator without
an extra callback wrapper. Callbacks run when the coroutine observes completion, not when you
create it. Every completed `ValueTask` source is consumed once, including scalar results when
no callback is supplied, so pooled sources can release their operation slots or buffers. Pending
`ValueTask` operations may also allocate a backing task.

Already-completed cancellation is propagated by the `ValueTask` adapters, including the
nongeneric and scalar overloads without callbacks. Pending cancellation in those two paths
consumes the source, and the coroutine finishes without throwing. Faulted tasks propagate their
aggregate exceptions, and a
throwing result callback runs after its source has been consumed.

### Run a Coroutine as Task

**The problem:** You have a coroutine, but the calling code is async.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;

public sealed class Menu : MonoBehaviour
{
    public async Task Close()
    {
        await FadeOut().AsTask();
        Debug.Log("Menu closed");
    }

    private IEnumerator FadeOut()
    {
        yield return new WaitForSecondsRealtime(0.5f);
        yield return HideWidgets();
    }

    private IEnumerator HideWidgets()
    {
        yield return null;
    }
}
```

`AsTask()` and `AsValueTask()` on an `IEnumerator` depend on where you call them:

- **Play mode, main thread:** nested coroutines and yield instructions are waited for, as
  `StartCoroutine` does. If the instruction never ends there, it does not end here either. A wait
  that has ended already still continues on the next frame.
- **`WaitForSeconds`:** takes its full time in play mode, and does not end while the game is paused
  with `Time.timeScale` 0. Use `WaitForSecondsRealtime` in code that has to run then. Up to version
  3.8.0, both continued after one frame.
- **Edit mode or another thread:** yielded values are ignored. The enumerator only takes its next
  step after each one.

An exception in the coroutine or a nested one faults the task. `OperationCanceledException` cancels
it.

In play mode, `AsValueTask()` allocates nothing of its own, whatever the number of nested coroutines
and frames. Unity allocates one `Coroutine` for a run of `WaitForSeconds`, `WaitForFixedUpdate` and
`WaitForEndOfFrame`, and one for each other yield instruction. `AsTask()` adds one task.

Await each `ValueTask` only once, because the object behind it is used again after that. Use `AsTask()`
to await a coroutine from several places.

### Chain Continuations

```csharp
// Chain operations on ValueTask
await myValueTask.WithContinuation(() => Debug.Log("Done!"));
```

**When to use:**

- Integrating third-party async libraries with Unity
- Mixing async/await code with existing coroutine systems
- Background operations that need to update Unity objects on completion
- Modernizing legacy coroutine code

**When NOT to use:**

- Unity 2023.1+ (use built-in await support)
- Simple fire-and-forget operations (just use coroutines)
- When you have control over both ends (just use all-async or all-coroutines)

## Best Practices

- Use `PositiveMod` instead of `%` for indices and angles when negatives are possible.
- Prefer `SimplifyPrecise` for offline tooling; use `Simplify` during gameplay for speed.
- Choose color averaging method per goal: LAB for perceptual palette, Weighted for speed, Dominant for swatches.
- Favor IReadOnlyList/HashSet specializations to minimize allocations; pooled buffers are used where applicable.
- Run Unity-dependent extensions (e.g., `RectTransform`, `Camera`, `Grid`) on the main thread.

## Related Docs

- Random performance details: [Random Performance](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md)
- Serialization formats: [Serialization Guide](../serialization/serialization.md)
- Effects system: [Effects System](../effects/effects-system.md)
- Relational Components: [Relational Components](../relational-components/relational-components.md)

## Stable score distributions and sorted statistics

Use `WallMath.LogSumExp(ReadOnlySpan<double>)` when scores would overflow if you
exponentiated them directly. `SoftmaxInPlace(Span<double>, temperature)` turns scores
into probabilities in the supplied storage. It subtracts the largest score before
exponentiation and also handles differences that overflow before temperature scaling.
`Sigmoid` and `Softplus` preserve the small negative tail without overflowing on
large positive inputs.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Helper;

Span<double> scores = stackalloc double[] { 1000d, 1001d, 1002d };
double combined = WallMath.LogSumExp(scores);
bool normalized = WallMath.SoftmaxInPlace(scores, temperature: 0.5d);
```

Softmax requires a positive finite temperature and at least one score. NaN or a
list containing only negative infinities returns false without changing the input.
Positive infinities divide all probability equally between them. Log-sum-exp
returns negative infinity for empty input and propagates NaN. These operations
allocate no managed storage.

`random.TryNextSoftmaxIndex(logits, scratch, out index, temperature)` uses the same
normalization and one random draw. Scratch must hold every logit; its unused tail
is preserved. Scratch may overlap the logits. Invalid inputs consume no draw and
return false with index zero; the used scratch prefix may already contain the
copied logits. The original logits remain unchanged when storage is disjoint.

| Method on `WallMath`               | Input and result                                                           |
| ---------------------------------- | -------------------------------------------------------------------------- |
| `PercentileOfSorted(sorted, p)`    | Ascending doubles; linear interpolation at `p * (count - 1)`               |
| `PercentileNearestRank(sorted, p)` | Ascending doubles; rank `ceil(p * count)`, with zero selecting the minimum |
| `TryMedian(sorted, out median)`    | Ascending doubles; interpolated midpoint, with false and NaN on failure    |
| `AverageRanks(values, ranks)`      | One-based ranks in original order; ties receive their average rank         |
| `Spearman(x, y)`                   | Pearson correlation of the tie-averaged ranks                              |
| `KendallTauB(x, y)`                | Concordant minus discordant pairs, normalized with ties in each input      |

The sorted operations validate ascending order and NaN in O(n), then read the
requested rank without copying, sorting or allocating. Empty, unsorted or
NaN-containing inputs and percentiles outside [0, 1] produce NaN. Infinite bounds
use the existing percentile policy: equal infinities remain equal, one infinity
determines an interior value, and opposite infinities produce NaN. Finite extremes
interpolate without overflowing their difference.

Rank operations accept infinities as ordered values and reject NaN. Average ranks
returns false without writes for a short destination or NaN input; an empty input
succeeds. Its destination may overlap its input and any unused tail is preserved.
Correlations return NaN for mismatched lengths, fewer than two pairs, or a constant
input. They preserve both inputs, use pooled scratch arrays and run in O(n log n).
Pools may allocate when first used or when capacity grows.

## CSS cubic Bézier motion

`CubicBezier` in `WallstopStudios.UnityHelpers.Core.Math` stores the two control
points of a CSS easing from (0, 0) to (1, 1). Both input coordinates must be finite
and lie in [0, 1]; output coordinates may overshoot but must be finite.
`IsValid` reports that contract, including for deserialized values.

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Math;

CubicBezier ease = new(0.25f, 0.1f, 0.25f, 1f);
double progress = ease.Evaluate(0.5d);
AnimationCurve curve = ease.ToAnimationCurve(keyCount: 2);
```

`Evaluate` solves the input coordinate with bracketed Newton steps and a bisection
fallback, then evaluates the output coordinate. It allocates no managed storage.
Finite inputs outside [0, 1] follow the endpoint-line rules in the
[CSS easing specification](https://drafts.csswg.org/css-easing/#cubic-bezier-easing-functions).
Invalid controls or nonfinite input return NaN. The default value describes a
linear easing on [0, 1].

`ToAnimationCurve` subdivides the same cubic at uniform parameter intervals and
preserves each segment through weighted tangents. It accepts 2 through
`CubicBezier.MaximumKeyCount` (4096) keys. Two keys are sufficient for a
representable cubic; extra keys do not select another easing. Conversion allocates
key storage and a curve, and the curve clamps outside [0, 1].

Unity keys cannot represent a nonzero vertical handle with a finite tangent.
Conversion returns null for such handles, nonfinite float tangents or collapsed
float key times. `TryToAnimationCurve(keyCount, out curve)` reports the same refusal
as false and null. A valid easing can therefore evaluate successfully while its
curve conversion is refused. No approximation is silently substituted.

## Sorted bounds and reproducible paired shuffles

`LowerBound(value, comparer)` and `UpperBound(value, comparer)` accept mutable or
read-only spans and a struct implementing `IComparer<T>`. The span must already be
sorted by that comparer. Lower bound selects the first value that is not less than
the search value; upper bound selects the first strictly greater value. Both
return the span length when no such element exists, and zero for an empty span.
They run in O(log n), do not write the input and do not box the comparer.

To replay a seeded shuffle, keep the direction of the original loop. For two or more
entries, both directions make `count - 1` draws. They can produce different
permutations from the same seed.

| Single span                       | Paired spans                                           | Draw order                                      |
| --------------------------------- | ------------------------------------------------------ | ----------------------------------------------- |
| `first.Shuffle(random)`           | `first.Shuffle(second, random)`                        | `Next(i, count)` from index zero to `count - 2` |
| `first.ShuffleDescending(random)` | `first.ShuffleDescending(second, random)` (unreleased) | `Next(i + 1)` from the last index down to one   |

Each paired overload moves the entries at the same index together. For example,
shuffling four items and their labels in descending order calls `Next(4)`, `Next(3)`
and `Next(2)` once each across both spans.

The spans must occupy disjoint storage, even when their element types match.
Unequal lengths return `false` before any writes or draws. Equal lengths return
`true`, with no draws for empty or single-element spans. A null generator uses
`PRNG.Instance`. The operations allocate no managed storage after generator setup.
