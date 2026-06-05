using System.Reflection;
using System.Runtime.InteropServices;
using UniversalClipboard.SystemServices;
using Xunit;

namespace UniversalClipboard.Tests.SystemServices;

public sealed class WindowsForegroundPasteTargetTests
{
    private static readonly IntPtr TargetHandle = new(100);
    private static readonly IntPtr FocusHandle = new(101);

    [Fact]
    public void NativeServicesDeclareExplicitWin32EntryPoints()
    {
        var nativeEntryPoints = typeof(WindowsForegroundPasteNativeServices)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Where(method => method.Name.StartsWith("Native", StringComparison.Ordinal))
            .Select(method => (
                Method: method.Name,
                EntryPoint: method.GetCustomAttribute<DllImportAttribute>()?.EntryPoint))
            .OrderBy(entry => entry.Method)
            .ToArray();

        Assert.Equal(
            [
                ("NativeAttachThreadInput", "AttachThreadInput"),
                ("NativeClientToScreen", "ClientToScreen"),
                ("NativeGetAncestor", "GetAncestor"),
                ("NativeGetAsyncKeyState", "GetAsyncKeyState"),
                ("NativeGetCurrentThreadId", "GetCurrentThreadId"),
                ("NativeGetForegroundWindow", "GetForegroundWindow"),
                ("NativeGetGUIThreadInfo", "GetGUIThreadInfo"),
                ("NativeGetWindowThreadProcessId", "GetWindowThreadProcessId"),
                ("NativeIsIconic", "IsIconic"),
                ("NativeIsWindow", "IsWindow"),
                ("NativeSendInput", "SendInput"),
                ("NativeSetFocus", "SetFocus"),
                ("NativeSetForegroundWindow", "SetForegroundWindow"),
                ("NativeShowWindowAsync", "ShowWindowAsync")
            ],
            nativeEntryPoints);
    }

    [Fact]
    public void CaptureCurrentStoresFocusedChildWindow()
    {
        var nativeServices = new FakeNativeServices
        {
            ForegroundWindow = TargetHandle,
            GuiThreadInfo = NativeGuiThreadInfo.Create() with
            {
                HwndFocus = FocusHandle
            }
        };
        var pasteTarget = CreatePasteTarget(nativeServices);

        var target = pasteTarget.CaptureCurrent();

        Assert.Equal(TargetHandle, target.Handle);
        Assert.Equal(FocusHandle, target.FocusHandle);
    }

    [Fact]
    public async Task PasteAsyncSendsCleanCtrlVWithSendInput()
    {
        var nativeServices = new FakeNativeServices
        {
            ForegroundWindow = TargetHandle
        };
        var pasteTarget = CreatePasteTarget(nativeServices);

        var pasted = await pasteTarget.PasteAsync(new ForegroundWindowTarget(
            TargetHandle,
            FocusHandle: IntPtr.Zero,
            PreferredPickerLocation: null));

        Assert.True(pasted);
        Assert.Equal(
            [
                (0x11, keyUp: false),
                (0x56, keyUp: false),
                (0x56, keyUp: true),
                (0x11, keyUp: true)
            ],
            nativeServices.SentKeyboardInputs);
    }

    [Fact]
    public async Task PasteAsyncReleasesPressedModifiersBeforeCtrlV()
    {
        var nativeServices = new FakeNativeServices
        {
            ForegroundWindow = TargetHandle,
            PressedVirtualKeys = { 0xA4, 0x5B }
        };
        var pasteTarget = CreatePasteTarget(nativeServices);

        var pasted = await pasteTarget.PasteAsync(new ForegroundWindowTarget(
            TargetHandle,
            FocusHandle: IntPtr.Zero,
            PreferredPickerLocation: null));

        Assert.True(pasted);
        Assert.Equal(
            [
                (0xA4, keyUp: true),
                (0x5B, keyUp: true),
                (0x11, keyUp: false),
                (0x56, keyUp: false),
                (0x56, keyUp: true),
                (0x11, keyUp: true)
            ],
            nativeServices.SentKeyboardInputs);
    }

    [Fact]
    public async Task PasteAsyncRestoresCapturedFocusHandleWithAttachThreadInput()
    {
        var nativeServices = new FakeNativeServices
        {
            ForegroundWindow = TargetHandle,
            CurrentThreadId = 11,
            WindowThreadIds =
            {
                [FocusHandle] = 22
            }
        };
        var pasteTarget = CreatePasteTarget(nativeServices);

        var pasted = await pasteTarget.PasteAsync(new ForegroundWindowTarget(
            TargetHandle,
            FocusHandle,
            PreferredPickerLocation: null));

        Assert.True(pasted);
        Assert.Equal(FocusHandle, nativeServices.FocusedWindow);
        Assert.Equal(
            [(11u, 22u, true), (11u, 22u, false)],
            nativeServices.AttachThreadInputCalls);
    }

