using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UniversalClipboard.SystemServices;

internal sealed record ForegroundWindowTarget(
    IntPtr Handle,
    IntPtr FocusHandle,
    Point? PreferredPickerLocation)
{
    public static ForegroundWindowTarget None { get; } =
        new(IntPtr.Zero, IntPtr.Zero, null);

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
    private const int InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const int ShowWindowRestore = 9;
    private const uint GetAncestorRoot = 2;
    private const int MaxActivationAttempts = 5;
    private const int VirtualKeyControl = 0x11;
    private const int VirtualKeyLeftControl = 0xA2;
    private const int VirtualKeyRightControl = 0xA3;
    private const int VirtualKeyShift = 0x10;
    private const int VirtualKeyLeftShift = 0xA0;
    private const int VirtualKeyRightShift = 0xA1;
    private const int VirtualKeyMenu = 0x12;
    private const int VirtualKeyLeftMenu = 0xA4;
    private const int VirtualKeyRightMenu = 0xA5;
    private const int VirtualKeyLeftWindows = 0x5B;
    private const int VirtualKeyRightWindows = 0x5C;
    private const int VirtualKeyV = 0x56;
    private static readonly TimeSpan ActivationRetryDelay = TimeSpan.FromMilliseconds(60);
    private static readonly int[] ModifierVirtualKeys =
    [
        VirtualKeyLeftMenu,
        VirtualKeyRightMenu,
        VirtualKeyMenu,
        VirtualKeyLeftShift,
        VirtualKeyRightShift,
        VirtualKeyShift,
        VirtualKeyLeftControl,
        VirtualKeyRightControl,
        VirtualKeyControl,
        VirtualKeyLeftWindows,
        VirtualKeyRightWindows
    ];

    private readonly IWindowsForegroundPasteNativeServices _nativeServices;
    private readonly TimeSpan _activationRetryDelay;
    private readonly int _maxActivationAttempts;

    public WindowsForegroundPasteTarget()
        : this(
            new WindowsForegroundPasteNativeServices(),
            ActivationRetryDelay,
            MaxActivationAttempts)
    {
    }

    internal WindowsForegroundPasteTarget(
        IWindowsForegroundPasteNativeServices nativeServices,
        TimeSpan activationRetryDelay,
        int maxActivationAttempts)
    {
        if (activationRetryDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(activationRetryDelay),
                "Activation retry delay cannot be negative.");
        }

        if (maxActivationAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxActivationAttempts),
                "Activation attempts must be positive.");
        }

        _nativeServices = nativeServices ?? throw new ArgumentNullException(nameof(nativeServices));
        _activationRetryDelay = activationRetryDelay;
        _maxActivationAttempts = maxActivationAttempts;
    }

    public ForegroundWindowTarget CaptureCurrent()
    {
        var foregroundWindow = _nativeServices.GetForegroundWindow();
        var focusWindow = TryGetFocusedWindow(foregroundWindow);
        return new ForegroundWindowTarget(
            foregroundWindow,
            focusWindow,
            TryGetCaretScreenPoint(foregroundWindow, out var caretPoint)
                ? caretPoint
                : null);
    }

    public async Task<bool> PasteAsync(
        ForegroundWindowTarget target,
        CancellationToken cancellationToken = default)
    {
        if (!target.IsValid || !_nativeServices.IsWindow(target.Handle))
        {
            return false;
        }

        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        if (!await TryActivateTargetAsync(target, cancellationToken).ConfigureAwait(true))
        {
            return false;
        }

        TryRestoreFocus(target);
        return SendCleanPasteInput();
    }

    private async Task<bool> TryActivateTargetAsync(
        ForegroundWindowTarget target,
        CancellationToken cancellationToken)
    {
        if (_nativeServices.IsIconic(target.Handle))
        {
            _ = _nativeServices.ShowWindowAsync(target.Handle, ShowWindowRestore);
        }

        for (var attempt = 0; attempt < _maxActivationAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ = _nativeServices.SetForegroundWindow(target.Handle);
            if (IsForegroundRoot(target.Handle))
            {
                return true;
            }

            await Task.Delay(_activationRetryDelay, cancellationToken).ConfigureAwait(true);
            if (IsForegroundRoot(target.Handle))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsForegroundRoot(IntPtr targetHandle)
    {
        var foregroundWindow = _nativeServices.GetForegroundWindow();
        if (foregroundWindow == IntPtr.Zero)
        {
            return false;
        }

        return GetRootWindow(foregroundWindow) == GetRootWindow(targetHandle);
    }

    private IntPtr GetRootWindow(IntPtr window)
    {
        var root = _nativeServices.GetAncestor(window, GetAncestorRoot);
        return root == IntPtr.Zero ? window : root;
    }

    private void TryRestoreFocus(ForegroundWindowTarget target)
    {
        if (target.FocusHandle == IntPtr.Zero
            || !_nativeServices.IsWindow(target.FocusHandle))
        {
            return;
        }

        var currentThreadId = _nativeServices.GetCurrentThreadId();
        var targetThreadId = _nativeServices.GetWindowThreadProcessId(
            target.FocusHandle,
            out _);
        if (currentThreadId == 0 || targetThreadId == 0)
        {
            return;
        }

        var attached = currentThreadId != targetThreadId
            && _nativeServices.AttachThreadInput(currentThreadId, targetThreadId, attach: true);
        try
        {
            _ = _nativeServices.SetFocus(target.FocusHandle);
        }
        finally
        {
            if (attached)
            {
                _ = _nativeServices.AttachThreadInput(currentThreadId, targetThreadId, attach: false);
            }
        }
    }

    private bool SendCleanPasteInput()
    {
        var inputs = BuildCleanPasteInputs();
        return _nativeServices.SendInput(inputs) == inputs.Length;
    }

    private NativeInput[] BuildCleanPasteInputs()
    {
        var inputs = new List<NativeInput>(ModifierVirtualKeys.Length + 4);
        foreach (var virtualKey in ModifierVirtualKeys)
        {
            if (IsKeyDown(virtualKey))
            {
                inputs.Add(CreateKeyboardInput(virtualKey, keyUp: true));
            }
        }

        inputs.Add(CreateKeyboardInput(VirtualKeyControl, keyUp: false));
        inputs.Add(CreateKeyboardInput(VirtualKeyV, keyUp: false));
        inputs.Add(CreateKeyboardInput(VirtualKeyV, keyUp: true));
        inputs.Add(CreateKeyboardInput(VirtualKeyControl, keyUp: true));
        return inputs.ToArray();
    }

    private bool IsKeyDown(int virtualKey)
        => (_nativeServices.GetAsyncKeyState(virtualKey) & unchecked((short)0x8000)) != 0;

    private static NativeInput CreateKeyboardInput(int virtualKey, bool keyUp)
        => new()
        {
            Type = InputKeyboard,
            Union = new NativeInputUnion
            {
                KeyboardInput = new NativeKeyboardInput
                {
                    VirtualKey = (ushort)virtualKey,
                    Flags = keyUp ? KeyEventFKeyUp : 0
                }
            }
        };

    private IntPtr TryGetFocusedWindow(IntPtr foregroundWindow)
    {
        if (TryGetGuiThreadInfo(foregroundWindow, out var guiThreadInfo)
            && guiThreadInfo.HwndFocus != IntPtr.Zero)
        {
            return guiThreadInfo.HwndFocus;
        }

        return IntPtr.Zero;
    }

    private bool TryGetCaretScreenPoint(IntPtr foregroundWindow, out Point point)
    {
        point = Point.Empty;
        if (!TryGetGuiThreadInfo(foregroundWindow, out var guiThreadInfo)
            || guiThreadInfo.HwndCaret == IntPtr.Zero)
        {
            return false;
        }

        var nativePoint = new NativePoint
        {
            X = guiThreadInfo.CaretRect.Left,
            Y = guiThreadInfo.CaretRect.Bottom
        };
        if (!_nativeServices.ClientToScreen(guiThreadInfo.HwndCaret, ref nativePoint))
        {
            return false;
        }

        point = new Point(nativePoint.X, nativePoint.Y);
        var screenPoint = point;
        return Screen.AllScreens.Any(screen => screen.Bounds.Contains(screenPoint));
    }

    private bool TryGetGuiThreadInfo(
        IntPtr foregroundWindow,
        out NativeGuiThreadInfo guiThreadInfo)
    {
        guiThreadInfo = NativeGuiThreadInfo.Create();
        if (foregroundWindow == IntPtr.Zero)
        {
            return false;
        }

        var threadId = _nativeServices.GetWindowThreadProcessId(foregroundWindow, out _);
        return threadId != 0
            && _nativeServices.GetGUIThreadInfo(threadId, ref guiThreadInfo);
    }
}

internal interface IWindowsForegroundPasteNativeServices
{
    IntPtr GetForegroundWindow();

    bool SetForegroundWindow(IntPtr windowHandle);

    bool IsWindow(IntPtr windowHandle);

    bool IsIconic(IntPtr windowHandle);

    bool ShowWindowAsync(IntPtr windowHandle, int command);

    IntPtr GetAncestor(IntPtr windowHandle, uint flags);

    uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);

    uint GetCurrentThreadId();

    bool AttachThreadInput(uint sourceThreadId, uint targetThreadId, bool attach);

    IntPtr SetFocus(IntPtr windowHandle);

    bool GetGUIThreadInfo(uint threadId, ref NativeGuiThreadInfo guiThreadInfo);

    bool ClientToScreen(IntPtr windowHandle, ref NativePoint point);

    short GetAsyncKeyState(int virtualKey);

    uint SendInput(NativeInput[] inputs);
}

