# Reactions on touch screens and scene changes

The imported Reactions sample now has Shove, Front, Head and Knockdown buttons. The keys 1–4 and the timer use the same impulses. Turn off Auto to repeat an impact by hand. The controls wait for the physical bodies to spawn. The hit name appears for two seconds.

This belongs in the Unity sample because input, the safe area, system handles, entity lifetime, frame pacing and the physics timestep belong to the host. The portable solver and the runtime packages are unchanged. The sample restores the previous physics step and disabled systems when a scene unloads. Its floor uses the existing collider cleanup system. Player telemetry is opt-in. Enable both Write Telemetry and Record In Player to write diagnostics to the app data directory on exit.

Studio's Animation Lab Play Mode suite ran on Linux Vulkan with the Android target. Four tests passed. The scene-switching test visited the Humanoid Clips Reactions scene twice. On each visit it triggered all four controls through the same handler, checked impulse magnitudes and consumption, and returned to the animated crowd. It checked both a new physics singleton and an existing one, and verified that no ragdoll or owned floor was left behind. This exercised the handlers in Play mode. It did not inject touchscreen events on a device.

After updating the package, refresh the imported sample script. Keep local edits when updating existing imports.