    [Fact]
    public async Task PasteAsyncReturnsFalseWhenSendInputIsPartial()
    {
        var nativeServices = new FakeNativeServices
        {
            ForegroundWindow = TargetHandle,
            SendInputCountOverride = 3
        };
        var pasteTarget = CreatePasteTarget(nativeServices);

        var pasted = await pasteTarget.PasteAsync(new ForegroundWindowTarget(
            TargetHandle,
            FocusHandle: IntPtr.Zero,
            PreferredPickerLocation: null));

        Assert.False(pasted);
    }

    [Fact]
    public async Task PasteAsyncRetriesUntilTargetIsForeground()
    {
        var otherWindow = new IntPtr(200);
        var nativeServices = new FakeNativeServices
        {
            ForegroundWindow = otherWindow,
            SetForegroundWindowFailuresBeforeSuccess = 1
        };
        var pasteTarget = CreatePasteTarget(nativeServices);

        var pasted = await pasteTarget.PasteAsync(new ForegroundWindowTarget(
            TargetHandle,
            FocusHandle: IntPtr.Zero,
            PreferredPickerLocation: null));

        Assert.True(pasted);
        Assert.Equal(2, nativeServices.SetForegroundWindowCalls);
    }

    private static WindowsForegroundPasteTarget CreatePasteTarget(FakeNativeServices nativeServices) =>
        new(nativeServices, TimeSpan.Zero, maxActivationAttempts: 3);

    private sealed class FakeNativeServices : IWindowsForegroundPasteNativeServices
    {
        private readonly HashSet<IntPtr> _invalidWindows = [];

        public IntPtr ForegroundWindow { get; set; }

        public NativeGuiThreadInfo GuiThreadInfo { get; init; } = NativeGuiThreadInfo.Create();

        public uint CurrentThreadId { get; init; } = 1;

        public Dictionary<IntPtr, uint> WindowThreadIds { get; } = [];

        public HashSet<int> PressedVirtualKeys { get; init; } = [];

        public List<(int virtualKey, bool keyUp)> SentKeyboardInputs { get; } = [];

        public List<(uint sourceThreadId, uint targetThreadId, bool attach)> AttachThreadInputCalls { get; } = [];

        public IntPtr FocusedWindow { get; private set; }

        public uint? SendInputCountOverride { get; init; }

        public int SetForegroundWindowCalls { get; private set; }

        public int SetForegroundWindowFailuresBeforeSuccess { get; init; }

        public IntPtr GetForegroundWindow() => ForegroundWindow;

        public bool SetForegroundWindow(IntPtr windowHandle)
        {
            SetForegroundWindowCalls++;
            if (SetForegroundWindowCalls <= SetForegroundWindowFailuresBeforeSuccess)
            {
                return true;
            }

            ForegroundWindow = windowHandle;
            return true;
        }

        public bool IsWindow(IntPtr windowHandle) =>
            windowHandle != IntPtr.Zero && !_invalidWindows.Contains(windowHandle);

        public bool IsIconic(IntPtr windowHandle) => false;

        public bool ShowWindowAsync(IntPtr windowHandle, int command) => true;

        public IntPtr GetAncestor(IntPtr windowHandle, uint flags) => windowHandle;

        public uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId)
        {
            processId = 0;
            return WindowThreadIds.TryGetValue(windowHandle, out var threadId)
                ? threadId
                : 1;
        }

        public uint GetCurrentThreadId() => CurrentThreadId;

        public bool AttachThreadInput(uint sourceThreadId, uint targetThreadId, bool attach)
        {
            AttachThreadInputCalls.Add((sourceThreadId, targetThreadId, attach));
            return true;
        }

        public IntPtr SetFocus(IntPtr windowHandle)
        {
            FocusedWindow = windowHandle;
            return windowHandle;
        }

        public bool GetGUIThreadInfo(uint threadId, ref NativeGuiThreadInfo guiThreadInfo)
        {
            guiThreadInfo = GuiThreadInfo;
            return true;
        }

        public bool ClientToScreen(IntPtr windowHandle, ref NativePoint point) => true;

        public short GetAsyncKeyState(int virtualKey) =>
            PressedVirtualKeys.Contains(virtualKey)
                ? unchecked((short)0x8000)
                : (short)0;

        public uint SendInput(NativeInput[] inputs)
        {
            foreach (var input in inputs)
            {
                SentKeyboardInputs.Add((
                    input.Union.KeyboardInput.VirtualKey,
                    (input.Union.KeyboardInput.Flags & 0x0002) != 0));
            }

            return SendInputCountOverride ?? (uint)inputs.Length;
        }
    }
}
