using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UniversalClipboard.SystemServices;

internal sealed record ForegroundWindowTarget(IntPtr Handle, Point? PreferredPickerLocation)
{
    public static ForegroundWindowTarget None { get; } = new(IntPtr.Zero, null);

    public bool IsValid => Handle != IntPtr.Zero;
}

internal interface IForegroundPasteTarget
{
    ForegroundWindowTarget CaptureCurrent();

    Task<bool> PasteAsync(
        ForegroundWindowTarget target,
        CancellationToken cancellationToken = default);
}

internal sealed class WindowsForegroundPasteTarget : IForegroundPasteTarget
{
    private static readonly TimeSpan ActivationDelay = TimeSpan.FromMilliseconds(150);

    public ForegroundWindowTarget CaptureCurrent()
    {
        var foregroundWindow = GetForegroundWindow();
        return new ForegroundWindowTarget(
            foregroundWindow,
            TryGetCaretScreenPoint(foregroundWindow, out var caretPoint)
                ? caretPoint
                : null);
    }

    public async Task<bool> PasteAsync(
        ForegroundWindowTarget target,
        CancellationToken cancellationToken = default)
    {
        if (!target.IsValid || !IsWindow(target.Handle))
        {
            return false;
        }

        try
        {
            if (!SetForegroundWindow(target.Handle))
            {
                return false;
            }

            await Task.Delay(ActivationDelay, cancellationToken).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            if (GetForegroundWindow() != target.Handle)
            {
                return false;
            }

            SendKeys.SendWait("^v");
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GuiThreadInfo guiThreadInfo);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref NativePoint point);

    private static bool TryGetCaretScreenPoint(IntPtr foregroundWindow, out Point point)
    {
        point = Point.Empty;
        if (foregroundWindow == IntPtr.Zero)
        {
            return false;
        }

        var threadId = GetWindowThreadProcessId(foregroundWindow, IntPtr.Zero);
        var guiThreadInfo = GuiThreadInfo.Create();
        if (threadId == 0
            || !GetGUIThreadInfo(threadId, ref guiThreadInfo)
            || guiThreadInfo.HwndCaret == IntPtr.Zero)
        {
            return false;
        }

        var nativePoint = new NativePoint
        {
            X = guiThreadInfo.RcCaret.Left,
            Y = guiThreadInfo.RcCaret.Bottom
        };
        if (!ClientToScreen(guiThreadInfo.HwndCaret, ref nativePoint))
        {
            return false;
        }

        point = new Point(nativePoint.X, nativePoint.Y);
        var screenPoint = point;
        return Screen.AllScreens.Any(screen => screen.Bounds.Contains(screenPoint));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int CbSize;
        public int Flags;
        public IntPtr HwndActive;
        public IntPtr HwndFocus;
        public IntPtr HwndCapture;
        public IntPtr HwndMenuOwner;
        public IntPtr HwndMoveSize;
        public IntPtr HwndCaret;
        public NativeRect RcCaret;

        public static GuiThreadInfo Create() => new()
        {
            CbSize = Marshal.SizeOf<GuiThreadInfo>()
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }
}
