using System.Runtime.InteropServices;

namespace ChiptunePlayer.Companion;

// WPF Clipboard.SetDataObject(..., true) can synchronously wait while OLE
// flushes a persistent data object. This direct CF_UNICODETEXT path never asks
// OLE to persist delayed data: if another process owns the clipboard,
// OpenClipboard simply fails and the caller can retry without blocking the UI.
internal static class NativeClipboard
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveableAndZeroInit = 0x0042;

    public static bool TrySetText(nint ownerWindow, string text)
    {
        if (!OpenClipboard(ownerWindow))
            return false;

        nint memory = nint.Zero;
        try
        {
            if (!EmptyClipboard())
                return false;

            int byteCount = checked((text.Length + 1) * sizeof(char));
            memory = GlobalAlloc(
                GmemMoveableAndZeroInit,
                checked((nuint)byteCount));
            if (memory == nint.Zero)
                return false;

            nint target = GlobalLock(memory);
            if (target == nint.Zero)
                return false;
            try
            {
                char[] characters = text.ToCharArray();
                Marshal.Copy(characters, 0, target, characters.Length);
                Marshal.WriteInt16(
                    target,
                    characters.Length * sizeof(char),
                    0);
            }
            finally
            {
                GlobalUnlock(memory);
            }

            if (SetClipboardData(CfUnicodeText, memory) == nint.Zero)
                return false;

            // SetClipboardData owns the allocation after success.
            memory = nint.Zero;
            return true;
        }
        finally
        {
            if (memory != nint.Zero)
                GlobalFree(memory);
            CloseClipboard();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(nint newOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetClipboardData(uint format, nint memory);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalAlloc(uint flags, nuint bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalLock(nint memory);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(nint memory);

    [DllImport("kernel32.dll")]
    private static extern nint GlobalFree(nint memory);
}
