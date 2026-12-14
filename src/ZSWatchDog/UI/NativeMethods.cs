using System.Runtime.InteropServices;

namespace ZSWatchDog.UI;

internal static class NativeMethods
{
    /// <summary>Releases an HICON created by <see cref="System.Drawing.Bitmap.GetHicon"/>.</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyIcon(IntPtr hIcon);
}
