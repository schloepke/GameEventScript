// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0
#ifndef GES_TERMINAL_SUPPORT_H
#define GES_TERMINAL_SUPPORT_H
#include <stdint.h>
void ges_terminal_initialize(void);
int ges_terminal_isatty(int fd);
int ges_terminal_begin(void);
void ges_terminal_end(void);
/* A byte, -1 at EOF, -2 on timeout, or -3 on an I/O error. */
int ges_terminal_read(int timeout_ms);
int ges_terminal_columns(void);
/* Synchronously run an editor in the inherited foreground process group.
 * Returns a POSIX error number, or zero with an exit/signal status. */
int ges_terminal_run_editor(char *const argv[], int *exit_code);
/* `ges build` run steps: spawn path in its own process group with stdin from /dev/null and stdout/stderr into
 * pipes, returning a POSIX error number or zero with the pid and the read ends. */
int ges_build_spawn(const char *path, char *const argv[], char *const envp[], const char *directory, int *pid, int *output, int *error_output);
/* Waits until one of the read ends (a negative one is skipped) can be read or is closed. */
int ges_build_poll(int output, int error_output, int *ready_output, int *ready_error);
/* Reads up to size bytes: their count, 0 at the end, -1 on an error. */
long ges_build_read(int fd, void *buffer, unsigned long size);
/* The exit code, or 128 plus the signal that ended the program. */
int ges_build_wait(int pid, int *exit_code);
/* Kills the process group of a spawned program. */
void ges_build_kill(int pid);
/* Ignores SIGINT, which `ges build` then receives through a dispatch source. */
void ges_build_ignore_interrupt(void);
/* Waits for a spawned program of `ges launch`: its exit code, or the signal that ended it (else 0). */
int ges_launch_wait(int pid, int *exit_code, int *signal_number);
/* Sends a signal to the process group of a spawned program; 0, or the error (ESRCH once the group is empty). */
int ges_launch_signal(int pid, int signal_number);
/* Whether a process of a spawned program's group still runs. On Linux ended processes that nobody has reaped do not count:
 * in a container whose first process reaps none they would keep the group forever. */
int ges_launch_group_runs(int pid);
/* Ignores SIGINT and SIGTERM, which `ges launch` then receives through dispatch sources, and restores their defaults. */
void ges_launch_handle_signals(void);
void ges_launch_restore_signals(void);
/* `ges build` state records: opens (creating it) and locks a file with flock(LOCK_EX), waiting up to 30 seconds for another
 * holder; the descriptor, or -1 on an error or timeout. */
int ges_build_lock(const char *path);
/* Releases a lock of ges_build_lock by closing its descriptor. */
void ges_build_unlock(int fd);
#endif
