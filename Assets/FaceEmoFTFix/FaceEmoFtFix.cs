// Runtime marker for the native-Face-Tracking + FaceEmo build-time fix.
// Put this component on any object under an avatar that uses FaceEmo and VRC native face tracking.
// It is IEditorOnly: the build pass reads it, it never reaches the uploaded avatar.
using UnityEngine;
using VRC.SDKBase;

namespace FaceEmoFTFix
{
    [AddComponentMenu("FaceEmo FT Fix")]
    [DisallowMultipleComponent]
    public sealed class FaceEmoFtFix : MonoBehaviour, IEditorOnly
    {
        [Tooltip("Remove blendshapes driven by VRC native Face Tracking from FaceEmo's DEFAULT FACE reset clip, " +
                 "so the animator stops pinning them to 0. Other face shapes are still reset between expressions.")]
        public bool stripFtShapesFromDefaultFace = true;

        [Tooltip("Delete FaceEmo's BLINK layer so EyeClosedLeft/Right are driven by face tracking only. " +
                 "Has no effect if 'Replace blink with animation' is already off in FaceEmo.")]
        public bool removeBlinkLayer = true;

        [Tooltip("Rewrite FaceEmo's tracking-control states from Animation to Tracking for eyes and eyelids, " +
                 "so gesture expressions don't freeze gaze/blink. BYPASS and AFK states are left as FaceEmo made them.")]
        public bool unfreezeEyes = true;

        [Tooltip("Also log the names that were stripped, for debugging.")]
        public bool verboseLog;
    }
}
