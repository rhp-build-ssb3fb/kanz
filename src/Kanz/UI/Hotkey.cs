using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Kanz.UI;

/// <summary>Global Ctrl+Alt+D listener. Windows only; a no-op elsewhere.</summary>
public sealed class Hotkey : IDisposable
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    private const int VkControl = 0x11, VkMenu = 0x12, VkD = 0x44;

    private readonly Action _onPress;
    private Thread? _thread;
    private volatile bool _stop;

    public Hotkey(Action onPress) => _onPress = onPress;

    public void Start()
    {
        if (!OperatingSystem.IsWindows()) return;
        _thread = new Thread(() =>
        {
            var wasDown = false;
            while (!_stop)
            {
                bool down = Down(VkControl) && Down(VkMenu) && Down(VkD);
                if (down && !wasDown) { try { _onPress(); } catch { } }
                wasDown = down;
                Thread.Sleep(120);
            }
        }) { IsBackground = true, Name = "kanz-hotkey" };
        _thread.Start();
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose() => _stop = true;
}
