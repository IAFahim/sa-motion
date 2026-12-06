# Round 2 review handoff

The working changes are in `portable-sa` at `8fffe5e` and `com.sa.unity` at `bf26240`, both on `packet/sa-fixes`.

Full-layer override evaluation aligns samples to the greatest effective weight per bone. The lowest clip index wins a tie, with the remaining contribution fields providing a deterministic order for repeated clip indices. The portable evaluator orders each layer before evaluating the bones. The Unity CPU and GPU paths reuse the same layer order, and additive contributors retain their original within-layer order. The public streaming `PoseMath.Add` accumulator uses its pre-Round-1 alignment. Full-layer evaluation has all of the samples needed to select the anchor up front.

The clip-source interface is in `SA.Motion.Unity`, with a type forward from `SA.Runtime`. Ragdoll authoring also implements the existing `IMotionClips` contract so core `b367533` discovers the flinch. The package manifest versions are unchanged.

The unchanged-hemisphere parity probe compared 60 frames containing 1 to 128 override contributors against the Round 1 DLL. Both outputs had SHA-256 `831A9C587076A8F3468BB26A8984DBB8082FCF6486B34271CBB1A6C6F2B3DDAB`. The timed reverse-crossfade test compares the synchronized rates and phases to the pre-Round-1 arithmetic, bit for bit.

Roslyn used Unity 7000.0.0a22 with Studio's resolved package references and source generators. The compatibility probe compiled core `b367533` from its source and built the Timeline, Reactions and IK packages against those outputs. Offline shader compilation and SPIR-V validation passed for `EvaluatePose`, `Skin`, `CopySkinMatrices` and `CopySkinInfluences`.

Unity EditMode, Burst runtime and graphics dispatches remain for the reviewer. The `SA.Tests` regressions exercise masked or fading override anchors, mirrored scale matrices, rejected playback and pending seeks, adaptive clip budget, and extraction conflicts. Explicit test `AnotherWorldCanGrowTheInfluenceBufferWithoutLosingLiveSkinData` exercises the copy boundary with two live worlds. Run that test on Direct3D 11 and the normal EditMode suite on Vulkan.

`dotnet build SA.Motion.sln --configuration Release` passed before and after with zero warnings and errors, using writable caches backed by local NuGet packages. `eng/verify.sh --no-unity` reached 12 VSTest socket errors in each run. The same tests were built and run with the in-process xUnit runner.

| Library target | Before | After |
| --- | --- | --- |
| net10.0 | 879 passed, 0 failed, 2 skipped | 883 passed, 0 failed, 2 skipped |
| netstandard2.1 | 879 passed, 0 failed, 2 skipped | 883 passed, 0 failed, 2 skipped |

The two SOMA tests per target require optional evaluation data. The bridge rebuild with `python3 eng/pack_bridge.py` and the source and bridge artifact checks all passed. The branch heads and Unity-serialized files are unchanged.

## Round 3

The worktrees are on `packet/sa-fixes` at `f63c628` (portable) and `5ec76a8` (Unity core). Round 3 edits are uncommitted.

The Unity README documents the strongest effective weight and lowest clip index tie break for override rotations. The three-clip crossover produced about +36.1701°, +36.1484° at the tie, and −36.1701°. The portable CPU and the unchanged compute kernel dispatched in SwiftShader agreed within 0.0000022° on those three cases. The portable regression also checks bit-identical results after reordering contributions.

Synchronized playback now combines cycle-weighted forward and reverse rates by effective weight. The first reverse clip at zero fade leaves the outgoing rate and phase bit-identical, and its first positive fade changes the rate smoothly. The same-direction tests use the previous arithmetic as their reference.

Canonical blend ordering uses a caller-owned scratch span. The Unity timeline adapters reserve native storage with their bound contribution capacity. The 128-contribution, 256-bone portable test measured zero warm managed bytes and matched the round-2 pose bytes. A separate 60-case comparison also matched all round-2 pose bytes. Standalone Burst compiled and ran the large case with a .NET 10 caller against the packaged bridge DLLs using Unity's CoreCLR player libraries and produced the same bytes.

The five Unity manifests pin the paired versions. Animation Library extraction compares NFC-normalized paths with ordinal case-insensitive matching before writing. An offline preflight comparison rejected both Unicode collisions, including a case variant, and accepted distinct paths. The Unity 7000.0.0a22 Roslyn probe compiled 21 assemblies against Studio's PackageCache with zero warnings and errors.

`dotnet build SA.Motion.sln --configuration Release` passed before and after with zero warnings and errors using local NuGet packages. `eng/verify.sh --no-unity` reached 12 VSTest socket errors before and after. The in-process xUnit runner completed all 12 test projects for each target. `net10.0` and `netstandard2.1` each went from 883 passed, 0 failed, 2 skipped to 888 passed, 0 failed, 2 skipped. The two SOMA tests per target require optional evaluation data. `python3 eng/pack_bridge.py` rebuilt the bridge, and the source and artifact checks passed.

Unity EditMode, Burst job execution inside Unity, the hardware graphics runs, and a clean Git UPM import remain reviewer checks. Unity must generate `IRigClipSource.cs.meta` before the clean import.
