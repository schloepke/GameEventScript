#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Controls for the verification tiers of scripts/verify.sh, from its `--list` plans; nothing is run.

Each tier contains the one before (a fast-only check counts through the fuller check that repeats it), the full tier
contains every command the AGENTS.md section "Standard verification" names, and every script a workflow job runs is
planned in the tier that job belongs to, or is listed below as CI-only with its reason.
"""

from pathlib import Path
import re
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[1]
VERIFY = ROOT / "scripts/verify.sh"
TIERS = ("fast", "full", "pr", "ci")

# The tier that must run the scripts of a workflow job; (workflow, None) applies to every other job of the workflow.
JOB_TIERS = {
    ("csharp-ci.yml", None): "full",
    ("swift-ci.yml", None): "full",
    ("swift-ci.yml", "distribution"): "ci",
    ("swift-ci.yml", "linux-minimum"): "ci",
    ("swift-ci.yml", "linux"): "ci",
    ("typescript-ci.yml", None): "full",
    ("website.yml", None): "pr",
    ("cli-distribution.yml", "controls"): "full",
    ("cli-distribution.yml", None): "ci",
    ("csharp-tool-packages.yml", None): "ci",
    ("csharp-release-candidate.yml", None): "ci",
    ("release-upgrade.yml", None): "ci",
    ("csharp-performance.yml", None): "ci",
    ("swift-performance.yml", None): "ci",
}

# Scripts of the workflows that no local tier runs, with the reason; AGENTS.md repeats this list.
CI_ONLY = {
    "scripts/ci-swift-scope.py": "selects the jobs from the pull request's changed paths (its controls run in full)",
    "scripts/ci-swift-result.py": "combines the results of the CI jobs (its controls run in full)",
    "scripts/publish-website.py": "publishes the website",
    "scripts/publish-csharp-packages.sh": "publishes to NuGet",
    "scripts/publish-csharp-tools.py": "needs the tool packages of all seven targets",
    "scripts/collect-cli-release.py": "needs the CLI archives of all targets and publishes them",
    "scripts/require-verified-release.py": "reads the GitHub runs of a tagged commit",
    "scripts/test-csharp-performance.sh": "elapsed-time gate, separate and profile-matched",
    "scripts/test-swift-performance.sh": "elapsed-time gate, separate and profile-matched",
    "scripts/test-release-performance.py": "elapsed-time comparison with the last release on the performance runner",
}

SCRIPT = re.compile(r"(?<![\w/.-])((?:examples/card-game/)?scripts/[\w.-]+\.(?:py|sh|mjs))")


def plan(tier):
    # fast without selection by the changed files; scripts/test-verification-scope.py checks the selection.
    selection = ["--all"] if tier == "fast" else []
    output = subprocess.run(["bash", str(VERIFY), "--list", *selection, tier], cwd=ROOT, check=True,
                            capture_output=True, text=True).stdout
    checks = []
    for line in output.splitlines():
        state, name, level, covered, command = line.split("\t")
        checks.append(dict(state=state, name=name, level=level, covered=covered, command=command))
    return checks


def functions():
    """The bodies of verify.sh's shell functions, which a planned command may name."""
    text = VERIFY.read_text(encoding="utf-8")
    return {match[1]: match[2] for match in re.finditer(r"^(\w+)\(\) \{\n(.*?)^\}", text, re.MULTILINE | re.DOTALL)}


def expanded(command, bodies, seen=None):
    """A planned command with the functions and repository shell scripts it runs, recursively."""
    seen = set() if seen is None else seen
    command = "\n".join(line for line in command.splitlines() if not line.lstrip().startswith("#"))
    text = command
    # A line that starts with a function of verify.sh calls it.
    for line in command.splitlines():
        words = line.split()
        if words and words[0] in bodies and words[0] not in seen:
            seen.add(words[0])
            text += "\n" + expanded(bodies[words[0]], bodies, seen)
    for script in re.findall(r"scripts/[\w.-]+\.sh", command):
        path = ROOT / script
        if script not in seen and path.is_file():
            seen.add(script)
            text += "\n" + expanded(path.read_text(encoding="utf-8"), bodies, seen)
    return text


def normalized(text):
    return " ".join(text.replace('"', "").replace("'", "").split())


def workflow_scripts():
    """(workflow, job, script) for every repository script a workflow job runs."""
    found = []
    for workflow in sorted((ROOT / ".github/workflows").glob("*.yml")):
        job = None
        in_jobs = False
        for line in workflow.read_text(encoding="utf-8").splitlines():
            if line.startswith("jobs:"):
                in_jobs = True
                continue
            match = re.match(r"^  ([\w-]+):\s*$", line)
            if in_jobs and match:
                job = match[1]
                continue
            if job and not line.lstrip().startswith("#"):
                for script in SCRIPT.findall(line):
                    found.append((workflow.name, job, script))
    return found


