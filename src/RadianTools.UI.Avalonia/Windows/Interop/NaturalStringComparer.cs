namespace RadianTools.UI.Windows.Interop;

using System.Collections.Generic;

public class NaturalStringComparer : IComparer<string>
{
    public static NaturalStringComparer Shared { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (string.IsNullOrEmpty(x))
            x = null;

        if (string.IsNullOrEmpty(y))
            y = null;

        if (x == null)
        {
            if (y == null)
                return 0;
            else
                return -1;
        }

        if (y == null)
        {
            return 1;
        }

        unsafe
        {
            fixed (char* px = x)
            fixed (char* py = y)
            {
                return Shlwapi.StrCmpLogicalW(px, py);
            }
        }
    }
}