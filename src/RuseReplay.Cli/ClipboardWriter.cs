using System.Runtime.InteropServices;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Cli;

/// <summary>Puts Unicode text on the Windows clipboard without WinForms or WPF.</summary>
internal static partial class ClipboardWriter
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    public static bool TrySetText(string text, out string? error)
    {
        error = null;
        if (!OperatingSystem.IsWindows())
        {
            error = T("nur unter Windows", "Windows only");
            return false;
        }

        // Another program may hold the clipboard for a moment.
        bool opened = false;
        for (int attempt = 0; attempt < 10 && !(opened = OpenClipboard(IntPtr.Zero)); attempt++) Thread.Sleep(30);
        if (!opened)
        {
            error = T("von einem anderen Programm belegt", "in use by another program");
            return false;
        }

        try
        {
            if (!EmptyClipboard())
            {
                error = $"{T("leeren fehlgeschlagen", "emptying failed")} ({Marshal.GetLastPInvokeError()})";
                return false;
            }
            int bytes = (text.Length + 1) * 2;
            IntPtr handle = GlobalAlloc(GmemMoveable, (UIntPtr)bytes);
            if (handle == IntPtr.Zero)
            {
                error = T("kein Speicher", "out of memory");
                return false;
            }
            IntPtr target = GlobalLock(handle);
            if (target == IntPtr.Zero)
            {
                GlobalFree(handle);
                error = T("Speicher gesperrt", "memory locked");
                return false;
            }
            try
            {
                Marshal.Copy(text.ToCharArray(), 0, target, text.Length);
                Marshal.WriteInt16(target, text.Length * 2, 0);
            }
            finally
            {
                GlobalUnlock(handle);
            }
            if (SetClipboardData(CfUnicodeText, handle) == IntPtr.Zero)
            {
                GlobalFree(handle);
                error = $"{T("schreiben fehlgeschlagen", "writing failed")} ({Marshal.GetLastPInvokeError()})";
                return false;
            }
            return true; // the clipboard owns the memory now
        }
        finally
        {
            CloseClipboard();
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(IntPtr owner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr SetClipboardData(uint format, IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalLock(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalFree(IntPtr handle);
}
