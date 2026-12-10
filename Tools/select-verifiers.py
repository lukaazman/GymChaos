#!/usr/bin/env python3
"""Prints the stress suite for a list of changed paths (stdin, one per line).

Each selected verifier runs three times in one Unity process: normal, 120 ms
slow frames, normal. Prints nothing when no changed path maps to a verifier.
Only verifiers that CI already runs headless (the shard suites in
regression.yml, plus "extra" in verifier-map.json) can be selected.
"""
import fnmatch
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OWN_FILE = re.compile(r"GymChaos/Assets/Editor/GymChaos(\w+)Verifier\.cs$")


def known_verifiers(config):
    workflow = (ROOT / ".github/workflows/regression.yml").read_text(encoding="utf-8")
    names = [n for line in re.findall(r"^\s+suite: (\S+)$", workflow, re.M) for n in line.split(",")]
    return [n for n in names if "." not in n] + config["extra"]


def select(paths, config, known):
    """Returns (selected, dropped): direct matches first, then the "all" fallback."""
    direct, everything = [], False
    for path in paths:
        own = OWN_FILE.search(path)
        if own:
            direct.append(own.group(1))
        for rule in config["rules"]:
            if any(fnmatch.fnmatchcase(path, pattern) for pattern in rule["paths"]):
                if rule["verifiers"] == "all":
                    everything = True
                else:
                    direct.extend(rule["verifiers"])
    # A changed verifier's own file comes first: it must never fall past the cap.
    owned = [m.group(1) for m in map(OWN_FILE.search, paths) if m]
    wanted = owned + direct + (config["priority"] + known if everything else [])
    ordered = [n for n in dict.fromkeys(wanted) if n in known]
    skipped = [n for n in dict.fromkeys(wanted) if n not in known]
    if skipped:
        print("not run in CI, skipped: " + ",".join(skipped), file=sys.stderr)
    return ordered[: config["max"]], ordered[config["max"]:]


def suite(selected):
    return ",".join(f"{n},{n}@120,{n}" for n in selected)


def self_test(config, known):
    def pick(*paths):
        return select(list(paths), config, known)[0]

    scripts = "GymChaos/Assets/Scripts/"
    assert pick("README.md", "docs/a.md") == []
    assert pick(scripts + "GymVisitorAgent.Routing.cs")[:2] == ["Visitor", "VehicleDeparture"]
    assert "DoorwayPriority" in pick(scripts + "EnemyFighter.Visitor.cs")
    assert pick("GymChaos/Assets/Editor/GymChaosEyeBarVerifier.cs") == ["EyeBar"]
    assert pick(scripts + "GymShared.cs") == config["priority"]
    assert pick("GymChaos/Assets/Editor/GymChaosVerifierSuite.cs") == config["priority"]
    assert pick(scripts + "GymShared.cs", "GymChaos/Assets/Editor/GymChaosEyeBarVerifier.cs")[0] == "EyeBar"
    assert suite(["Police"]) == "Police,Police@120,Police"
    assert all(n in known for n in config["priority"])
    print("VERIFIER_SELECT_OK")


if __name__ == "__main__":
    settings = json.loads((ROOT / "Tools/verifier-map.json").read_text(encoding="utf-8"))
    available = known_verifiers(settings)
    if sys.argv[1:] == ["--self-test"]:
        self_test(settings, available)
    else:
        chosen, over = select([line.strip() for line in sys.stdin if line.strip()], settings, available)
        if over:
            print("over the limit, not stressed: " + ",".join(over), file=sys.stderr)
        print(suite(chosen))
