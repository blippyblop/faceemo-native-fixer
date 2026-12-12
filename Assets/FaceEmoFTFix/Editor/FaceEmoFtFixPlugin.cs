// NDMF plugin: makes FaceEmo's generated FX coexist with VRC native Face Tracking, at build time.
//
// Why at build time: FaceEmo regenerates its FX controller on every "Apply to Avatar", so hand edits to the
// generated assets are lost. And VRCFury's Face Tracking features only write the descriptor during preprocess,
// so the final FT blendshape names are not known in the scene. VRCFury's FT feature writes them from its own
// NDMF plugin in the Optimizing phase, so this pass runs in Optimizing too, immediately before Avatar
// Optimizer (which then still sees the FT shapes as "used" because the descriptor lists them).
// An earlier version ran in the Generating phase and saw an empty descriptor; that was the bug.
//
// What it does when a FaceEmoFtFix marker is present under the avatar root:
//   1. DEFAULT FACE: strips blendshape curves whose name is driven by native FT from the default-face clip.
//   2. BLINK layer: removes it (optional), so blink comes from FT only.
//   3. FACE EMOTE PLAYER: rewrites VRCAnimatorTrackingControl eyes Animation -> Tracking (optional).
using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

[assembly: ExportsPlugin(typeof(FaceEmoFTFix.FaceEmoFtFixPlugin))]

namespace FaceEmoFTFix
{
    public sealed class FaceEmoFtFixPlugin : Plugin<FaceEmoFtFixPlugin>
    {
        public override string QualifiedName => "dev.faceemo-ft-fix";
        public override string DisplayName => "FaceEmo FT Fix";

        // FaceEmo's layer names (AV3Constants.LayerName_*). Matched with Contains() to tolerate the
        // "[ USER EDIT ]" prefix and FaceEmo's per-mode sub-state machines.
        private const string DefaultFaceLayer = "DEFAULT FACE";
        private const string BlinkLayer = "BLINK";
        private const string FaceEmotePlayerLayer = "FACE EMOTE PLAYER";

        // FaceEmo states that are allowed to keep eyes = Animation (they are meant to override the face).
        private static readonly HashSet<string> EyesAnimationAllowed = new HashSet<string> { "BYPASS", "AFK" };

        protected override void Configure()
        {
            // Must run AFTER VRCFury's build-time Face Tracking feature (an NDMF plugin whose FT write lands in the
            // Optimizing phase) and BEFORE AAO's unused-blendshape sweep. Anchoring on AAO's plugin in Optimizing
            // gives exactly that window; anchoring on FaceEmo's passes (Generating) was too early and saw no FT names.
            InPhase(BuildPhase.Optimizing)
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("FaceEmo FT Fix", ctx =>
                {
                    var marker = ctx.AvatarRootObject.GetComponentInChildren<FaceEmoFtFix>(true);
                    if (marker == null) return;

                    var descriptor = ctx.AvatarDescriptor; // obsolete but valid; the replacement needs nadena.dev.ndmf.vrchat
                    if (descriptor == null || !descriptor.enableFaceTracking)
                    {
                        Debug.Log("[FaceEmo FT Fix] marker found but Face Tracking is not enabled on the avatar descriptor; nothing to do.");
                        return;
                    }

                    var ftNames = CollectNativeFtBlendshapeNames(descriptor);
                    var fx = GetFxLayer(descriptor);

                    // Diagnose the two ways this pass can be a no-op, explicitly and separately.
                    if (fx == null)
                    {
                        Debug.LogWarning("[FaceEmo FT Fix] No FX layer on the avatar; FaceEmo may not be applied. Nothing to do.");
                        return;
                    }
                    if (ftNames.Count == 0)
                    {
                        Debug.LogWarning($"[FaceEmo FT Fix] Face Tracking is enabled but the descriptor has 0 mapped blendshape names at this point "
                                         +$"(sets={(descriptor.faceTrackingBlendshapesSetList == null ? 0 : descriptor.faceTrackingBlendshapesSetList.Count)}, "
                                         +$"meshes={(descriptor.faceTrackingMeshes == null ? 0 : descriptor.faceTrackingMeshes.Count)}). "
                                         +"If your FT mappings come from a build-time tool, this pass is running before it wrote them.");
                    }

                    int strippedCurves = 0, strippedShapes = 0, rewrittenEyes = 0;
                    bool removedBlink = false;

                    // ---- 1 + 2: default-face clip and blink layer -------------------------------
                    if (marker.stripFtShapesFromDefaultFace && ftNames.Count > 0)
                    {
                        var layerIndex = FindLayerIndex(fx, DefaultFaceLayer);
                        if (layerIndex >= 0)
                        {
                            var names = new HashSet<string>();
                            foreach (var clip in CollectClips(fx.layers[layerIndex].stateMachine))
                            {
                                strippedCurves += StripBlendshapeCurves(clip, ftNames, names);
                            }
                            strippedShapes = names.Count;
                        }
                    }
                    if (marker.removeBlinkLayer)
                    {
                        var blinkIndex = FindLayerIndex(fx, BlinkLayer);
                        if (blinkIndex >= 0)
                        {
                            // Removing the layer also removes the "blink off" parameter driver wiring that lives in it.
                            fx.RemoveLayer(blinkIndex);
                            removedBlink = true;
                        }
                    }

                    // ---- 3: eyes Animation -> Tracking in the emote player ------------------------
                    if (marker.unfreezeEyes)
                    {
                        var emoteIndex = FindLayerIndex(fx, FaceEmotePlayerLayer);
                        if (emoteIndex >= 0) rewrittenEyes = UnfreezeEyes(fx.layers[emoteIndex].stateMachine);
                    }

                    EditorUtility.SetDirty(fx);

                    if (marker.verboseLog) Debug.Log("[FaceEmo FT Fix] FT-driven shapes: " + string.Join(", ", ftNames.OrderBy(n => n)));
                    Debug.Log($"[FaceEmo FT Fix] FX '{fx.name}': stripped {strippedCurves} curve(s) over {strippedShapes} FT shape(s) from '{DefaultFaceLayer}', " +
                              $"blink layer removed: {removedBlink}, eye tracking-control states rewritten: {rewrittenEyes}.");
                });
        }

