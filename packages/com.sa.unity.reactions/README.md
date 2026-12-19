# SA Reactions

Physics-driven characters for Unity Physics (Entities 6.7, Unity 7000.0).

## What it does

- `RagdollAuthoring` on a rig builds a 15-body ragdoll automatically: colliders, masses (published segment fractions), joints and per-joint drives. A humanoid Animator is used when there is one; otherwise the names are mapped by `SA.Humanoid` and validated (Robot Kyle is a generic rig and works that way).
- Each tick the ragdoll is pulled toward the animation by two things: per-joint angular drives (`PoseDriveSystem`) and velocity tracking of every body toward its animated pose (`PoseTrackSystem`). Strength scales both.
- `RagdollHit` buffer elements push the character. The impulse spreads over the whole body by mass, a share goes to the struck body, and strength drops with the size of the hit. A big enough hit makes the character limp.
- After `LimpSeconds` the ragdoll is reset to the animation pose and strength ramps back.
- Bones keep their animated lengths. Physics supplies rotations, plus the pelvis translation which moves the whole skeleton.

## Setup

Add `com.sa.motion.unity` and `com.sa.unity.reactions` to the project manifest next to `com.sa.unity`. Put `RagdollAuthoring` next to `RigAuthoring` (CPU engine) on a unit-scale rig inside a subscene.

## Demo

Import the `Reactions Demo` sample and run `Tools/SA/Build Reactions Demo`. It builds and opens the demo with the Humanoid Clips mannequin (`com.humanoid.clips`), in `Assets/ReactionsDemo/ReactionsDemoUAL.unity`; `Tools/SA/Build Reactions Demo (UAL)` does the same. When the project has a Robot Kyle set up as `Assets/SA Demo/Kyle SA Cpu.prefab` with `Assets/SA Demo/UpperBody.mask`, the first menu builds the Kyle version instead, in `Assets/ReactionsDemo/ReactionsDemo.unity`. No package ships Robot Kyle, and the Console says which version was built. Keys 1 to 4 deliver a shove, a front shove, a head hit and a knockdown; the same hits also run on a timer. See `docs/demo.md` in the repository for what it shows and what it does not.

## Limits

- Not a balance controller. The character stands because it is tracked toward its animation, not because it steps or shifts weight. The ported balance code in `SA.ReactionControl` is merged but not wired in.
- Joints are cone-and-twist with limits in the range of Unity's own ragdoll wizard (cone up to 63 degrees, twist -50 to 70). Cones near 170 degrees explode under a hard knockdown; `RagdollAuthoring.JointMode` 1 gives ball-and-socket.
- No get-up animation: after a knockdown the pose is reset.
- One unit-scale rig per ragdoll; pooled instances share collision groups.
