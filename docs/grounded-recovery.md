# Grounded recovery anchor

Use `GroundedRecoveryAnchor.TryFit` once at the handoff from a settled ragdoll to a selected get-up clip. Supply the world root position, settled world pelvis position and facing direction, and the pelvis position and facing direction in the first clip frame's model space. The host selects the clip and a stable semantic facing direction; this call does not infer prone/supine from an unsteady bone.

The returned rigid transform maps model to world with yaw only (Y up). Its root Y is exactly the supplied support height. The projected pelvis and facing match in XZ within float precision. Movement from the current root to the returned root, including vertical movement, must fit `maxRootMove`; the remaining pelvis Y mismatch must fit `maxPelvisHeightError`. Both bounds are inclusive and measured in the same units as the positions. A degenerate, tiny or nearly vertical heading, invalid input, excessive movement or an unrepresentable fit returns false with identity output. On false, keep the existing pose; do not apply the output.

Snapshot the last rendered bones before changing the actor root. Re-express each hierarchy root bone under the inverse fitted transform to preserve its old world pose. The existing pose transition/inertialization can then blend those bones onto the clip. The anchor alone does not preserve limb poses, drive rigid bodies, sense terrain, choose clips or establish Unity visual continuity.

## Unity sample physics ownership

Opening the authored Reactions sample by itself can create its temporary floor and set its preferred timing and physics. This requires its single active GameObject scene, its own SubScene, and no foreign ECS bodies at startup. If an additive scene loads, the sample releases the floor and restores those settings; it does not re-claim them until reopened. Standalone mode is not for scripts that later insert foreign bodies into the same scene.

Opening the sample additively uses the host's existing ECS physics, timing and physical support. The demo creates no ground collider in that mode, so the host must provide one if its characters should stand. Placement and input still target the sample's streamed rigs. The demo does not isolate ordinary contacts between already-loaded ragdoll bodies and other bodies in the default physics world. Use a separately configured physics world if that additional isolation is required.