        // ---- helpers ---------------------------------------------------------------------

        private static HashSet<string> CollectNativeFtBlendshapeNames(VRCAvatarDescriptor descriptor)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var sets = descriptor.faceTrackingBlendshapesSetList;
            if (sets == null) return names;
            foreach (var set in sets)
            {
                if (set == null) continue;
                AddAll(names, set.faceTrackingBlendshapeNames);
            }
            // Parameter behaviours that target a blendshape directly also count as FT-driven.
            var behaviors = descriptor.faceTrackingParameterBehaviors;
            if (behaviors != null)
            {
                foreach (var b in behaviors)
                {
                    if (b == null) continue;
                    if (b.targetMode == VRCAvatarDescriptor.ParameterBehaviorTargetMode.ApplyToBlendshape
                        || b.targetMode == VRCAvatarDescriptor.ParameterBehaviorTargetMode.LimitBlendshapeMin
                        || b.targetMode == VRCAvatarDescriptor.ParameterBehaviorTargetMode.LimitBlendshapeMax)
                    {
                        if (!string.IsNullOrEmpty(b.targetBlendshapeName)) names.Add(b.targetBlendshapeName);
                    }
                }
            }
            return names;
        }

        private static void AddAll(HashSet<string> into, string[] values)
        {
            if (values == null) return;
            foreach (var v in values) if (!string.IsNullOrEmpty(v)) into.Add(v);
        }

        private static AnimatorController GetFxLayer(VRCAvatarDescriptor descriptor)
        {
            foreach (var layer in descriptor.baseAnimationLayers)
            {
                if (layer.type == VRCAvatarDescriptor.AnimLayerType.FX && layer.animatorController != null)
                    return layer.animatorController as AnimatorController;
            }
            return null;
        }

        private static int FindLayerIndex(AnimatorController fx, string namePart)
        {
            for (int i = 0; i < fx.layers.Length; i++)
            {
                var n = fx.layers[i].name;
                if (n != null && n.Contains(namePart)) return i;
            }
            return -1;
        }

        private static IEnumerable<AnimationClip> CollectClips(AnimatorStateMachine sm)
        {
            var seen = new HashSet<AnimationClip>();
            var stack = new Stack<AnimatorStateMachine>();
            stack.Push(sm);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                foreach (var child in current.stateMachines) stack.Push(child.stateMachine);
                foreach (var st in current.states) CollectMotion(st.state.motion, seen);
            }
            return seen;
        }

        private static void CollectMotion(Motion motion, HashSet<AnimationClip> into)
        {
            if (motion == null) return;
            var clip = motion as AnimationClip;
            if (clip != null) { into.Add(clip); return; }
            var tree = motion as BlendTree;
            if (tree == null) return;
            // Guard against cyclic blend trees.
            var visited = new HashSet<BlendTree>();
            WalkTree(tree, into, visited);
        }

        private static void WalkTree(BlendTree tree, HashSet<AnimationClip> into, HashSet<BlendTree> visited)
        {
            if (tree == null || !visited.Add(tree)) return;
            foreach (var child in tree.children)
            {
                if (child.motion is BlendTree sub) WalkTree(sub, into, visited);
                else CollectMotion(child.motion, into);
            }
        }

        private static int StripBlendshapeCurves(AnimationClip clip, HashSet<string> ftNames, HashSet<string> namesHit)
        {
            int removed = 0;
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (!binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                var shape = binding.propertyName.Substring("blendShape.".Length);
                if (!ftNames.Contains(shape)) continue;
                // Keep the curve object so the clip is re-imported dirty; then remove it.
                AnimationUtility.SetEditorCurve(clip, binding, null);
                namesHit.Add(shape);
                removed++;
            }
            return removed;
        }

        private static int UnfreezeEyes(AnimatorStateMachine sm)
        {
            int rewritten = 0;
            var stack = new Stack<AnimatorStateMachine>();
            stack.Push(sm);
            var seen = new HashSet<AnimatorStateMachine>();
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!seen.Add(current)) continue;
                foreach (var child in current.stateMachines) stack.Push(child.stateMachine);
                foreach (var childState in current.states)
                {
                    var state = childState.state;
                    if (state == null) continue;
                    // BYPASS / AFK are deliberate full-face overrides: leave them alone.
                    if (EyesAnimationAllowed.Contains(state.name)) continue;
                    foreach (var behaviour in state.behaviours)
                    {
                        var tc = behaviour as VRC_AnimatorTrackingControl;
                        if (tc == null) continue;
                        if (tc.trackingEyes == VRC_AnimatorTrackingControl.TrackingType.Animation)
                        {
                            Undo.RecordObject(tc, "FaceEmo FT Fix: eye tracking");
                            tc.trackingEyes = VRC_AnimatorTrackingControl.TrackingType.Tracking;
                            EditorUtility.SetDirty(tc);
                            rewritten++;
                        }
                    }
                }
            }
            return rewritten;
        }
    }
}
