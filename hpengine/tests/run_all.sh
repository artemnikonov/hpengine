#!/bin/sh
# ALL HPEngine FRONTEND TESTS (hpengine/tests/*): build and run each project; exit 0 if all return 0, otherwise 1 with the name.
# No window (AudioTests SdlTest uses the dummy driver). --selftest-gpu is not included (needs a GPU: audit/selftest_gpu_redtest.sh).
#   sh hpengine/tests/run_all.sh [orig|self|all]   (default all)
# Class (CLAUDE.md §5): ORIG = expectations from the original's disassembly/decompile, its captured vectors or drawlog;
# SELF = port against itself or against a previous port (pacing, packaging, settings, ...): catches change, not correctness.
# Every project must be in exactly one list; an unlisted project fails the run.
ORIG="ActorFxTests AudioTests AuditAiTests AuditCanvasTests AuditPhysicsTests AuditWorldTests CoreFixesTests CoreNativesTests DebtWave1Tests DebtWave1WorldTests InputTests MeshLodTests RenderAuditTests TextureDetailTests VisibleFixesTests WaveA6Tests WaveBTests"
SELF="BoundaryTests HudTests InterpAuditTests LuaTests Mode3Tests PacingTests PackagingTests PadPromptsTests PhoneServicesTests PhoneTouchTests ProcTexTests SettingsTests ShadowPacingTests SpritesTests TextureOverrideTests TouchTests TravelTests ViewportTests"
cd "$(dirname "$0")" || exit 2
case "${1:-all}" in orig) want="$ORIG";; self) want="$SELF";; all) want="$ORIG $SELF";; *) echo "usage: run_all.sh [orig|self|all]"; exit 2;; esac
for p in */; do t=${p%/}; [ -f "$t/$t.csproj" ] || continue
  case " $ORIG $SELF " in *" $t "*) ;; *) echo "  UNCLASSIFIED $t (add it to ORIG or SELF in run_all.sh)"; exit 1;; esac; done
bad=0; n=0
# One parallel build of all projects (AllTests.proj); on failure fall back to building one by one,
# which names the project that does not build.
prebuilt=0; dotnet build AllTests.proj -m -nologo -v q > /dev/null 2>&1 && prebuilt=1
for t in $want; do
  # The public export (tools/publish_public.sh) carries only some suites and no audit/: there a listed suite may be absent.
  [ -f "$t/$t.csproj" ] || { [ -d ../../audit ] || { echo "  not exported: $t"; continue; }; echo "  MISSING $t"; bad=1; continue; }
  n=$((n + 1))
  if [ $prebuilt = 0 ] && ! (cd "$t" && dotnet build -nologo -v q > /dev/null 2>&1); then echo "  BUILD FAIL $t"; bad=1; continue; fi
  out=$(cd "$t" && timeout 1200 dotnet run --no-build 2>&1); rc=$?
  if [ $rc -ne 0 ]; then echo "  FAIL $t (rc=$rc): $(printf '%s\n' "$out" | tail -1 | cut -c1-120)"; bad=1; fi
done
[ $bad = 0 ] && { echo "FRONTEND TESTS PASS (${1:-all}, $n projects)"; exit 0; }
echo "FRONTEND TESTS FAIL"; exit 1
