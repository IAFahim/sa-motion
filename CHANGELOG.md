Unreleased
----------

- Frames, inertia conversions and a bounded quaternion drive (`SA.Motion.Mechanics`).
- Humanoid role contract, role mapping and a cited anthropometric profile (`SA.Humanoid`).
- Idempotent transition request logic; finished-transition early-out; totality guards.
- Contract review of the inertialization kernel against the plan, and a hostile-input fuzz.
- `ScalarDecay` no longer shortens a blend when the outgoing motion already moves toward the target. It caps that speed at the blend's own peak speed (1.875 x offset / blend time) instead, so a correction always lasts the blend time the caller asked for, never overshoots, and never snaps to the destination. A weapon that turned 158 deg in the outgoing clip's last frame (Dual Sword `Combo_Attack_05_All`, `Weapon_L`, -4680 deg/s) used to cut a 0.3 s blend to 0.123 s and turn 91.5 deg per frame; it now takes 0.3 s at up to 23.8 deg per frame. Speeds below the cap still carry over unchanged.
- `eng/verify.sh` runs every check in one command; `eng/unity.sh` and `eng/unity_start.sh` drive a headless Editor; GitHub Actions runs the portable checks.

0.1.0
-----

- Portable inertialization kernels, local NuGet consumer, Unity bridge, Linux player proof, cost probe.
