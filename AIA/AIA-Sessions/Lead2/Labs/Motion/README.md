# GLB motion audit

Inspect a GLB, write expectations for the rig, and measure motion before and after a change. This copy contains the offline auditor, its HTML viewer generator and six small synthetic examples from the AIA motion lab. Python 3.11 or newer and NumPy are sufficient. Start a terminal in this directory.

## Run the controls

```text
python -B -m glbaudit audit fixtures/valid/walker24.glb --config fixtures/configs/walker24.json --out work/control
python -B -m glbaudit audit fixtures/broken/01_frozen_arm.glb --config fixtures/configs/walker24.json --out work/arm
```

The control should pass. The second example should return exit code 1. Open `work/arm/viewer.html` and jump from the frozen-arm finding to the corresponding pose. The same directory contains `report.md`, `report.json` and `events.csv`. Use a fresh output folder for each experiment. The tool can replace its own earlier reports in a reused folder.

| Supplied GLB under `fixtures` | Expected result with `walker24.json` |
| --- | --- |
| `valid/walker24.glb` | 401 checks passed |
| `broken/01_frozen_arm.glb` | MOTION_FROZEN |
| `broken/06_detached_jaw.glb` | CONTACT_DETACHED |
| `broken/07_staff_sliding.glb` | GRIP_SLIDING |
| `broken/08_foot_sliding.glb` | FOOT_SLIDING |
| `broken/10_broken_loop.glb` | LOOP_BROKEN |

Each of the five altered fixtures produced its named failure and passed the other 400 checks. The [example configuration](fixtures/configs/walker24.json) is specific to the synthetic walking sculpture.

## Inspect a real asset

```text
python -B -m glbaudit inspect ../../../../../Workshop/Reserve/eldar_vypers/eldar_vypers.glb
python -B -m glbaudit suggest ../../../../../Workshop/Reserve/eldar_vypers/eldar_vypers.glb --out work/vyper-draft.json
```

The workshop checked that `inspect` can read all four Reserve models. An artist still needs to identify intended contacts, pivots, ground, allowed movement, loops and idle holds. A rigid vehicle panel can correctly stay still. Use [the configuration reference](docs/CONFIG_REFERENCE.md) to edit the draft before running `audit`. A result on the example skeleton cannot certify a game unit.

Use `--baseline` with an earlier GLB and `--baseline-config` when its expected components differ. Inspect the frame before and after each warning. Compare at gameplay scale as well as close up. Keep source rigs and clips intact. [The original lab limitations](KNOWN_LIMITATIONS.md) describe the scope of its synthetic tests. See [the workshop build guide](../../../../../docs/developers.md) for related conversion tools.
