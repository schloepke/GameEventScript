#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Skip native Swift verification only for known documentation or browser-only inputs.

The paths that need no native Swift verification are the rules of scripts/verification_scope.py with `swift_ci=False`;
an unknown path, specs, the corpus, scripts and workflows run all gates.
"""

import json
import os
from pathlib import Path
import subprocess
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
# The decision comes from the shared path map of scripts/verification_scope.py, which scripts/verify.sh fast also uses.
import verification_scope  # noqa: E402
from verification_scope import CARD_WEB_FILES, DOC_FILES, GUIDE_EXAMPLES, requires_swift  # noqa: E402,F401

ROOT = Path(__file__).resolve().parent.parent


def changed_paths(event_name, event, repository=ROOT):
    if event_name == "pull_request":
        pr = event["pull_request"]
        # Compare the complete PR from its merge base, not just its last commit.
        base, head = pr["base"]["sha"], pr["head"]["sha"]
        base = subprocess.check_output(["git", "merge-base", base, head], cwd=repository, text=True).strip()
    elif event_name == "push" and event.get("before", "").strip("0"):
        base, head = event["before"], event["after"]
    else:
        # Manual runs and new branches always get complete verification.
        return None
    # Treat renames as a removal plus addition so moving code into a docs folder
    # cannot hide the removal. NUL delimiters preserve arbitrary Git filenames.
    output = subprocess.check_output(["git", "diff", "--no-renames", "--name-only", "-z", base, head], cwd=repository, stderr=subprocess.PIPE)
    return [path.decode("utf-8", errors="surrogateescape") for path in output.split(b"\0") if path]


def main():
    event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())
    paths = changed_paths(os.environ["GITHUB_EVENT_NAME"], event)
    full = paths is None or requires_swift(paths)
    with open(os.environ["GITHUB_OUTPUT"], "a") as output:
        output.write(f"swift={'true' if full else 'false'}\n")
    print("Full Swift verification required." if full else "Only known website/guide assets changed; native Swift verification is unchanged.")


if __name__ == "__main__":
    main()