class VerificationTiers(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.plans = {tier: plan(tier) for tier in TIERS}
        cls.bodies = functions()

    def runs(self, tier):
        return {check["name"] for check in self.plans[tier] if check["state"] == "run"}

    def covered_text(self, tier):
        return "\n".join(expanded(check["command"], self.bodies) for check in self.plans[tier] if check["state"] == "run")

    def test_every_tier_plans_the_same_unique_checks(self):
        names = [check["name"] for check in self.plans["fast"]]
        self.assertEqual(len(names), len(set(names)))
        for tier in TIERS:
            self.assertEqual(names, [check["name"] for check in self.plans[tier]])

    def test_each_tier_contains_the_one_before(self):
        for smaller, larger in zip(TIERS[1:], TIERS[2:]):
            self.assertLess(self.runs(smaller), self.runs(larger), f"{smaller} is not a proper subset of {larger}")
        fast = {check["name"]: check for check in self.plans["fast"] if check["state"] == "run"}
        full = self.runs("full")
        for name, check in fast.items():
            if check["level"] == "fast-only":
                self.assertIn(check["covered"], full, f"fast-only {name} names no full check that repeats it")
            else:
                self.assertIn(name, full)
        self.assertLess(set(fast), self.runs("full") | {n for n, c in fast.items() if c["level"] == "fast-only"})

    def test_levels_decide_the_tiers(self):
        rank = {tier: index for index, tier in enumerate(TIERS)}
        for tier in TIERS:
            for check in self.plans[tier]:
                if check["level"] == "fast-only":
                    expected = tier == "fast"
                else:
                    expected = rank[check["level"]] <= rank[tier]
                self.assertEqual(expected, check["state"] == "run", f"{check['name']} in {tier}")

    def test_fast_leaves_out_the_expensive_checks(self):
        fast = self.covered_text("fast")
        for expensive in ("scripts/test-swift.sh", "compare-schema-generation.py", "test-generated-schemas.py",
                          "--mutants", "build-api-docs.py", "npm run build", "docker"):
            self.assertNotIn(expensive, fast)

    def test_full_runs_every_command_of_the_standard_verification(self):
        text = (ROOT / "AGENTS.md").read_text(encoding="utf-8")
        section = text.split("Standard verification", 1)[1].split("\n## ", 1)[0]
        commands = [line.strip() for block in re.findall(r"```bash\n(.*?)```", section, re.DOTALL)
                    for line in block.splitlines() if line.strip() and not line.strip().startswith("#")]
        commands = [re.sub(r"^\w+=\S+\s+", "", command) for command in commands if "scripts/verify.sh" not in command]
        self.assertGreaterEqual(len(commands), 5)
        full = normalized(self.covered_text("full"))
        for command in commands:
            self.assertIn(normalized(command), full, f"full does not run: {command}")
        for tier in TIERS:
            self.assertIn(f"scripts/verify.sh {tier}", section)

    def test_standard_verification_states_when_and_how_long(self):
        text = (ROOT / "AGENTS.md").read_text(encoding="utf-8")
        section = text.split("Standard verification", 1)[1].split("\n## ", 1)[0]
        for tier in TIERS:
            comment = re.search(rf"^scripts/verify\.sh {tier} +# (.+)$", section, re.MULTILINE)
            self.assertIsNotNone(comment, f"no comment on the {tier} line")
            if tier != "ci":
                self.assertRegex(comment[1], r"\d+(–\d+)? (s|min)\b", f"no time for {tier}")
            self.assertIn(f"- Run `{tier}`", section, f"no rule for {tier}")
        self.assertIn("once per phase or change", section)
        self.assertIn("review", section)

    def test_every_workflow_script_runs_in_its_tier_or_is_ci_only(self):
        covered = {tier: self.covered_text(tier) for tier in TIERS}
        for workflow, job, script in workflow_scripts():
            if script in CI_ONLY:
                continue
            tier = JOB_TIERS.get((workflow, job)) or JOB_TIERS.get((workflow, None))
            self.assertIsNotNone(tier, f"{workflow} job {job} has no tier")
            self.assertTrue(re.search(r"(?<![\w-])" + re.escape(script), covered[tier]),
                             f"{script} ({workflow}, job {job}) is not run by the {tier} tier")
        agents = (ROOT / "AGENTS.md").read_text(encoding="utf-8")
        for script in CI_ONLY:
            self.assertIn(script.removeprefix("scripts/"), agents, f"AGENTS.md does not name CI-only {script}")

    def test_usage_errors(self):
        for arguments in ([], ["fast", "full"], ["--unknown", "fast"], ["slow"], ["--all", "full"],
                          ["--changed-since", "HEAD", "pr"], ["--changed-since"], ["--all", "--changed-since", "HEAD", "fast"],
                          ["--list", "--changed-since", "no-such-revision", "fast"]):
            completed = subprocess.run(["bash", str(VERIFY), *arguments], cwd=ROOT, capture_output=True, text=True)
            self.assertEqual(2, completed.returncode, arguments)


if __name__ == "__main__":
    unittest.main()
