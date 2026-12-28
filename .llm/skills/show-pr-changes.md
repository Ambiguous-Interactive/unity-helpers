# Skill: Show PR Changes

<!-- trigger: pr-media, before-after, screenshot, clip, webp, gif, benchmark-table | Show a pull request's change with before/after pictures, clips and benchmark tables | Core -->

## When to Use

- You open a pull request or change its description. Every description needs the before/after table.
- A change is visible, moves, or claims to be faster or to allocate less.

## What Each Change Needs

| The change                | Show                                                      |
| ------------------------- | --------------------------------------------------------- |
| Looks different           | One still on each side                                    |
| Moves, drags or animates  | One WebP or GIF on each side, 45 fps or more              |
| Behaves differently       | A few words on each side, such as `Throws` and `Loads`    |
| Runs faster or allocates  | The performance table, with CPU time **and** bytes        |
| Is documentation or tools | A few words on each side, or a still of the rendered page |

Follow these rules so that a reader understands the change in seconds:

- One row for each change that a reader can notice. Use at most five rows.
- Name the row after the situation: `Drag X with two objects selected`. Do not name the class.
- Show the same scene, size and input on both sides. Only the change may differ.
- Crop to the part that matters. Show the wrong value or the missing part, not a whole window.
- Capture both sides from real code. Never draw, edit or stage a result.
- If nothing moves on one side of a clip, use a still on that side.
- If a side cannot be captured, say so in the table. Do not leave the row out.

## Body

```markdown
DISCLOSURE: LLM-GENERATED TEXT

**Why:** Editing one number changed the others on every selected object.

**What:**

- Editing X now changes only X.

|                                  | Before    | After     |
| -------------------------------- | --------- | --------- |
| Drag X with two objects selected | <picture> | <picture> |

Fixes #123
```

Performance work adds one table and one line about the setup:

```markdown
| Case                   | CPU before | CPU after | Allocated before | Allocated after |
| ---------------------- | ---------- | --------- | ---------------- | --------------- |
| Redraw with one object | 0.84 ms    | 0.80 ms   | 8.3 KB           | 8.3 KB          |

Unity 6000.6 editor, best of three runs for each side.
```

Include the case that got slower, and say why. A table that shows only wins hides a cost.

## Capture Stills

`EditorSurfaceCapture` in `Tests/Editor/Capture` draws UI Toolkit or IMGUI content offscreen and
writes a PNG. It needs a graphics device, so CI cannot run it. It is internal to its test assembly:

1. Write a temporary test in `Tests/Editor/Capture`. Do not commit it.
2. Run it with [unity-mcp-fixture-runner](./unity-mcp-fixture-runner.md) for the after side.
3. Commit your work. Stop if `git status --porcelain -- Runtime Editor` still lists a file: the
   next command overwrites edits that are not in a commit. Then load the old code with
   `git restore --source=<base> --staged --worktree -- Runtime Editor`. Add `package.json` to both
   commands if you changed it. Keep `Tests`, because the harness must stay the same,
   unless the harness is what you changed.
4. Wait until Unity compiles without errors, then run the test again for the before side. After a
   compile error Unity keeps the new code, so move aside each test that uses a new member.
5. Go back with the same command and `--source=HEAD`. Put the tests back and check `git status`.

```csharp
using InspectorSurface surface = InspectorSurface.Create(targets, 340f, 150f, drawHeader: false);
EditorSurfaceCapture.Capture(surface.Root, canvasWidth: 360, canvasHeight: 700, "after.png");
```

`InspectorSurface` adds the background and the label width of a real Inspector. Look at each image
before you post it: a blank image is a valid PNG.

## Capture Clips

`CaptureFrames` keeps the content alive and writes one PNG for each frame:

```csharp
EditorSurfaceCapture.CaptureFrames(surface.Root, 360, 700, paths, frame => SendInput(frame));
```

- Send the same input on both sides, frame by frame. For IMGUI, pass mouse events to
  `IMGUIContainer.HandleIMGUIEvent`, as `TestIMGUIExecutor` does. A number label needs two
  `MouseDrag` events before it reacts.
- Change the picture in every moving frame. Encoders join equal frames, so a drag that changes
  every second frame becomes a 30 fps clip.
- Set `surface.Root.style.height`. Each frame is cropped to the content, and a clip needs frames of
  one size.
- Editor time does not follow the frames. For an animation, set the animated value for each frame.
- Hold still for about half a second at the start and end, so a loop is easy to follow. A stop in
  between must last 300 ms or more.
- Aim for four seconds or less.

Join the frames at 60 fps. Name them with leading zeros, such as `007.png`:

```python
# uv run --isolated --with pillow python3 clip.py FRAMES_FOLDER OUT.webp
import sys
from pathlib import Path
from PIL import Image

frames = [Image.open(path).convert("RGB") for path in sorted(Path(sys.argv[1]).glob("*.png"))]
durations = [17 if index % 3 else 16 for index in range(len(frames))]
frames[0].save(sys.argv[2], save_all=True, append_images=frames[1:], duration=durations, loop=0, lossless=True)
```

A GIF stores hundredths of a second. Use 20 ms for each frame, which is 50 fps. Browsers slow down
frames of 10 ms or less.

## Post Pictures

```bash
npm run pr:media -- check before.webp after.webp
npm run pr:media -- post --topic fix-drag \
  --row "Drag X with two objects" before.webp after.webp \
  --row "Type a number" none typed.png
```

`post` checks each file, commits it to the `pr-media` branch and prints the table for the
description. Use `none` when a side does not exist. Links name a commit, so they never change. If
the push waits or fails, add `--remote git@github.com:<owner>/<repo>.git`.

- The `pr-media` branch holds only pictures. Never merge it, and never add pictures to the pull
  request's own branch for its description. Every full clone downloads it, so keep files small.
- The branch is public. Check each picture for names, paths and content from other projects.
- Open the pull request after posting and check that each picture loads.

## Measure Performance

Measure CPU time and allocated bytes, before and after. Follow
[unity-mcp-measurement](./unity-mcp-measurement.md).

- Alternate the sides in one session, and take the best of three runs for each.
- Take bytes from the editor with `AllocationMeasurement`. Release players cannot count them.
- Take the CPU time of runtime code from a Release player if you can, and of editor code from the
  editor. Say under the table which one you used.
- Measure IMGUI inside a real window redraw. Unity logs an error for each field that is drawn
  outside a window, and the logging then dominates the time and the bytes.
- Include the common case, the largest realistic case, and any case that the change makes slower.
