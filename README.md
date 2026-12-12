# FaceEmo FT Fix

A tiny build-time patch that lets **[FaceEmo](https://github.com/suzuryg/face-emo)** and **VRChat native Face Tracking** (SDK 3.10.6+) coexist on the same avatar. No hand-editing of FaceEmo's generated assets, and it survives every FaceEmo "Apply to Avatar".

Tested on Unity 2022.3.22f1, VRChat SDK 3.10.6, Modular Avatar 1.16.2, VRCFury 1.1470.0, Avatar Optimizer 1.9.25, FaceEmo 1.7.0.

## Why it's needed

FaceEmo bakes an always-on FX layer, `[ USER EDIT ] DEFAULT FACE`, whose clip resets every face blendshape to 0 so expressions start from a clean face. If those shapes are the ones native face tracking drives, the animator's constant 0 overrides the tracking values and the face stays still. Two related FaceEmo behaviours compound it: it replaces blink with animation, and its emote states set *Tracking Control → Eyes: Animation*, which freezes gaze while a gesture expression is held.

## What it does

An NDMF pass that runs **after VRCFury's build-time Face Tracking feature and before Avatar Optimizer** (i.e. once the final FT blendshape names are known) and rewrites FaceEmo's layers in the merged FX:

| Toggle (default on) | Effect |
|---|---|
| **Strip Ft Shapes From Default Face** | Removes blendshape curves driven by native FT from the default-face clip. Every other face shape is still reset between expressions. |
| **Remove Blink Layer** | Deletes FaceEmo's `BLINK` layer, so `EyeClosedLeft/Right` come from tracking only. |
| **Unfreeze Eyes** | Rewrites `VRCAnimatorTrackingControl` eyes from *Animation* to *Tracking* in the emote layer. FaceEmo's `BYPASS` and `AFK` states are left as designed. |

It reads the FT names from the descriptor at build time, so it works with hand-configured Blendshapes Sets **and** with mappings that VRCFury's Face Tracking feature writes during the build.

## Install

**Option A — unitypackage.** `Assets > Import Package > Custom Package…` and pick `FaceEmoFTFix-1.0.0.unitypackage` from the [v1.0.0 release](../../releases/tag/v1.0.0) (or `release/` in a checkout).

**Option B — VCC / VPM.** Add this repository as a VPM listing (`vcc://vpm/addRepo?url=<raw URL of index.json>`), then add *FaceEmo FT Fix* to the project.

**Option C — plain copy.** Copy the `Assets/FaceEmoFTFix` folder into any project's `Assets/`.

Requires VRC SDK Avatars 3.10.6 or newer, NDMF, and FaceEmo.

## Use

1. Drag `Assets/FaceEmoFTFix/FaceEmo_FT_Fix.prefab` onto the avatar root (anywhere under the avatar works).
2. Leave it as a **sibling** of FaceEmo's `FaceEmoPrefab`, not a child of it — FaceEmo deletes and recreates its own prefab on re-apply.
3. Build & Publish. The component is `IEditorOnly` and never reaches the uploaded avatar.

## Verify it ran

Open the console after a build and look for:

```
[FaceEmo FT Fix] FX 'VRCFury FX': stripped 76 curve(s) over 38 FT shape(s) from 'DEFAULT FACE', blink layer removed: True, eye tracking-control states rewritten: 86.
```

If it says `stripped 0 … rewritten: 0`, the marker is on an avatar whose FX has nothing to strip, or Face Tracking isn't enabled — the warning lines above it say which. If it reports `0 mapped blendshape names at this point`, Face Tracking is on but no tool has written the mappings yet.

## Behaviour to expect in game

- Idle face: driven by tracking.
- Gesture expression held: expression animates, eyes keep tracking.
- After an expression: FT-driven shapes are no longer reset to 0 by the default clip; tracking writes them every frame, so this is invisible while tracking is live. Without a tracking source a residual expression can linger.
- Blink comes from tracking only; FaceEmo's in-game "Blink OFF" toggle has no effect.

## Not covered

- The viseme/lip-sync side of FaceEmo is untouched.
- `BYPASS` and `AFK` faces still set eyes to Animation by FaceEmo's design.

## License

MIT — see [LICENSE](LICENSE).
