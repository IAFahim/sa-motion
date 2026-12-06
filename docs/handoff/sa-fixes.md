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
