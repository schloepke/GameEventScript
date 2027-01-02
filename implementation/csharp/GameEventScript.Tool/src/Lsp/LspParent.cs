// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;

namespace GameEventScript.Tool;

// Ends the server when the editor that started it is gone without closing its input, as another program may hold the input open.
internal static class LspParent
{
    private const int Interval = 3000;
    private const int NoSuchProcess = 3;
    private const uint Synchronize = 0x0010_0000;
    private const uint InvalidParameter = 87;
    private const uint Signaled = 0;

    internal static void Watch(int id)
    {
        if (id <= 0) return;
        new Thread(() =>
        {
            while (IsRunning(id)) Thread.Sleep(Interval);
            Console.Error.WriteLine("The editor is gone; the language server ends.");
            Environment.Exit(1);
        })
        { IsBackground = true, Name = "ges lsp parent" }.Start();
    }

    // Whether the system still has the process; one that may not be asked counts as running.
    internal static bool IsRunning(int id)
    {
        if (!OperatingSystem.IsWindows()) return Posix.kill(id, 0) == 0 || Marshal.GetLastPInvokeError() != NoSuchProcess;
        var handle = Windows.OpenProcess(Synchronize, false, (uint)id);
        if (handle == IntPtr.Zero) return Marshal.GetLastPInvokeError() != InvalidParameter;
        var state = Windows.WaitForSingleObject(handle, 0);
        Windows.CloseHandle(handle);
        return state != Signaled;
    }

    private static class Posix
    {
        [DllImport("libc", SetLastError = true)]
        internal static extern int kill(int id, int signal);
    }

    private static class Windows
    {
        [DllImport("kernel32", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);

        [DllImport("kernel32")]
        internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);
    }
}
