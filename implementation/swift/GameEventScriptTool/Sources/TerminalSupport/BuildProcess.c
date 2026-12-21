// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0
// The programs of `ges build` run steps (specs/Build.md#run-steps) and of `ges launch` (specs/Build.md#launches): spawned
// without a shell in a process group of their own, with standard input from /dev/null and standard output and error into
// pipes that the CLI reads line by line. This file
// keeps its own feature macros: posix_spawn_file_actions_addchdir_np is a BSD/GNU extension that _XOPEN_SOURCE hides.
#if defined(__linux__)
#define _GNU_SOURCE
#endif
#include "TerminalSupport.h"
#include <ctype.h>
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <poll.h>
#include <signal.h>
#include <spawn.h>
#include <stdio.h>
#include <string.h>
#include <time.h>
#include <sys/file.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <unistd.h>

static int close_on_exec(int fd) {
    int flags = fcntl(fd, F_GETFD);
    return flags < 0 || fcntl(fd, F_SETFD, flags | FD_CLOEXEC) < 0 ? errno : 0;
}

static void close_pair(int pair[2]) {
    if (pair[0] >= 0) close(pair[0]);
    if (pair[1] >= 0) close(pair[1]);
}

int ges_build_spawn(const char *path, char *const argv[], char *const envp[], const char *directory, int *pid, int *output, int *error_output) {
    int out[2] = { -1, -1 }, err[2] = { -1, -1 };
    if (pipe(out) < 0) return errno;
    if (pipe(err) < 0) {
        int failure = errno;
        close_pair(out);
        return failure;
    }
    int failure = 0;
    for (int i = 0; i < 2 && !failure; i++) {
        failure = close_on_exec(out[i]);
        if (!failure) failure = close_on_exec(err[i]);
    }
    posix_spawn_file_actions_t actions;
    posix_spawnattr_t attributes;
    int have_actions = 0, have_attributes = 0;
    if (!failure) failure = posix_spawn_file_actions_init(&actions);
    if (!failure) have_actions = 1;
    if (!failure) failure = posix_spawn_file_actions_addopen(&actions, STDIN_FILENO, "/dev/null", O_RDONLY, 0);
    if (!failure) failure = posix_spawn_file_actions_adddup2(&actions, out[1], STDOUT_FILENO);
    if (!failure) failure = posix_spawn_file_actions_adddup2(&actions, err[1], STDERR_FILENO);
    if (!failure && directory) failure = posix_spawn_file_actions_addchdir_np(&actions, directory);
    if (!failure) failure = posix_spawnattr_init(&attributes);
    if (!failure) have_attributes = 1;
    // Its own process group, so that an interrupt stops the program with all it started; the CLI ignores SIGINT and SIGPIPE,
    // the program starts with their defaults and no blocked signal.
    sigset_t defaults, empty;
    sigemptyset(&defaults);
    sigaddset(&defaults, SIGINT);
    sigaddset(&defaults, SIGQUIT);
    sigaddset(&defaults, SIGPIPE);
    sigaddset(&defaults, SIGTERM);
    sigemptyset(&empty);
    if (!failure) failure = posix_spawnattr_setpgroup(&attributes, 0);
    if (!failure) failure = posix_spawnattr_setsigdefault(&attributes, &defaults);
    if (!failure) failure = posix_spawnattr_setsigmask(&attributes, &empty);
    if (!failure) failure = posix_spawnattr_setflags(&attributes, POSIX_SPAWN_SETPGROUP | POSIX_SPAWN_SETSIGDEF | POSIX_SPAWN_SETSIGMASK);
    pid_t child = 0;
    if (!failure) failure = posix_spawn(&child, path, &actions, &attributes, argv, envp);
    if (have_actions) posix_spawn_file_actions_destroy(&actions);
    if (have_attributes) posix_spawnattr_destroy(&attributes);
    close(out[1]);
    close(err[1]);
    if (failure) {
        close(out[0]);
        close(err[0]);
        return failure;
    }
    *pid = child;
    *output = out[0];
    *error_output = err[0];
    return 0;
}

int ges_build_poll(int output, int error_output, int *ready_output, int *ready_error) {
    struct pollfd descriptors[2] = { { output, POLLIN, 0 }, { error_output, POLLIN, 0 } };
    int count = (output >= 0) + (error_output >= 0);
    // Only the open read ends are polled; poll writes revents into the descriptors it was given.
    struct pollfd *first = output >= 0 ? &descriptors[0] : &descriptors[1];
    int result;
    do { result = poll(first, (nfds_t)count, -1); } while (result < 0 && errno == EINTR);
    if (result < 0) return errno;
    *ready_output = output >= 0 && (descriptors[0].revents & (POLLIN | POLLHUP | POLLERR)) != 0;
    *ready_error = error_output >= 0 && (descriptors[1].revents & (POLLIN | POLLHUP | POLLERR)) != 0;
    return 0;
}

