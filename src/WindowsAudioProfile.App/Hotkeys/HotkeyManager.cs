using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace WindowsAudioProfile.App.Hotkeys;

/// <summary>
/// Registers system-wide hotkeys of the form Win+Alt+Numpad{digit} and raises
/// <see cref="HotkeyPressed"/> with the digit when one fires. Uses an invisible
/// message-only window to receive the WM_HOTKEY messages from Windows.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    // --- Win32 ---
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int WM_HOTKEY = 0x0312;
    private const int VK_NUMPAD0 = 0x60; // VK_NUMPAD0..VK_NUMPAD9 are contiguous (0x60-0x69)

    /// <summary>The modifier combo for every profile hotkey: Win + Alt (no auto-repeat).</summary>
    private const uint Modifiers = MOD_WIN | MOD_ALT | MOD_NOREPEAT;

    private readonly HwndSource _source;
    private readonly HashSet<int> _registered = new();

    /// <summary>Raised on the UI thread with the numpad digit (0-9) of the hotkey that fired.</summary>
    public event Action<int>? HotkeyPressed;

    public HotkeyManager()
    {
        // HWND_MESSAGE (-3) makes a "message-only" window: invisible, no taskbar entry,
        // exists purely to receive window messages such as WM_HOTKEY.
        _source = new HwndSource(new HwndSourceParameters("WindowsAudioProfile.Hotkeys")
        {
            ParentWindow = new IntPtr(-3),
            WindowStyle = 0,
        });
        _source.AddHook(WndProc);
    }

    /// <summary>
    /// Registers Win+Alt+Numpad{digit}. The hotkey id is the digit itself (0-9), which is
    /// also what we report when it fires. Returns false if Windows refused (e.g. taken).
    /// </summary>
    public bool Register(int digit)
    {
        if (digit is < 0 or > 9)
            throw new ArgumentOutOfRangeException(nameof(digit), "Digit must be 0-9.");

        if (_registered.Contains(digit))
            return true;

        uint vk = (uint)(VK_NUMPAD0 + digit);
        if (RegisterHotKey(_source.Handle, digit, Modifiers, vk))
        {
            _registered.Add(digit);
            return true;
        }
        return false;
    }

    /// <summary>Unregisters every hotkey currently held (used before re-applying config).</summary>
    public void UnregisterAll()
    {
        foreach (int digit in _registered)
            UnregisterHotKey(_source.Handle, digit);
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int digit = wParam.ToInt32(); // we used the digit as the hotkey id
            HotkeyPressed?.Invoke(digit);
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