internal sealed class WindowsForegroundPasteNativeServices : IWindowsForegroundPasteNativeServices
{
    public IntPtr GetForegroundWindow() => NativeGetForegroundWindow();

    public bool SetForegroundWindow(IntPtr windowHandle) => NativeSetForegroundWindow(windowHandle);

    public bool IsWindow(IntPtr windowHandle) => NativeIsWindow(windowHandle);

    public bool IsIconic(IntPtr windowHandle) => NativeIsIconic(windowHandle);

    public bool ShowWindowAsync(IntPtr windowHandle, int command) =>
        NativeShowWindowAsync(windowHandle, command);

    public IntPtr GetAncestor(IntPtr windowHandle, uint flags) =>
        NativeGetAncestor(windowHandle, flags);

    public uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId) =>
        NativeGetWindowThreadProcessId(windowHandle, out processId);

    public uint GetCurrentThreadId() => NativeGetCurrentThreadId();

    public bool AttachThreadInput(uint sourceThreadId, uint targetThreadId, bool attach) =>
        NativeAttachThreadInput(sourceThreadId, targetThreadId, attach);

    public IntPtr SetFocus(IntPtr windowHandle) => NativeSetFocus(windowHandle);

    public bool GetGUIThreadInfo(uint threadId, ref NativeGuiThreadInfo guiThreadInfo) =>
        NativeGetGUIThreadInfo(threadId, ref guiThreadInfo);

    public bool ClientToScreen(IntPtr windowHandle, ref NativePoint point) =>
        NativeClientToScreen(windowHandle, ref point);

    public short GetAsyncKeyState(int virtualKey) => NativeGetAsyncKeyState(virtualKey);

    public uint SendInput(NativeInput[] inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        return NativeSendInput(
            (uint)inputs.Length,
            inputs,
            Marshal.SizeOf<NativeInput>());
    }

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern IntPtr NativeGetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
    private static extern bool NativeSetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "IsWindow")]
    private static extern bool NativeIsWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "IsIconic")]
    private static extern bool NativeIsIconic(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "ShowWindowAsync")]
    private static extern bool NativeShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", EntryPoint = "GetAncestor")]
    private static extern IntPtr NativeGetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
    private static extern uint NativeGetWindowThreadProcessId(
        IntPtr hWnd,
        out uint lpdwProcessId);

    [DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
    private static extern uint NativeGetCurrentThreadId();

    [DllImport("user32.dll", EntryPoint = "AttachThreadInput")]
    private static extern bool NativeAttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll", EntryPoint = "SetFocus")]
    private static extern IntPtr NativeSetFocus(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetGUIThreadInfo", SetLastError = true)]
    private static extern bool NativeGetGUIThreadInfo(
        uint idThread,
        ref NativeGuiThreadInfo guiThreadInfo);

    [DllImport("user32.dll", EntryPoint = "ClientToScreen")]
    private static extern bool NativeClientToScreen(IntPtr hWnd, ref NativePoint point);

    [DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
    private static extern short NativeGetAsyncKeyState(int vKey);

    [DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
    private static extern uint NativeSendInput(
        uint cInputs,
        [In] NativeInput[] pInputs,
        int cbSize);
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeGuiThreadInfo
{
    public int Size;
    public int Flags;
    public IntPtr HwndActive;
    public IntPtr HwndFocus;
    public IntPtr HwndCapture;
    public IntPtr HwndMenuOwner;
    public IntPtr HwndMoveSize;
    public IntPtr HwndCaret;
    public NativeRect CaretRect;

    public static NativeGuiThreadInfo Create() => new()
    {
        Size = Marshal.SizeOf<NativeGuiThreadInfo>()
    };
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativePoint
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeInput
{
    public int Type;
    public NativeInputUnion Union;
}

[StructLayout(LayoutKind.Explicit)]
internal struct NativeInputUnion
{
    [FieldOffset(0)]
    public NativeMouseInput MouseInput;

    [FieldOffset(0)]
    public NativeKeyboardInput KeyboardInput;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeMouseInput
{
    public int X;
    public int Y;
    public uint MouseData;
    public uint Flags;
    public uint Time;
    public UIntPtr ExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeKeyboardInput
{
    public ushort VirtualKey;
    public ushort ScanCode;
    public uint Flags;
    public uint Time;
    public UIntPtr ExtraInfo;
}