long ges_build_read(int fd, void *buffer, unsigned long size) {
    ssize_t count;
    do { count = read(fd, buffer, size); } while (count < 0 && errno == EINTR);
    return (long)count;
}

int ges_build_wait(int pid, int *exit_code) {
    int status;
    pid_t result;
    do { result = waitpid((pid_t)pid, &status, 0); } while (result < 0 && errno == EINTR);
    if (result < 0) return errno;
    *exit_code = WIFEXITED(status) ? WEXITSTATUS(status) : 128 + WTERMSIG(status);
    return 0;
}

void ges_build_kill(int pid) {
    if (pid > 0) killpg((pid_t)pid, SIGKILL);
}

int ges_launch_wait(int pid, int *exit_code, int *signal_number) {
    int status;
    pid_t result;
    do { result = waitpid((pid_t)pid, &status, 0); } while (result < 0 && errno == EINTR);
    if (result < 0) return errno;
    *exit_code = WIFEXITED(status) ? WEXITSTATUS(status) : 0;
    *signal_number = WIFSIGNALED(status) ? WTERMSIG(status) : 0;
    return 0;
}

int ges_launch_signal(int pid, int signal_number) {
    if (pid <= 0) return ESRCH;
    return killpg((pid_t)pid, signal_number) == 0 ? 0 : errno;
}

#if defined(__linux__)
/* Whether /proc lists a process of the group that has not ended; also when /proc cannot be read. A process whose first
 * thread has ended while others run shows state Z too, but counts more than one thread. */
static int group_lives(int group) {
    DIR *processes = opendir("/proc");
    if (processes == NULL) return 1;
    int seen = 0;
    int lives = 0;
    struct dirent *entry;
    while (!lives && (entry = readdir(processes)) != NULL) {
        if (!isdigit((unsigned char)entry->d_name[0])) continue;
        char path[64];
        char text[512];
        snprintf(path, sizeof path, "/proc/%.20s/stat", entry->d_name);
        int fd = open(path, O_RDONLY | O_CLOEXEC);
        if (fd < 0) continue;
        ssize_t count;
        do { count = read(fd, text, sizeof text - 1); } while (count < 0 && errno == EINTR);
        close(fd);
        if (count <= 0) continue;
        text[count] = 0;
        char *fields = strrchr(text, ')');
        char state;
        int member;
        long threads;
        if (fields == NULL
            || sscanf(fields + 1, " %c %*d %d %*d %*d %*d %*u %*u %*u %*u %*u %*u %*u %*d %*d %*d %*d %ld", &state, &member, &threads) != 3) continue;
        seen = 1;
        if (member == group && ((state != 'Z' && state != 'X') || threads > 1)) lives = 1;
    }
    closedir(processes);
    return lives || !seen;
}
#endif

int ges_launch_group_runs(int pid) {
    if (ges_launch_signal(pid, 0) != 0) return 0;
#if defined(__linux__)
    return group_lives(pid);
#else
    return 1;
#endif
}

void ges_launch_handle_signals(void) {
    signal(SIGINT, SIG_IGN);
    signal(SIGTERM, SIG_IGN);
}

void ges_launch_restore_signals(void) {
    signal(SIGINT, SIG_DFL);
    signal(SIGTERM, SIG_DFL);
}

void ges_build_ignore_interrupt(void) {
    signal(SIGINT, SIG_IGN);
}

int ges_build_lock(const char *path) {
    int fd;
    do {
        fd = open(path, O_RDWR | O_CREAT | O_CLOEXEC, 0644);
    } while (fd < 0 && errno == EINTR);
    if (fd < 0) return -1;
    /* Another build holds the lock only while it merges and replaces the state; after 30 seconds, as in the C# CLI, the
     * state counts as not written. */
    for (int waited = 0; flock(fd, LOCK_EX | LOCK_NB) != 0; waited += 2) {
        if ((errno != EWOULDBLOCK && errno != EINTR) || waited >= 30000) {
            close(fd);
            return -1;
        }
        struct timespec pause = {0, 2000000};
        nanosleep(&pause, NULL);
    }
    return fd;
}

void ges_build_unlock(int fd) {
    if (fd >= 0) close(fd);
}
