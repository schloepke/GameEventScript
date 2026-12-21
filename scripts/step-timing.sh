# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
#
# Per-step wall times for the verification scripts; sourced by POSIX sh and bash scripts.
#
#   ges_timing_start <repository root> <area> <name>  start the record, unless an enclosing script already owns one
#   ges_step <label> <command> [arguments...]          run one external command and record its wall time
#
# The outermost script owns the record (artifacts/<area>/latest-logs/<name>-timing.tsv) and prints the table, sorted
# by start with subtotals per group and the total, when it exits, also after a failure; nested scripts append to the
# same record. GES_TIMING_GROUP names the group of the following steps. Timing never changes what runs or the exit
# status: a failing step still fails the script, and a timing error only prints a warning.

ges_timing_start() {
    ges_timing_script="$1/scripts/step_timing.py"
    if [ -n "${GES_TIMING_RECORDS:-}" ] && [ -f "$GES_TIMING_RECORDS" ]; then
        return 0
    fi
    GES_TIMING_RECORDS=$(python3 "$ges_timing_script" begin "$1/artifacts/$2/latest-logs" "$3") || GES_TIMING_RECORDS=
    export GES_TIMING_RECORDS
    if [ -n "$GES_TIMING_RECORDS" ]; then
        trap ges_timing_finish EXIT
    fi
}

ges_timing_finish() {
    ges_timing_status=$?
    trap - EXIT
    python3 "$ges_timing_script" report "$GES_TIMING_RECORDS" "$ges_timing_status" ||
        echo "warning: step timing report failed" >&2
    exit "$ges_timing_status"
}

ges_step() {
    ges_step_label=$1
    shift
    if [ -z "${GES_TIMING_RECORDS:-}" ]; then
        "$@"
        return
    fi
    ges_step_start=$(python3 "$ges_timing_script" now) || ges_step_start=0
    ges_step_status=0
    "$@" || ges_step_status=$?
    python3 "$ges_timing_script" record "$GES_TIMING_RECORDS" "$ges_step_start" "$ges_step_status" \
        "${GES_TIMING_GROUP:-}" "$ges_step_label" || echo "warning: step timing record failed" >&2
    return "$ges_step_status"
}
